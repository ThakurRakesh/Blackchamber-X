// bcxcore self-test: run after every build (ctest). Exits non-zero on the first failure.
#include "../include/bcx_core.h"
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <random>
#include <string>
#include <vector>

static int failures = 0;
#define CHECK(cond, msg) do { if (!(cond)) { std::printf("FAIL: %s (%s:%d)\n", msg, __FILE__, __LINE__); failures++; } else std::printf("ok   %s\n", msg); } while (0)

static std::string call_str(int32_t (*fn)(const char*, const char*, int32_t, char*, int32_t), const char* a, const char* b, int32_t n) {
    int32_t need = fn(a, b, n, nullptr, 0); std::string s((size_t)need, '\0'); fn(a, b, n, &s[0], need); return s;
}

int main() {
    std::mt19937 rng(7); std::normal_distribution<float> nd;
    // ---- kernels
    {
        int m = 5, k = 33, n = 17; std::vector<float> a(m * k), b(k * n), c(m * n), ref(m * n, 0), bt(n * k), c2(m * n);
        for (auto& v : a) v = nd(rng); for (auto& v : b) v = nd(rng);
        for (int i = 0; i < m; i++) for (int j = 0; j < n; j++) for (int p = 0; p < k; p++) ref[i * n + j] += a[i * k + p] * b[p * n + j];
        for (int p = 0; p < k; p++) for (int j = 0; j < n; j++) bt[j * k + p] = b[p * n + j];
        bcx_matmul_f32(a.data(), b.data(), c.data(), m, k, n, 4);
        bcx_matmul_bt_f32(a.data(), bt.data(), c2.data(), m, k, n, 4);
        float e1 = 0, e2 = 0; for (int i = 0; i < m * n; i++) { e1 = std::fmax(e1, std::fabs(c[i] - ref[i])); e2 = std::fmax(e2, std::fabs(c2[i] - ref[i])); }
        CHECK(e1 < 1e-3f, "matmul matches naive"); CHECK(e2 < 1e-3f, "matmul_bt matches naive");
        std::vector<float> g(k * n, 0), gref(k * n, 0);
        for (int i = 0; i < m; i++) for (int p = 0; p < k; p++) for (int j = 0; j < n; j++) gref[p * n + j] += a[i * k + p] * ref[i * n + j];
        bcx_matmul_at_acc_f32(a.data(), ref.data(), g.data(), m, k, n, 4);
        float e3 = 0; for (int i = 0; i < k * n; i++) e3 = std::fmax(e3, std::fabs(g[i] - gref[i]));
        CHECK(e3 < 1e-2f, "matmul_at_acc matches naive");
        std::vector<float> s = {1, 2, 3}; bcx_softmax_rows(s.data(), 1, 3); CHECK(std::fabs(s[0] + s[1] + s[2] - 1) < 1e-5f && s[2] > s[1], "softmax");
    }
    // ---- vectors
    {
        float v[3] = {3, 4, 0}; CHECK(std::fabs(bcx_l2norm(v, 3) - 5) < 1e-5f, "l2 magnitude");
        int rows = 200, dim = 16; std::vector<float> mtx(rows * dim); for (auto& x : mtx) x = nd(rng);
        std::vector<float> q(mtx.begin() + 42 * dim, mtx.begin() + 43 * dim);
        int idx[3]; float sc[3]; int n = bcx_topk_cosine(mtx.data(), rows, dim, q.data(), 3, idx, sc, 2);
        CHECK(n == 3 && idx[0] == 42 && std::fabs(sc[0] - 1) < 1e-4f, "topk cosine finds itself");
        std::vector<int8_t> qi(rows * dim); std::vector<float> scale(rows);
        bcx_quantize_rows_i8(mtx.data(), rows, dim, qi.data(), scale.data());
        n = bcx_topk_i8(qi.data(), scale.data(), rows, dim, q.data(), 3, idx, sc);
        CHECK(n == 3 && idx[0] == 42 && sc[0] > 0.95f, "int8 topk finds itself");
    }
    // ---- text
    {
        void* ix = bcx_bm25_create();
        bcx_bm25_add(ix, 10, "Penetration testing guide for web agents and bots");
        bcx_bm25_add(ix, 20, "Cooking pasta with tomatoes and basil");
        bcx_bm25_add(ix, 30, "How to test a chatbot for prompt injection attacks");
        int64_t ids[3]; float sc[3]; int n = bcx_bm25_search(ix, "testing chatbot injection", 3, ids, sc);
        CHECK(n >= 2 && ids[0] == 30, "bm25 ranks the right document first (with stemming)");
        bcx_bm25_free(ix);
        std::string text = "Intro text that is not relevant at all. Later we explain prompt injection: an attacker hides instructions in data. More filler follows here to make the text long enough for a window.";
        auto snip = call_str(bcx_snippet, text.c_str(), "prompt injection", 90);
        CHECK(snip.find("\x02prompt\x03") != std::string::npos && snip.find("\x02injection\x03") != std::string::npos, "snippet highlights hits");
        std::string ctx;
        for (int i = 0; i < 40; i++) ctx += "Filler sentence number " + std::to_string(i) + " talks about weather and gardens. ";
        ctx += "The vault key rotates every 90 days using AES-256-GCM. ";
        for (int i = 0; i < 40; i++) ctx += "Filler sentence number " + std::to_string(i) + " talks about weather and gardens. ";
        auto out = call_str(bcx_compress, "how often does the vault key rotate", ctx.c_str(), 60);
        CHECK(out.find("rotates every 90 days") != std::string::npos, "token saver keeps the answer sentence");
        CHECK(bcx_estimate_tokens(out.c_str()) <= 60 && bcx_estimate_tokens(ctx.c_str()) > 600, "token saver respects the budget");
    }
    // ---- GGUF + LLM
    {
        const char* path = "bcx_tiny_test.gguf"; const char* qpath = "bcx_tiny_test_q8.gguf";
        CHECK(bcx_gguf_write_tiny_llama(path, 1234) == 0, "write tiny llama gguf");
        char err[256] = {0};
        void* g = bcx_gguf_open(path, err, sizeof err); CHECK(g != nullptr, "open gguf");
        if (g) { int need = bcx_gguf_info_json(g, nullptr, 0); std::string js(need, '\0'); bcx_gguf_info_json(g, &js[0], need);
            CHECK(js.find("\"general.architecture\":\"llama\"") != std::string::npos, "gguf metadata json"); bcx_gguf_close(g); }
        void* bad = bcx_gguf_open("does-not-exist.gguf", err, sizeof err); CHECK(!bad && std::strlen(err) > 0, "missing file reports an error");

        void* m = bcx_llm_load(path, 128, 2, err, sizeof err);
        CHECK(m != nullptr, err[0] ? err : "load tiny llama");
        if (m) {
            int32_t ids[64]; int n = bcx_llm_tokenize(m, "hello world", 1, 1, ids, 64);
            CHECK(n >= 3 && ids[0] == 1, "tokenize adds BOS");
            std::string round; for (int i = 1; i < n; i++) { char b[32]; int l = bcx_llm_token_bytes(m, ids[i], b, 32); round.append(b, l); }
            CHECK(round == " hello world", "detokenize round trip");
            int32_t sp[16]; int ns = bcx_llm_tokenize(m, "<|im_start|>hi<|im_end|>", 0, 1, sp, 16);
            CHECK(ns >= 3 && bcx_llm_is_eog(m, sp[ns - 1]), "special tokens parsed and end-of-turn detected");
            int32_t zz[16]; int nz = bcx_llm_tokenize(m, "\xC3\xA9", 0, 1, zz, 16);
            CHECK(nz >= 2, "unknown characters fall back to bytes");

            CHECK(bcx_llm_eval(m, ids, n) == 0, "eval prompt");
            int vocab = bcx_llm_logits(m, nullptr, 0); std::vector<float> l1(vocab), l2(vocab);
            bcx_llm_logits(m, l1.data(), vocab);
            bool finite = true; for (float f : l1) if (!std::isfinite(f)) finite = false;
            CHECK(finite, "logits are finite");
            bcx_llm_truncate(m, 0); bcx_llm_eval(m, ids, n); bcx_llm_logits(m, l2.data(), vocab);
            float d = 0; for (int i = 0; i < vocab; i++) d = std::fmax(d, std::fabs(l1[i] - l2[i]));
            CHECK(d < 1e-5f, "KV cache reset reproduces logits");
            bcx_llm_seed(m, 99); int a = bcx_llm_sample(m, 0.8f, 40, 0.95f, 0.05f, 1.1f, 64);
            bcx_llm_seed(m, 99); int b = bcx_llm_sample(m, 0.8f, 40, 0.95f, 0.05f, 1.1f, 64);
            CHECK(a == b && a >= 0 && a < vocab, "seeded sampling is reproducible");
            int greedy = bcx_llm_sample(m, 0, 0, 1, 0, 1, 0);
            int argmax = 0; for (int i = 1; i < vocab; i++) if (l2[i] > l2[argmax]) argmax = i;
            CHECK(greedy == argmax, "temperature 0 is greedy");
            for (int i = 0; i < 20; i++) { int t = bcx_llm_sample(m, 0.7f, 20, 0.9f, 0, 1.1f, 64); bcx_llm_eval(m, &t, 1); }
            CHECK(bcx_llm_n_past(m) == n + 20, "generation advances the cache");

            CHECK(bcx_gguf_quantize(path, qpath, 8, 2, err, sizeof err) == 0, "quantize to Q8_0");
            void* mq = bcx_llm_load(qpath, 128, 2, err, sizeof err); CHECK(mq != nullptr, "load quantized model");
            if (mq) {
                bcx_llm_eval(mq, ids, n); std::vector<float> lq(vocab); bcx_llm_logits(mq, lq.data(), vocab);
                double dot = 0, na = 0, nb = 0; for (int i = 0; i < vocab; i++) { dot += lq[i] * l2[i]; na += lq[i] * lq[i]; nb += l2[i] * l2[i]; }
                double cos = dot / std::sqrt(na * nb);
                std::printf("     q8 vs f32 logits cosine = %.5f\n", cos);
                CHECK(cos > 0.995, "Q8_0 logits track F32");
                bcx_llm_free(mq);
            }
            CHECK(bcx_gguf_quantize(path, "bcx_tiny_test_q4.gguf", 2, 2, err, sizeof err) == 0, "quantize to Q4_0");
            void* m4 = bcx_llm_load("bcx_tiny_test_q4.gguf", 128, 1, err, sizeof err); CHECK(m4 != nullptr, "load Q4_0 model");
            if (m4) { CHECK(bcx_llm_eval(m4, ids, n) == 0, "eval Q4_0 model"); bcx_llm_free(m4); }
            bcx_llm_free(m);
        }
        std::remove(path); std::remove(qpath); std::remove("bcx_tiny_test_q4.gguf");
        // Phi-3 fused tensors give exactly the logits of the same weights stored split (Qwen2 layout, same NeoX rope)
        CHECK(bcx_gguf_write_tiny_model("t_qwen2.gguf", 77, "qwen2") == 0 && bcx_gguf_write_tiny_model("t_phi3.gguf", 77, "phi3") == 0, "write qwen2 + phi3 twins");
        void* a = bcx_llm_load("t_qwen2.gguf", 64, 2, err, sizeof err); void* b = bcx_llm_load("t_phi3.gguf", 64, 2, err, sizeof err);
        CHECK(a && b, "load qwen2 + phi3 twins");
        if (a && b) {
            int32_t ids[32]; int n = bcx_llm_tokenize(a, "hello world and the test", 1, 1, ids, 32);
            bcx_llm_eval(a, ids, n); bcx_llm_eval(b, ids, n);
            int V = bcx_llm_logits(a, nullptr, 0); std::vector<float> la(V), lb(V); bcx_llm_logits(a, la.data(), V); bcx_llm_logits(b, lb.data(), V);
            float d = 0; for (int i = 0; i < V; i++) d = std::fmax(d, std::fabs(la[i] - lb[i]));
            CHECK(d < 1e-4f, "phi3 fused qkv and gate|up match split weights");
            // batched prompt evaluation equals token-by-token evaluation
            bcx_llm_truncate(a, 0); for (int i = 0; i < n; i++) bcx_llm_eval(a, ids + i, 1);
            std::vector<float> lc(V); bcx_llm_logits(a, lc.data(), V);
            d = 0; for (int i = 0; i < V; i++) d = std::fmax(d, std::fabs(la[i] - lc[i]));
            CHECK(d < 1e-4f, "batched prompt eval matches one-token-at-a-time");
        }
        bcx_llm_free(a); bcx_llm_free(b);
        CHECK(bcx_gguf_write_tiny_model("t_gemma3.gguf", 5, "gemma3") == 0, "write tiny gemma3");
        void* gm = bcx_llm_load("t_gemma3.gguf", 64, 2, err, sizeof err); CHECK(gm != nullptr, err[0] ? err : "load tiny gemma3");
        if (gm) {
            int32_t ids[32]; int n = bcx_llm_tokenize(gm, "hello world and the test hello world", 1, 1, ids, 32);
            CHECK(bcx_llm_eval(gm, ids, n) == 0, "gemma3 eval with sliding window shorter than the prompt");
            int V = bcx_llm_logits(gm, nullptr, 0); std::vector<float> lg(V); bcx_llm_logits(gm, lg.data(), V);
            bool fin = true; for (float f : lg) if (!std::isfinite(f)) fin = false;
            CHECK(fin, "gemma3 logits are finite");
            bcx_llm_free(gm);
        }
        CHECK(bcx_gguf_write_tiny_model("t_x.gguf", 1, "mamba") == -2, "unknown tiny arch rejected");
        std::remove("t_qwen2.gguf"); std::remove("t_phi3.gguf"); std::remove("t_gemma3.gguf");
    }
    std::printf(failures ? "\n%d FAILURE(S)\n" : "\nall bcxcore checks passed\n", failures);
    return failures ? 1 : 0;
}
