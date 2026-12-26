// GGUF reader/writer and GGML block formats (in-house implementation of the public file format).
#pragma once
#include "common.hpp"
#include <map>
#include <memory>
#include <stdexcept>

namespace bcx {

enum GgmlType : uint32_t {
    T_F32 = 0, T_F16 = 1, T_Q4_0 = 2, T_Q4_1 = 3, T_Q5_0 = 6, T_Q5_1 = 7, T_Q8_0 = 8,
    T_Q4_K = 12, T_Q5_K = 13, T_Q6_K = 14, T_BF16 = 30,
};

enum GgufValueType : uint32_t {
    V_U8 = 0, V_I8 = 1, V_U16 = 2, V_I16 = 3, V_U32 = 4, V_I32 = 5, V_F32 = 6, V_BOOL = 7,
    V_STR = 8, V_ARR = 9, V_U64 = 10, V_I64 = 11, V_F64 = 12,
};

struct TypeInfo { const char* name; int block; int bytes; };
bool type_info(uint32_t type, TypeInfo& out);
size_t row_bytes(uint32_t type, int64_t n);
// Decodes n values (n is a multiple of the block size) into floats.
void dequantize_row(uint32_t type, const uint8_t* src, float* dst, int64_t n);
// Encodes n floats into the block format (F16, Q8_0, Q4_0).
void quantize_row(uint32_t type, const float* src, uint8_t* dst, int64_t n);
// dot(row, x) without a temporary buffer where the format allows it.
float row_dot(uint32_t type, const uint8_t* row, const float* x, int64_t n, float* scratch);

struct KvValue {
    uint32_t type = 0;
    const uint8_t* raw = nullptr; // points into the mapped file
    size_t size = 0;              // bytes of the value (after the type tag)
};

struct TensorInfo {
    std::string name;
    uint32_t type = 0;
    std::vector<int64_t> ne;
    uint64_t offset = 0;
    const uint8_t* data = nullptr;
    size_t nbytes = 0;
    int64_t elements() const { int64_t n = 1; for (auto v : ne) n *= v; return n; }
};

class MappedFile {
public:
    explicit MappedFile(const std::string& path);
    ~MappedFile();
    const uint8_t* data() const { return data_; }
    size_t size() const { return size_; }
private:
    const uint8_t* data_ = nullptr;
    size_t size_ = 0;
#if defined(_WIN32)
    void* file_ = nullptr; void* map_ = nullptr;
#else
    int fd_ = -1;
#endif
};

class Gguf {
public:
    explicit Gguf(const std::string& path);
    uint32_t version = 0;
    uint32_t alignment = 32;
    std::vector<std::string> keys; // file order
    std::map<std::string, KvValue> kv;
    std::vector<TensorInfo> tensors;
    std::map<std::string, size_t> tensor_index;

    const TensorInfo* tensor(const std::string& name) const;
    bool has(const std::string& key) const { return kv.count(key) != 0; }
    std::string get_str(const std::string& key, const std::string& def = "") const;
    int64_t get_int(const std::string& key, int64_t def) const;
    double get_float(const std::string& key, double def) const;
    bool get_bool(const std::string& key, bool def) const;
    std::vector<std::string> get_str_array(const std::string& key) const;
    std::vector<float> get_f32_array(const std::string& key) const;
    std::vector<int32_t> get_i32_array(const std::string& key) const;
    size_t array_len(const std::string& key) const;
    std::string info_json() const;
private:
    std::shared_ptr<MappedFile> file_;
};

// Builds a GGUF file in memory and writes it out.
class GgufWriter {
public:
    void add_u32(const std::string& k, uint32_t v);
    void add_i32(const std::string& k, int32_t v);
    void add_f32(const std::string& k, float v);
    void add_bool(const std::string& k, bool v);
    void add_str(const std::string& k, const std::string& v);
    void add_str_array(const std::string& k, const std::vector<std::string>& v);
    void add_f32_array(const std::string& k, const std::vector<float>& v);
    void add_i32_array(const std::string& k, const std::vector<int32_t>& v);
    void add_raw(const std::string& k, uint32_t type, const uint8_t* raw, size_t size);
    void add_tensor(const std::string& name, uint32_t type, const std::vector<int64_t>& ne, std::vector<uint8_t> bytes);
    void write(const std::string& path, uint32_t alignment = 32) const;
    bool has_key(const std::string& k) const;
private:
    struct Entry { std::string key; uint32_t type; std::vector<uint8_t> raw; };
    struct Tensor { std::string name; uint32_t type; std::vector<int64_t> ne; std::vector<uint8_t> bytes; };
    std::vector<Entry> entries_;
    std::vector<Tensor> tensors_;
};

} // namespace bcx
