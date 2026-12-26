#include "gguf.hpp"
#include <cstdio>
#include <fstream>
#include <sstream>

#if defined(_WIN32)
#  define WIN32_LEAN_AND_MEAN
#  include <windows.h>
#else
#  include <fcntl.h>
#  include <sys/mman.h>
#  include <sys/stat.h>
#  include <unistd.h>
#endif

namespace bcx {

// ---------------------------------------------------------------- block formats
bool type_info(uint32_t type, TypeInfo& o) {
    switch (type) {
        case T_F32: o = {"F32", 1, 4}; return true;
        case T_F16: o = {"F16", 1, 2}; return true;
        case T_BF16: o = {"BF16", 1, 2}; return true;
        case T_Q4_0: o = {"Q4_0", 32, 18}; return true;
        case T_Q4_1: o = {"Q4_1", 32, 20}; return true;
        case T_Q5_0: o = {"Q5_0", 32, 22}; return true;
        case T_Q5_1: o = {"Q5_1", 32, 24}; return true;
        case T_Q8_0: o = {"Q8_0", 32, 34}; return true;
        case T_Q4_K: o = {"Q4_K", 256, 144}; return true;
        case T_Q5_K: o = {"Q5_K", 256, 176}; return true;
        case T_Q6_K: o = {"Q6_K", 256, 210}; return true;
        default: return false;
    }
}

size_t row_bytes(uint32_t type, int64_t n) {
    TypeInfo t{};
    if (!type_info(type, t)) throw std::runtime_error("unsupported tensor type " + std::to_string(type));
    return (size_t)(n / t.block) * (size_t)t.bytes;
}

static inline uint16_t rd16(const uint8_t* p) { uint16_t v; std::memcpy(&v, p, 2); return v; }

static inline void scale_min_k4(int j, const uint8_t* q, uint8_t& d, uint8_t& m) {
    if (j < 4) { d = q[j] & 63; m = q[j + 4] & 63; }
    else { d = (uint8_t)((q[j + 4] & 0xF) | ((q[j - 4] >> 6) << 4)); m = (uint8_t)((q[j + 4] >> 4) | ((q[j] >> 6) << 4)); }
}

void dequantize_row(uint32_t type, const uint8_t* src, float* y, int64_t n) {
    switch (type) {
        case T_F32: std::memcpy(y, src, (size_t)n * 4); return;
        case T_F16: for (int64_t i = 0; i < n; i++) y[i] = f16_to_f32(rd16(src + 2 * i)); return;
        case T_BF16: for (int64_t i = 0; i < n; i++) y[i] = bf16_to_f32(rd16(src + 2 * i)); return;
        case T_Q8_0:
            for (int64_t b = 0; b < n / 32; b++) {
                const uint8_t* blk = src + b * 34; float d = f16_to_f32(rd16(blk));
                const int8_t* q = (const int8_t*)(blk + 2);
                for (int j = 0; j < 32; j++) y[b * 32 + j] = d * q[j];
            }
            return;
        case T_Q4_0:
            for (int64_t b = 0; b < n / 32; b++) {
                const uint8_t* blk = src + b * 18; float d = f16_to_f32(rd16(blk)); const uint8_t* q = blk + 2;
                for (int j = 0; j < 16; j++) { y[b * 32 + j] = d * ((q[j] & 0xF) - 8); y[b * 32 + j + 16] = d * ((q[j] >> 4) - 8); }
            }
            return;
        case T_Q4_1:
            for (int64_t b = 0; b < n / 32; b++) {
                const uint8_t* blk = src + b * 20; float d = f16_to_f32(rd16(blk)), m = f16_to_f32(rd16(blk + 2)); const uint8_t* q = blk + 4;
                for (int j = 0; j < 16; j++) { y[b * 32 + j] = d * (q[j] & 0xF) + m; y[b * 32 + j + 16] = d * (q[j] >> 4) + m; }
            }
            return;
        case T_Q5_0:
        case T_Q5_1: {
            bool one = type == T_Q5_1; int bs = one ? 24 : 22;
            for (int64_t b = 0; b < n / 32; b++) {
                const uint8_t* blk = src + b * bs; float d = f16_to_f32(rd16(blk)); float m = one ? f16_to_f32(rd16(blk + 2)) : 0.f;
                const uint8_t* qhp = blk + (one ? 4 : 2); uint32_t qh; std::memcpy(&qh, qhp, 4); const uint8_t* q = qhp + 4;
                for (int j = 0; j < 16; j++) {
                    uint8_t xh0 = (uint8_t)(((qh >> j) << 4) & 0x10), xh1 = (uint8_t)((qh >> (j + 12)) & 0x10);
                    int x0 = (q[j] & 0xF) | xh0, x1 = (q[j] >> 4) | xh1;
                    if (one) { y[b * 32 + j] = x0 * d + m; y[b * 32 + j + 16] = x1 * d + m; }
                    else { y[b * 32 + j] = (x0 - 16) * d; y[b * 32 + j + 16] = (x1 - 16) * d; }
                }
            }
            return;
        }
        case T_Q4_K:
            for (int64_t b = 0; b < n / 256; b++) {
                const uint8_t* blk = src + b * 144; float d = f16_to_f32(rd16(blk)), dmin = f16_to_f32(rd16(blk + 2));
                const uint8_t* sc = blk + 4; const uint8_t* q = blk + 16; float* o = y + b * 256; int is = 0;
                for (int j = 0; j < 256; j += 64) {
                    uint8_t s, m; scale_min_k4(is, sc, s, m); float d1 = d * s, m1 = dmin * m;
                    scale_min_k4(is + 1, sc, s, m); float d2 = d * s, m2 = dmin * m;
                    for (int l = 0; l < 32; l++) *o++ = d1 * (q[l] & 0xF) - m1;
                    for (int l = 0; l < 32; l++) *o++ = d2 * (q[l] >> 4) - m2;
                    q += 32; is += 2;
                }
            }
            return;
        case T_Q5_K:
            for (int64_t b = 0; b < n / 256; b++) {
                const uint8_t* blk = src + b * 176; float d = f16_to_f32(rd16(blk)), dmin = f16_to_f32(rd16(blk + 2));
                const uint8_t* sc = blk + 4; const uint8_t* qh = blk + 16; const uint8_t* ql = blk + 48; float* o = y + b * 256;
                int is = 0; uint8_t u1 = 1, u2 = 2;
                for (int j = 0; j < 256; j += 64) {
                    uint8_t s, m; scale_min_k4(is, sc, s, m); float d1 = d * s, m1 = dmin * m;
                    scale_min_k4(is + 1, sc, s, m); float d2 = d * s, m2 = dmin * m;
                    for (int l = 0; l < 32; l++) *o++ = d1 * ((ql[l] & 0xF) + ((qh[l] & u1) ? 16 : 0)) - m1;
                    for (int l = 0; l < 32; l++) *o++ = d2 * ((ql[l] >> 4) + ((qh[l] & u2) ? 16 : 0)) - m2;
                    ql += 32; is += 2; u1 <<= 2; u2 <<= 2;
                }
            }
            return;
        case T_Q6_K:
            for (int64_t b = 0; b < n / 256; b++) {
                const uint8_t* blk = src + b * 210; const uint8_t* ql = blk; const uint8_t* qh = blk + 128;
                const int8_t* sc = (const int8_t*)(blk + 192); float d = f16_to_f32(rd16(blk + 208)); float* o = y + b * 256;
                for (int nn = 0; nn < 256; nn += 128) {
                    for (int l = 0; l < 32; l++) {
                        int is = l / 16;
                        int q1 = (int8_t)((ql[l] & 0xF) | (((qh[l] >> 0) & 3) << 4)) - 32;
                        int q2 = (int8_t)((ql[l + 32] & 0xF) | (((qh[l] >> 2) & 3) << 4)) - 32;
                        int q3 = (int8_t)((ql[l] >> 4) | (((qh[l] >> 4) & 3) << 4)) - 32;
                        int q4 = (int8_t)((ql[l + 32] >> 4) | (((qh[l] >> 6) & 3) << 4)) - 32;
                        o[l] = d * sc[is] * q1; o[l + 32] = d * sc[is + 2] * q2; o[l + 64] = d * sc[is + 4] * q3; o[l + 96] = d * sc[is + 6] * q4;
                    }
                    o += 128; ql += 64; qh += 32; sc += 8;
                }
            }
            return;
        default: throw std::runtime_error("cannot dequantize type " + std::to_string(type));
    }
}

void quantize_row(uint32_t type, const float* x, uint8_t* dst, int64_t n) {
    switch (type) {
        case T_F32: std::memcpy(dst, x, (size_t)n * 4); return;
        case T_F16: for (int64_t i = 0; i < n; i++) { uint16_t h = f32_to_f16(x[i]); std::memcpy(dst + 2 * i, &h, 2); } return;
        case T_Q8_0:
            for (int64_t b = 0; b < n / 32; b++) {
                const float* v = x + b * 32; float amax = 0;
                for (int j = 0; j < 32; j++) amax = std::max(amax, std::fabs(v[j]));
                float d = amax / 127.f, id = d ? 1.f / d : 0.f;
                uint8_t* blk = dst + b * 34; uint16_t h = f32_to_f16(d); std::memcpy(blk, &h, 2);
                int8_t* q = (int8_t*)(blk + 2);
                for (int j = 0; j < 32; j++) q[j] = (int8_t)std::lround(v[j] * id);
            }
            return;
        case T_Q4_0:
            for (int64_t b = 0; b < n / 32; b++) {
                const float* v = x + b * 32; float amax = 0, mx = 0;
                for (int j = 0; j < 32; j++) if (std::fabs(v[j]) > amax) { amax = std::fabs(v[j]); mx = v[j]; }
                float d = mx / -8.f, id = d ? 1.f / d : 0.f;
                uint8_t* blk = dst + b * 18; uint16_t h = f32_to_f16(d); std::memcpy(blk, &h, 2);
                uint8_t* q = blk + 2;
                for (int j = 0; j < 16; j++) {
                    int a = std::min(15, (int)(v[j] * id + 8.5f)), c = std::min(15, (int)(v[j + 16] * id + 8.5f));
                    a = std::max(0, a); c = std::max(0, c);
                    q[j] = (uint8_t)(a | (c << 4));
                }
            }
            return;
        default: throw std::runtime_error("cannot quantize to type " + std::to_string(type));
    }
}

float row_dot(uint32_t type, const uint8_t* row, const float* x, int64_t n, float* scratch) {
    switch (type) {
        case T_F32: return dot_f32((const float*)row, x, n);
        case T_Q8_0: {
            float s = 0;
            for (int64_t b = 0; b < n / 32; b++) {
                const uint8_t* blk = row + b * 34; const int8_t* q = (const int8_t*)(blk + 2); const float* xv = x + b * 32;
                float a0 = 0, a1 = 0;
                for (int j = 0; j < 32; j += 2) { a0 += q[j] * xv[j]; a1 += q[j + 1] * xv[j + 1]; }
                s += f16_to_f32(rd16(blk)) * (a0 + a1);
            }
            return s;
        }
        case T_Q4_0: {
            float s = 0;
            for (int64_t b = 0; b < n / 32; b++) {
                const uint8_t* blk = row + b * 18; const uint8_t* q = blk + 2; const float* xv = x + b * 32;
                float a = 0;
                for (int j = 0; j < 16; j++) a += ((q[j] & 0xF) - 8) * xv[j] + ((q[j] >> 4) - 8) * xv[j + 16];
                s += f16_to_f32(rd16(blk)) * a;
            }
            return s;
        }
        case T_Q4_K: {
            float s = 0;
            for (int64_t b = 0; b < n / 256; b++) {
                const uint8_t* blk = row + b * 144; float d = f16_to_f32(rd16(blk)), dmin = f16_to_f32(rd16(blk + 2));
                const uint8_t* sc = blk + 4; const uint8_t* q = blk + 16; const float* xv = x + b * 256; int is = 0;
                for (int j = 0; j < 256; j += 64) {
                    uint8_t s1, m1, s2, m2; scale_min_k4(is, sc, s1, m1); scale_min_k4(is + 1, sc, s2, m2);
                    float a1 = 0, a2 = 0, x1 = 0, x2 = 0;
                    for (int l = 0; l < 32; l++) { a1 += (q[l] & 0xF) * xv[j + l]; x1 += xv[j + l]; a2 += (q[l] >> 4) * xv[j + 32 + l]; x2 += xv[j + 32 + l]; }
                    s += d * (s1 * a1 + s2 * a2) - dmin * (m1 * x1 + m2 * x2);
                    q += 32; is += 2;
                }
            }
            return s;
        }
        case T_Q6_K: {
            float s = 0;
            for (int64_t b = 0; b < n / 256; b++) {
                const uint8_t* blk = row + b * 210; const uint8_t* ql = blk; const uint8_t* qh = blk + 128;
                const int8_t* sc = (const int8_t*)(blk + 192); float d = f16_to_f32(rd16(blk + 208)); const float* xv = x + b * 256;
                for (int nn = 0; nn < 256; nn += 128) {
                    float acc[8] = {0};
                    for (int l = 0; l < 32; l++) {
                        int is = l / 16;
                        int q1 = (int8_t)((ql[l] & 0xF) | (((qh[l] >> 0) & 3) << 4)) - 32;
                        int q2 = (int8_t)((ql[l + 32] & 0xF) | (((qh[l] >> 2) & 3) << 4)) - 32;
                        int q3 = (int8_t)((ql[l] >> 4) | (((qh[l] >> 4) & 3) << 4)) - 32;
                        int q4 = (int8_t)((ql[l + 32] >> 4) | (((qh[l] >> 6) & 3) << 4)) - 32;
                        acc[is] += q1 * xv[l]; acc[is + 2] += q2 * xv[l + 32]; acc[is + 4] += q3 * xv[l + 64]; acc[is + 6] += q4 * xv[l + 96];
                    }
                    for (int k = 0; k < 8; k++) s += d * sc[k] * acc[k];
                    xv += 128; ql += 64; qh += 32; sc += 8;
                }
            }
            return s;
        }
        default:
            dequantize_row(type, row, scratch, n);
            return dot_f32(scratch, x, n);
    }
}

// ---------------------------------------------------------------- memory map
MappedFile::MappedFile(const std::string& path) {
#if defined(_WIN32)
    int wlen = MultiByteToWideChar(CP_UTF8, 0, path.c_str(), -1, nullptr, 0);
    std::wstring wpath(wlen, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, path.c_str(), -1, &wpath[0], wlen);
    HANDLE f = CreateFileW(wpath.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE) throw std::runtime_error("cannot open " + path);
    LARGE_INTEGER sz; GetFileSizeEx(f, &sz); size_ = (size_t)sz.QuadPart;
    HANDLE m = CreateFileMappingW(f, nullptr, PAGE_READONLY, 0, 0, nullptr);
    if (!m) { CloseHandle(f); throw std::runtime_error("cannot map " + path); }
    data_ = (const uint8_t*)MapViewOfFile(m, FILE_MAP_READ, 0, 0, 0);
    file_ = f; map_ = m;
    if (!data_) throw std::runtime_error("cannot map view " + path);
#else
    fd_ = ::open(path.c_str(), O_RDONLY);
    if (fd_ < 0) throw std::runtime_error("cannot open " + path);
    struct stat st{}; fstat(fd_, &st); size_ = (size_t)st.st_size;
    if (size_ == 0) { ::close(fd_); fd_ = -1; throw std::runtime_error("empty file " + path); }
    void* p = mmap(nullptr, size_, PROT_READ, MAP_PRIVATE, fd_, 0);
    if (p == MAP_FAILED) { ::close(fd_); fd_ = -1; throw std::runtime_error("cannot map " + path); }
    data_ = (const uint8_t*)p;
#endif
}

MappedFile::~MappedFile() {
#if defined(_WIN32)
    if (data_) UnmapViewOfFile(data_);
    if (map_) CloseHandle((HANDLE)map_);
    if (file_) CloseHandle((HANDLE)file_);
#else
    if (data_) munmap((void*)data_, size_);
    if (fd_ >= 0) ::close(fd_);
#endif
}

// ---------------------------------------------------------------- reader
namespace {
struct Cursor {
    const uint8_t* p; const uint8_t* end;
    void need(size_t n) const { if ((size_t)(end - p) < n) throw std::runtime_error("truncated GGUF file"); }
    template <class T> T get() { need(sizeof(T)); T v; std::memcpy(&v, p, sizeof(T)); p += sizeof(T); return v; }
    std::string str() { uint64_t n = get<uint64_t>(); if (n > (1u << 30)) throw std::runtime_error("bad string length"); need((size_t)n); std::string s((const char*)p, (size_t)n); p += n; return s; }
};

size_t scalar_size(uint32_t t) {
    switch (t) {
        case V_U8: case V_I8: case V_BOOL: return 1;
        case V_U16: case V_I16: return 2;
        case V_U32: case V_I32: case V_F32: return 4;
        case V_U64: case V_I64: case V_F64: return 8;
        default: return 0;
    }
}

void skip_value(Cursor& c, uint32_t type) {
    if (type == V_STR) { c.str(); return; }
    if (type == V_ARR) {
        uint32_t et = c.get<uint32_t>(); uint64_t n = c.get<uint64_t>();
        if (et == V_STR) { for (uint64_t i = 0; i < n; i++) c.str(); return; }
        if (et == V_ARR) { for (uint64_t i = 0; i < n; i++) skip_value(c, V_ARR); return; }
        size_t s = scalar_size(et); if (!s) throw std::runtime_error("bad array type");
        c.need((size_t)(s * n)); c.p += s * n; return;
    }
    size_t s = scalar_size(type); if (!s) throw std::runtime_error("bad value type " + std::to_string(type));
    c.need(s); c.p += s;
}

double read_number(const uint8_t* p, uint32_t t) {
    switch (t) {
        case V_U8: return *p; case V_I8: return (int8_t)*p; case V_BOOL: return *p;
        case V_U16: { uint16_t v; std::memcpy(&v, p, 2); return v; }
        case V_I16: { int16_t v; std::memcpy(&v, p, 2); return v; }
        case V_U32: { uint32_t v; std::memcpy(&v, p, 4); return v; }
        case V_I32: { int32_t v; std::memcpy(&v, p, 4); return v; }
        case V_F32: { float v; std::memcpy(&v, p, 4); return v; }
        case V_U64: { uint64_t v; std::memcpy(&v, p, 8); return (double)v; }
        case V_I64: { int64_t v; std::memcpy(&v, p, 8); return (double)v; }
        case V_F64: { double v; std::memcpy(&v, p, 8); return v; }
        default: return 0;
    }
}
} // namespace

Gguf::Gguf(const std::string& path) : file_(std::make_shared<MappedFile>(path)) {
    Cursor c{file_->data(), file_->data() + file_->size()};
    if (c.get<uint32_t>() != 0x46554747u) throw std::runtime_error("not a GGUF file (bad magic)");
    version = c.get<uint32_t>();
    if (version < 2 || version > 3) throw std::runtime_error("unsupported GGUF version " + std::to_string(version));
    uint64_t n_tensors = c.get<uint64_t>(), n_kv = c.get<uint64_t>();
    if (n_tensors > 100000 || n_kv > 100000) throw std::runtime_error("GGUF header out of range");
    for (uint64_t i = 0; i < n_kv; i++) {
        std::string key = c.str();
        uint32_t type = c.get<uint32_t>();
        const uint8_t* start = c.p;
        skip_value(c, type);
        kv[key] = KvValue{type, start, (size_t)(c.p - start)};
        keys.push_back(key);
    }
    alignment = (uint32_t)get_int("general.alignment", 32);
    if (alignment == 0 || (alignment & (alignment - 1))) throw std::runtime_error("bad alignment");
    for (uint64_t i = 0; i < n_tensors; i++) {
        TensorInfo t; t.name = c.str();
        uint32_t nd = c.get<uint32_t>(); if (nd == 0 || nd > 4) throw std::runtime_error("bad tensor rank");
        for (uint32_t d = 0; d < nd; d++) t.ne.push_back((int64_t)c.get<uint64_t>());
        t.type = c.get<uint32_t>(); t.offset = c.get<uint64_t>();
        tensors.push_back(t);
    }
    size_t header = (size_t)(c.p - file_->data());
    size_t data_start = (header + alignment - 1) / alignment * alignment;
    for (size_t i = 0; i < tensors.size(); i++) {
        auto& t = tensors[i];
        TypeInfo ti{};
        if (type_info(t.type, ti)) {
            if (t.ne[0] % ti.block) throw std::runtime_error("tensor " + t.name + " row not a block multiple");
            t.nbytes = row_bytes(t.type, t.ne[0]) * (size_t)(t.elements() / t.ne[0]);
        }
        size_t at = data_start + (size_t)t.offset;
        if (at > file_->size() || t.nbytes > file_->size() - at) throw std::runtime_error("tensor " + t.name + " beyond end of file");
        t.data = file_->data() + at;
        tensor_index[t.name] = i;
    }
}

const TensorInfo* Gguf::tensor(const std::string& name) const {
    auto it = tensor_index.find(name); return it == tensor_index.end() ? nullptr : &tensors[it->second];
}

std::string Gguf::get_str(const std::string& key, const std::string& def) const {
    auto it = kv.find(key); if (it == kv.end() || it->second.type != V_STR) return def;
    uint64_t n; std::memcpy(&n, it->second.raw, 8); return std::string((const char*)it->second.raw + 8, (size_t)n);
}
int64_t Gguf::get_int(const std::string& key, int64_t def) const {
    auto it = kv.find(key); if (it == kv.end() || !scalar_size(it->second.type)) return def;
    return (int64_t)read_number(it->second.raw, it->second.type);
}
double Gguf::get_float(const std::string& key, double def) const {
    auto it = kv.find(key); if (it == kv.end() || !scalar_size(it->second.type)) return def;
    return read_number(it->second.raw, it->second.type);
}
bool Gguf::get_bool(const std::string& key, bool def) const { return get_int(key, def ? 1 : 0) != 0; }

size_t Gguf::array_len(const std::string& key) const {
    auto it = kv.find(key); if (it == kv.end() || it->second.type != V_ARR) return 0;
    uint64_t n; std::memcpy(&n, it->second.raw + 4, 8); return (size_t)n;
}

std::vector<std::string> Gguf::get_str_array(const std::string& key) const {
    std::vector<std::string> out; auto it = kv.find(key);
    if (it == kv.end() || it->second.type != V_ARR) return out;
    Cursor c{it->second.raw, it->second.raw + it->second.size};
    uint32_t et = c.get<uint32_t>(); uint64_t n = c.get<uint64_t>();
    if (et != V_STR) return out;
    out.reserve((size_t)n);
    for (uint64_t i = 0; i < n; i++) out.push_back(c.str());
    return out;
}

template <class T>
static std::vector<T> numeric_array(const std::map<std::string, KvValue>& kv, const std::string& key) {
    std::vector<T> out; auto it = kv.find(key);
    if (it == kv.end() || it->second.type != V_ARR) return out;
    uint32_t et; uint64_t n; std::memcpy(&et, it->second.raw, 4); std::memcpy(&n, it->second.raw + 4, 8);
    size_t s = scalar_size(et); if (!s) return out;
    const uint8_t* p = it->second.raw + 12; out.resize((size_t)n);
    for (uint64_t i = 0; i < n; i++) out[i] = (T)read_number(p + i * s, et);
    return out;
}
std::vector<float> Gguf::get_f32_array(const std::string& key) const { return numeric_array<float>(kv, key); }
std::vector<int32_t> Gguf::get_i32_array(const std::string& key) const { return numeric_array<int32_t>(kv, key); }

std::string Gguf::info_json() const {
    std::ostringstream o;
    o << "{\"version\":" << version << ",\"alignment\":" << alignment << ",\"metadata\":{";
    bool first = true;
    for (auto& k : keys) {
        auto& v = kv.at(k);
        if (!first) o << ',';
        first = false;
        o << '"' << json_escape(k) << "\":";
        if (v.type == V_STR) o << '"' << json_escape(get_str(k)) << '"';
        else if (v.type == V_ARR) {
            uint32_t et; std::memcpy(&et, v.raw, 4);
            o << "{\"array\":" << array_len(k) << ",\"type\":" << et << '}';
        } else if (v.type == V_F32 || v.type == V_F64) o << get_float(k, 0);
        else if (v.type == V_BOOL) o << (get_bool(k, false) ? "true" : "false");
        else o << get_int(k, 0);
    }
    o << "},\"tensors\":[";
    int64_t params = 0; size_t bytes = 0; std::map<std::string, int> types;
    for (size_t i = 0; i < tensors.size(); i++) {
        auto& t = tensors[i]; TypeInfo ti{}; bool ok = type_info(t.type, ti);
        params += t.elements(); bytes += t.nbytes; types[ok ? ti.name : std::to_string(t.type)]++;
        if (i < 2000) {
            if (i) o << ',';
            o << "{\"name\":\"" << json_escape(t.name) << "\",\"type\":\"" << (ok ? ti.name : "?") << "\",\"shape\":[";
            for (size_t d = 0; d < t.ne.size(); d++) o << (d ? "," : "") << t.ne[d];
            o << "]}";
        }
    }
    o << "],\"parameters\":" << params << ",\"tensorBytes\":" << bytes << ",\"tensorTypes\":{";
    first = true;
    for (auto& kvp : types) { if (!first) o << ','; first = false; o << '"' << kvp.first << "\":" << kvp.second; }
    o << "}}";
    return o.str();
}

// ---------------------------------------------------------------- writer
static void put_bytes(std::vector<uint8_t>& b, const void* p, size_t n) { auto* c = (const uint8_t*)p; b.insert(b.end(), c, c + n); }
template <class T> static void put(std::vector<uint8_t>& b, T v) { put_bytes(b, &v, sizeof v); }
static void put_str(std::vector<uint8_t>& b, const std::string& s) { put<uint64_t>(b, s.size()); put_bytes(b, s.data(), s.size()); }

bool GgufWriter::has_key(const std::string& k) const { for (auto& e : entries_) if (e.key == k) return true; return false; }
void GgufWriter::add_raw(const std::string& k, uint32_t type, const uint8_t* raw, size_t size) {
    for (auto& e : entries_) if (e.key == k) { e.type = type; e.raw.assign(raw, raw + size); return; }
    entries_.push_back({k, type, std::vector<uint8_t>(raw, raw + size)});
}
void GgufWriter::add_u32(const std::string& k, uint32_t v) { add_raw(k, V_U32, (const uint8_t*)&v, 4); }
void GgufWriter::add_i32(const std::string& k, int32_t v) { add_raw(k, V_I32, (const uint8_t*)&v, 4); }
void GgufWriter::add_f32(const std::string& k, float v) { add_raw(k, V_F32, (const uint8_t*)&v, 4); }
void GgufWriter::add_bool(const std::string& k, bool v) { uint8_t b = v; add_raw(k, V_BOOL, &b, 1); }
void GgufWriter::add_str(const std::string& k, const std::string& v) { std::vector<uint8_t> b; put_str(b, v); add_raw(k, V_STR, b.data(), b.size()); }
void GgufWriter::add_str_array(const std::string& k, const std::vector<std::string>& v) {
    std::vector<uint8_t> b; put<uint32_t>(b, V_STR); put<uint64_t>(b, v.size()); for (auto& s : v) put_str(b, s);
    add_raw(k, V_ARR, b.data(), b.size());
}
void GgufWriter::add_f32_array(const std::string& k, const std::vector<float>& v) {
    std::vector<uint8_t> b; put<uint32_t>(b, V_F32); put<uint64_t>(b, v.size()); put_bytes(b, v.data(), v.size() * 4);
    add_raw(k, V_ARR, b.data(), b.size());
}
void GgufWriter::add_i32_array(const std::string& k, const std::vector<int32_t>& v) {
    std::vector<uint8_t> b; put<uint32_t>(b, V_I32); put<uint64_t>(b, v.size()); put_bytes(b, v.data(), v.size() * 4);
    add_raw(k, V_ARR, b.data(), b.size());
}
void GgufWriter::add_tensor(const std::string& name, uint32_t type, const std::vector<int64_t>& ne, std::vector<uint8_t> bytes) {
    tensors_.push_back({name, type, ne, std::move(bytes)});
}

void GgufWriter::write(const std::string& path, uint32_t alignment) const {
    std::vector<uint8_t> h;
    put<uint32_t>(h, 0x46554747u); put<uint32_t>(h, 3); put<uint64_t>(h, tensors_.size()); put<uint64_t>(h, entries_.size());
    for (auto& e : entries_) { put_str(h, e.key); put<uint32_t>(h, e.type); put_bytes(h, e.raw.data(), e.raw.size()); }
    uint64_t off = 0;
    for (auto& t : tensors_) {
        put_str(h, t.name); put<uint32_t>(h, (uint32_t)t.ne.size());
        for (auto d : t.ne) put<uint64_t>(h, (uint64_t)d);
        put<uint32_t>(h, t.type); put<uint64_t>(h, off);
        off += (t.bytes.size() + alignment - 1) / alignment * alignment;
    }
    while (h.size() % alignment) h.push_back(0);
    std::ofstream f(path, std::ios::binary | std::ios::trunc);
    if (!f) throw std::runtime_error("cannot write " + path);
    f.write((const char*)h.data(), (std::streamsize)h.size());
    static const char zeros[64] = {0};
    for (auto& t : tensors_) {
        f.write((const char*)t.bytes.data(), (std::streamsize)t.bytes.size());
        size_t pad = (alignment - t.bytes.size() % alignment) % alignment;
        while (pad) { size_t c = std::min<size_t>(pad, sizeof zeros); f.write(zeros, (std::streamsize)c); pad -= c; }
    }
    if (!f) throw std::runtime_error("write failed " + path);
}

} // namespace bcx
