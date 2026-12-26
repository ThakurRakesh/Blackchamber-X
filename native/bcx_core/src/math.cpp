// Tensor kernels and vector magnitude / similarity search.
#include "../include/bcx_core.h"
#include "common.hpp"
#include <queue>

using namespace bcx;

extern "C" {

BCX_API int32_t bcx_version(void) { return 10000; } // 1.0.0
BCX_API int32_t bcx_hardware_threads(void) { return clamp_threads(0); }

BCX_API void bcx_matmul_f32(const float* a, const float* b, float* c, int32_t m, int32_t k, int32_t n, int32_t threads) {
    // i-k-j order keeps B and C rows streaming through cache.
    auto rows = [&](int64_t r0, int64_t r1) {
        for (int64_t i = r0; i < r1; i++) {
            float* ci = c + i * n;
            std::fill(ci, ci + n, 0.f);
            const float* ai = a + i * k;
            for (int64_t p = 0; p < k; p++) {
                float av = ai[p]; if (av == 0.f) continue;
                const float* bp = b + p * n;
                for (int64_t j = 0; j < n; j++) ci[j] += av * bp[j];
            }
        }
    };
    if (m >= 4 || (int64_t)m * k * n < 65536) { parallel_for(m, (int64_t)m * k * n < 65536 ? 1 : threads, rows); return; }
    // few rows: split the output columns instead
    parallel_for(n, threads, [&](int64_t j0, int64_t j1) {
        for (int64_t i = 0; i < m; i++) {
            float* ci = c + i * n; const float* ai = a + i * k;
            for (int64_t j = j0; j < j1; j++) ci[j] = 0.f;
            for (int64_t p = 0; p < k; p++) { float av = ai[p]; const float* bp = b + p * n; for (int64_t j = j0; j < j1; j++) ci[j] += av * bp[j]; }
        }
    }, 64);
}

BCX_API void bcx_matmul_bt_f32(const float* a, const float* b, float* c, int32_t m, int32_t k, int32_t n, int32_t threads) {
    int64_t work = (int64_t)m * k * n;
    parallel_for((int64_t)m * n, work < 65536 ? 1 : threads, [&](int64_t s, int64_t e) {
        for (int64_t idx = s; idx < e; idx++) { int64_t i = idx / n, j = idx % n; c[idx] = dot_f32(a + i * k, b + j * k, k); }
    }, 16);
}

BCX_API void bcx_matmul_at_acc_f32(const float* a, const float* b, float* c, int32_t m, int32_t k, int32_t n, int32_t threads) {
    // c[p, j] += sum_i a[i,p] * b[i,j]; split over p so threads never share a row of c.
    int64_t work = (int64_t)m * k * n;
    parallel_for(k, work < 65536 ? 1 : threads, [&](int64_t p0, int64_t p1) {
        for (int64_t i = 0; i < m; i++) {
            const float* bi = b + i * n;
            for (int64_t p = p0; p < p1; p++) {
                float av = a[i * k + p]; if (av == 0.f) continue;
                float* cp = c + p * n;
                for (int64_t j = 0; j < n; j++) cp[j] += av * bi[j];
            }
        }
    });
}

BCX_API void bcx_softmax_rows(float* x, int32_t rows, int32_t cols) {
    for (int32_t r = 0; r < rows; r++) {
        float* v = x + (int64_t)r * cols; float mx = v[0];
        for (int32_t j = 1; j < cols; j++) mx = std::max(mx, v[j]);
        float s = 0; for (int32_t j = 0; j < cols; j++) { v[j] = std::exp(v[j] - mx); s += v[j]; }
        float inv = 1.f / s; for (int32_t j = 0; j < cols; j++) v[j] *= inv;
    }
}

BCX_API void bcx_rmsnorm(const float* x, const float* w, float* out, int32_t rows, int32_t cols, float eps) {
    for (int32_t r = 0; r < rows; r++) {
        const float* v = x + (int64_t)r * cols; float* o = out + (int64_t)r * cols;
        float ss = dot_f32(v, v, cols) / cols; float sc = 1.f / std::sqrt(ss + eps);
        for (int32_t j = 0; j < cols; j++) o[j] = v[j] * sc * (w ? w[j] : 1.f);
    }
}

BCX_API void bcx_silu(float* x, int32_t n) { for (int32_t i = 0; i < n; i++) x[i] = x[i] / (1.f + std::exp(-x[i])); }

BCX_API void bcx_gelu(float* x, int32_t n) {
    const float c = 0.7978845608f;
    for (int32_t i = 0; i < n; i++) { float v = x[i]; x[i] = 0.5f * v * (1.f + std::tanh(c * (v + 0.044715f * v * v * v))); }
}

// ---------------------------------------------------------------- vectors
BCX_API float bcx_l2norm(const float* v, int32_t n) { return std::sqrt(dot_f32(v, v, n)); }

BCX_API void bcx_normalize_rows(float* m, int32_t rows, int32_t dim) {
    for (int32_t r = 0; r < rows; r++) {
        float* v = m + (int64_t)r * dim; float nrm = std::sqrt(dot_f32(v, v, dim));
        if (nrm > 0) { float inv = 1.f / nrm; for (int32_t j = 0; j < dim; j++) v[j] *= inv; }
    }
}

BCX_API float bcx_cosine(const float* a, const float* b, int32_t n) {
    float na = std::sqrt(dot_f32(a, a, n)), nb = std::sqrt(dot_f32(b, b, n));
    if (na == 0 || nb == 0) return 0.f;
    return dot_f32(a, b, n) / (na * nb);
}

namespace {
struct Hit { float s; int32_t i; bool operator>(const Hit& o) const { return s > o.s || (s == o.s && i < o.i); } };
int32_t take_topk(std::vector<Hit>& all, int32_t k, int32_t* oi, float* os) {
    k = std::min<int32_t>(k, (int32_t)all.size());
    if (k <= 0) return 0;
    std::partial_sort(all.begin(), all.begin() + k, all.end(), [](const Hit& x, const Hit& y) { return x > y; });
    for (int32_t i = 0; i < k; i++) { oi[i] = all[i].i; os[i] = all[i].s; }
    return k;
}
}

BCX_API int32_t bcx_topk_cosine(const float* matrix, int32_t rows, int32_t dim, const float* query, int32_t k,
                                int32_t* out_index, float* out_score, int32_t threads) {
    if (rows <= 0 || dim <= 0 || k <= 0) return 0;
    float qn = std::sqrt(dot_f32(query, query, dim)); if (qn == 0) qn = 1;
    std::vector<Hit> all((size_t)rows);
    parallel_for(rows, (int64_t)rows * dim < 200000 ? 1 : threads, [&](int64_t s, int64_t e) {
        for (int64_t r = s; r < e; r++) {
            const float* v = matrix + r * dim; float vn = std::sqrt(dot_f32(v, v, dim));
            all[(size_t)r] = {vn > 0 ? dot_f32(v, query, dim) / (vn * qn) : 0.f, (int32_t)r};
        }
    }, 256);
    return take_topk(all, k, out_index, out_score);
}

BCX_API void bcx_quantize_rows_i8(const float* m, int32_t rows, int32_t dim, int8_t* out_q, float* out_scale) {
    for (int32_t r = 0; r < rows; r++) {
        const float* v = m + (int64_t)r * dim; float nrm = std::sqrt(dot_f32(v, v, dim)); if (nrm == 0) nrm = 1;
        float amax = 0; for (int32_t j = 0; j < dim; j++) amax = std::max(amax, std::fabs(v[j] / nrm));
        float sc = amax > 0 ? amax / 127.f : 1.f; out_scale[r] = sc;
        for (int32_t j = 0; j < dim; j++) out_q[(int64_t)r * dim + j] = (int8_t)std::lround(v[j] / nrm / sc);
    }
}

BCX_API int32_t bcx_topk_i8(const int8_t* q, const float* scale, int32_t rows, int32_t dim, const float* query, int32_t k,
                            int32_t* out_index, float* out_score) {
    if (rows <= 0 || dim <= 0 || k <= 0) return 0;
    float qn = std::sqrt(dot_f32(query, query, dim)); if (qn == 0) qn = 1;
    std::vector<Hit> all((size_t)rows);
    for (int32_t r = 0; r < rows; r++) {
        const int8_t* v = q + (int64_t)r * dim; float s = 0;
        for (int32_t j = 0; j < dim; j++) s += v[j] * query[j];
        all[(size_t)r] = {s * scale[r] / qn, r};
    }
    return take_topk(all, k, out_index, out_score);
}

} // extern "C"
