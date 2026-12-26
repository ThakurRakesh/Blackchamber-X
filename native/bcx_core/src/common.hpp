// Shared helpers: half-float conversion, threading, safe buffer copy.
#pragma once
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <functional>
#include <string>
#include <thread>
#include <vector>

namespace bcx {

inline float f16_to_f32(uint16_t h) {
    uint32_t sign = (uint32_t)(h & 0x8000u) << 16;
    uint32_t exp = (h >> 10) & 0x1F;
    uint32_t mant = h & 0x3FF;
    uint32_t f;
    if (exp == 0) {
        if (mant == 0) f = sign;
        else {
            exp = 127 - 15 + 1;
            while (!(mant & 0x400)) { mant <<= 1; exp--; }
            mant &= 0x3FF;
            f = sign | (exp << 23) | (mant << 13);
        }
    } else if (exp == 31) f = sign | 0x7F800000u | (mant << 13);
    else f = sign | ((exp + 127 - 15) << 23) | (mant << 13);
    float r; std::memcpy(&r, &f, 4); return r;
}

inline uint16_t f32_to_f16(float v) {
    uint32_t x; std::memcpy(&x, &v, 4);
    uint32_t sign = (x >> 16) & 0x8000u;
    uint32_t e8 = (x >> 23) & 0xFF;
    uint32_t mant = x & 0x7FFFFF;
    if (e8 == 0xFF) return (uint16_t)(sign | 0x7C00u | (mant ? 0x200u : 0u));
    int32_t exp = (int32_t)e8 - 127 + 15;
    if (exp >= 31) return (uint16_t)(sign | 0x7C00u);
    if (exp <= 0) {
        if (exp < -10) return (uint16_t)sign;
        mant |= 0x800000u;
        uint32_t shift = (uint32_t)(14 - exp);
        uint32_t half = mant >> shift;
        uint32_t rem = mant & ((1u << shift) - 1);
        uint32_t mid = 1u << (shift - 1);
        if (rem > mid || (rem == mid && (half & 1))) half++;
        return (uint16_t)(sign | half);
    }
    uint32_t half = sign | ((uint32_t)exp << 10) | (mant >> 13);
    uint32_t rem = mant & 0x1FFF;
    if (rem > 0x1000 || (rem == 0x1000 && (half & 1))) half++;
    return (uint16_t)half;
}

inline float bf16_to_f32(uint16_t h) { uint32_t f = (uint32_t)h << 16; float r; std::memcpy(&r, &f, 4); return r; }

inline int clamp_threads(int threads) {
    int hw = (int)std::thread::hardware_concurrency();
    if (hw <= 0) hw = 1;
    if (threads <= 0) threads = hw;
    return std::min(threads, 64);
}

// Splits [0,n) into chunks and runs fn(begin,end) on up to `threads` threads.
inline void parallel_for(int64_t n, int threads, const std::function<void(int64_t, int64_t)>& fn, int64_t min_chunk = 1) {
    threads = clamp_threads(threads);
    int64_t max_by_work = std::max<int64_t>(1, n / std::max<int64_t>(1, min_chunk));
    int t = (int)std::min<int64_t>(threads, max_by_work);
    if (t <= 1 || n <= 1) { fn(0, n); return; }
    std::vector<std::thread> pool;
    pool.reserve(t - 1);
    int64_t chunk = (n + t - 1) / t;
    for (int i = 1; i < t; i++) {
        int64_t b = i * chunk, e = std::min(n, b + chunk);
        if (b >= e) break;
        pool.emplace_back(fn, b, e);
    }
    fn(0, std::min(n, chunk));
    for (auto& th : pool) th.join();
}

inline int32_t copy_out(const std::string& s, char* out, int32_t cap) {
    if (out && cap > 0) {
        size_t n = std::min<size_t>(s.size(), (size_t)cap);
        std::memcpy(out, s.data(), n);
        if ((size_t)cap > n) out[n] = 0;
    }
    return (int32_t)s.size();
}

inline void set_err(char* err, int32_t cap, const std::string& msg) {
    if (err && cap > 0) {
        size_t n = std::min<size_t>(msg.size(), (size_t)cap - 1);
        std::memcpy(err, msg.data(), n);
        err[n] = 0;
    }
}

inline std::string json_escape(const std::string& s) {
    std::string o; o.reserve(s.size() + 8);
    for (unsigned char c : s) {
        switch (c) {
            case '"': o += "\\\""; break;
            case '\\': o += "\\\\"; break;
            case '\n': o += "\\n"; break;
            case '\r': o += "\\r"; break;
            case '\t': o += "\\t"; break;
            default:
                if (c < 0x20) { char b[8]; std::snprintf(b, sizeof b, "\\u%04x", c); o += b; }
                else o += (char)c;
        }
    }
    return o;
}

inline float dot_f32(const float* a, const float* b, int64_t n) {
    float s0 = 0, s1 = 0, s2 = 0, s3 = 0;
    int64_t i = 0;
    for (; i + 4 <= n; i += 4) { s0 += a[i] * b[i]; s1 += a[i + 1] * b[i + 1]; s2 += a[i + 2] * b[i + 2]; s3 += a[i + 3] * b[i + 3]; }
    for (; i < n; i++) s0 += a[i] * b[i];
    return (s0 + s1) + (s2 + s3);
}

} // namespace bcx
