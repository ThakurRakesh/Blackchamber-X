/*
 * Blackchamber-X native core (bcxcore) - in-house C++17, no third-party code.
 * Plain C ABI so C# can call it with [LibraryImport("bcxcore")].
 *
 * Buffer convention: functions that fill a caller buffer return the number of bytes they
 * need. When that is larger than the capacity, call again with a bigger buffer.
 * Handles are opaque pointers; every *_open / *_load / *_create has a matching free.
 */
#ifndef BCX_CORE_H
#define BCX_CORE_H

#include <stdint.h>

#if defined(_WIN32)
#  define BCX_API __declspec(dllexport)
#else
#  define BCX_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

BCX_API int32_t bcx_version(void);
BCX_API int32_t bcx_hardware_threads(void);

/* ---------- tensor kernels (used by the in-house GPT trainer and runtime) ---------- */
/* C[m,n] = A[m,k] * B[k,n] (row-major). */
BCX_API void bcx_matmul_f32(const float* a, const float* b, float* c, int32_t m, int32_t k, int32_t n, int32_t threads);
/* C[m,n] = A[m,k] * B[n,k]^T (row-major). */
BCX_API void bcx_matmul_bt_f32(const float* a, const float* b, float* c, int32_t m, int32_t k, int32_t n, int32_t threads);
/* C[k,n] += A[m,k]^T * B[m,n]  (weight gradient). */
BCX_API void bcx_matmul_at_acc_f32(const float* a, const float* b, float* c, int32_t m, int32_t k, int32_t n, int32_t threads);
BCX_API void bcx_softmax_rows(float* x, int32_t rows, int32_t cols);
BCX_API void bcx_rmsnorm(const float* x, const float* w, float* out, int32_t rows, int32_t cols, float eps);
BCX_API void bcx_silu(float* x, int32_t n);
BCX_API void bcx_gelu(float* x, int32_t n);

/* ---------- vectors: magnitude, similarity, top-k search ---------- */
BCX_API float bcx_l2norm(const float* v, int32_t n);
BCX_API void bcx_normalize_rows(float* m, int32_t rows, int32_t dim);
BCX_API float bcx_cosine(const float* a, const float* b, int32_t n);
/* Brute-force cosine top-k over rows of `matrix`. Returns the number of results written. */
BCX_API int32_t bcx_topk_cosine(const float* matrix, int32_t rows, int32_t dim, const float* query, int32_t k,
                                int32_t* out_index, float* out_score, int32_t threads);
/* int8 vector compression (4x smaller): scale per row. */
BCX_API void bcx_quantize_rows_i8(const float* m, int32_t rows, int32_t dim, int8_t* out_q, float* out_scale);
BCX_API int32_t bcx_topk_i8(const int8_t* q, const float* scale, int32_t rows, int32_t dim, const float* query, int32_t k,
                            int32_t* out_index, float* out_score);

/* ---------- text: BM25 search, readable snippets, token saver ---------- */
BCX_API void* bcx_bm25_create(void);
BCX_API void bcx_bm25_add(void* index, int64_t id, const char* utf8);
BCX_API int32_t bcx_bm25_search(void* index, const char* query, int32_t k, int64_t* out_ids, float* out_scores);
BCX_API int32_t bcx_bm25_count(void* index);
BCX_API void bcx_bm25_free(void* index);
/* Best window of `text` for `query`; hits wrapped in \x02 ... \x03. */
BCX_API int32_t bcx_snippet(const char* text, const char* query, int32_t max_chars, char* out, int32_t cap);
/* Keep the sentences that matter for `query` inside a token budget (about 4 chars per token). */
BCX_API int32_t bcx_compress(const char* query, const char* context, int32_t budget_tokens, char* out, int32_t cap);
BCX_API int32_t bcx_estimate_tokens(const char* utf8);

/* ---------- GGUF model files ---------- */
BCX_API void* bcx_gguf_open(const char* path, char* err, int32_t err_cap);
BCX_API int32_t bcx_gguf_info_json(void* gguf, char* out, int32_t cap);
BCX_API void bcx_gguf_close(void* gguf);
/* target: 8 = Q8_0, 2 = Q4_0, 1 = F16. Returns 0 on success. */
BCX_API int32_t bcx_gguf_quantize(const char* in_path, const char* out_path, int32_t target, int32_t threads, char* err, int32_t err_cap);
/* Writes a tiny random Llama-architecture GGUF (test fixture / demo). */
BCX_API int32_t bcx_gguf_write_tiny_llama(const char* path, uint32_t seed);
/* arch: llama, qwen2, phi3 (fused qkv / gate-up), gemma3 (post norms, sliding window). Same seed = same weights. */
BCX_API int32_t bcx_gguf_write_tiny_model(const char* path, uint32_t seed, const char* arch);

/* ---------- local LLM runner (Llama / Mistral / Qwen2 / Qwen3 families) ---------- */
BCX_API void* bcx_llm_load(const char* path, int32_t n_ctx, int32_t threads, char* err, int32_t err_cap);
BCX_API int32_t bcx_llm_info_json(void* llm, char* out, int32_t cap);
BCX_API int32_t bcx_llm_tokenize(void* llm, const char* utf8, int32_t add_bos, int32_t parse_special, int32_t* out, int32_t cap);
/* Raw bytes of one token (may be a partial UTF-8 sequence). */
BCX_API int32_t bcx_llm_token_bytes(void* llm, int32_t token, char* out, int32_t cap);
BCX_API int32_t bcx_llm_eos(void* llm);
BCX_API int32_t bcx_llm_is_eog(void* llm, int32_t token);
BCX_API int32_t bcx_llm_n_ctx(void* llm);
BCX_API int32_t bcx_llm_n_past(void* llm);
/* Feeds tokens into the KV cache. 0 = ok, -1 = context full. */
BCX_API int32_t bcx_llm_eval(void* llm, const int32_t* tokens, int32_t n);
/* Copies the logits of the last evaluated token. Returns vocab size. */
BCX_API int32_t bcx_llm_logits(void* llm, float* out, int32_t cap);
BCX_API int32_t bcx_llm_sample(void* llm, float temperature, int32_t top_k, float top_p, float min_p,
                               float repeat_penalty, int32_t repeat_last_n);
BCX_API void bcx_llm_seed(void* llm, uint64_t seed);
/* Drops cached tokens after position `keep` (0 = clear all). */
BCX_API void bcx_llm_truncate(void* llm, int32_t keep);
BCX_API void bcx_llm_free(void* llm);

#ifdef __cplusplus
}
#endif
#endif
