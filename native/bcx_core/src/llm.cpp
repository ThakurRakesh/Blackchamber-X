// Local LLM runner for GGUF models: tokenizer (SentencePiece + byte-level BPE), Llama-family forward
// pass with KV cache, sampler, quantizer, and a tiny-model writer for tests. In-house implementation.
#include "../include/bcx_core.h"
#include "gguf.hpp"
#include <condition_variable>
#include <mutex>
#include <queue>
#include <random>
#include <sstream>
#include <unordered_map>

using namespace bcx;

namespace {

// ---------------------------------------------------------------- thread pool
class Pool {
public:
    explicit Pool(int n) : n_(std::max(1, n)) { for (int i = 1; i < n_; i++) th_.emplace_back([this, i] { worker(i); }); }
    ~Pool() { { std::lock_guard<std::mutex> l(m_); stop_ = true; } cv_.notify_all(); for (auto& t : th_) t.join(); }
    int size() const { return n_; }
    void run(const std::function<void(int)>& fn) {
        if (n_ == 1) { fn(0); return; }
        { std::lock_guard<std::mutex> l(m_); job_ = &fn; pending_ = n_ - 1; gen_++; }
        cv_.notify_all();
        fn(0);
        std::unique_lock<std::mutex> l(m_); done_.wait(l, [this] { return pending_ == 0; });
    }
private:
    void worker(int i) {
        uint64_t seen = 0;
        for (;;) {
            const std::function<void(int)>* f;
            { std::unique_lock<std::mutex> l(m_); cv_.wait(l, [&] { return stop_ || gen_ != seen; }); if (stop_) return; seen = gen_; f = job_; }
            (*f)(i);
            { std::lock_guard<std::mutex> l(m_); if (--pending_ == 0) done_.notify_one(); }
        }
    }
    int n_; std::vector<std::thread> th_; std::mutex m_; std::condition_variable cv_, done_;
    const std::function<void(int)>* job_ = nullptr; uint64_t gen_ = 0; int pending_ = 0; bool stop_ = false;
};

// ---------------------------------------------------------------- UTF-8 helpers
int utf8_len(unsigned char c) { return c < 0x80 ? 1 : (c >> 5) == 6 ? 2 : (c >> 4) == 14 ? 3 : (c >> 3) == 30 ? 4 : 1; }

std::vector<uint32_t> to_cps(const std::string& s) {
    std::vector<uint32_t> out; size_t i = 0;
    while (i < s.size()) {
        unsigned char c = (unsigned char)s[i]; int n = utf8_len(c); if (i + n > s.size()) n = 1;
        uint32_t cp = n == 1 ? c : n == 2 ? (c & 0x1F) : n == 3 ? (c & 0x0F) : (c & 0x07);
        for (int k = 1; k < n; k++) cp = (cp << 6) | ((unsigned char)s[i + k] & 0x3F);
        out.push_back(cp); i += n;
    }
    return out;
}

std::string cp_to_utf8(uint32_t cp) {
    std::string o;
    if (cp < 0x80) o += (char)cp;
    else if (cp < 0x800) { o += (char)(0xC0 | (cp >> 6)); o += (char)(0x80 | (cp & 0x3F)); }
    else if (cp < 0x10000) { o += (char)(0xE0 | (cp >> 12)); o += (char)(0x80 | ((cp >> 6) & 0x3F)); o += (char)(0x80 | (cp & 0x3F)); }
    else { o += (char)(0xF0 | (cp >> 18)); o += (char)(0x80 | ((cp >> 12) & 0x3F)); o += (char)(0x80 | ((cp >> 6) & 0x3F)); o += (char)(0x80 | (cp & 0x3F)); }
    return o;
}

// ---------------------------------------------------------------- tokenizer
enum TokType { TT_NORMAL = 1, TT_UNKNOWN = 2, TT_CONTROL = 3, TT_USER = 4, TT_UNUSED = 5, TT_BYTE = 6 };

struct Vocab {
    bool spm = true;
    std::vector<std::string> tokens; std::vector<float> scores; std::vector<int32_t> types;
    std::unordered_map<std::string, int32_t> lookup;
    std::unordered_map<std::string, int32_t> merge_rank; // "left right"
    std::vector<std::pair<std::string, int32_t>> specials;  // longest first
    int32_t bos = -1, eos = -1, unk = -1, eot = -1;
    bool add_bos = true, add_space_prefix = true;
    std::vector<int32_t> eog;
    uint32_t byte_enc[256]; std::unordered_map<uint32_t, uint8_t> byte_dec;
    std::string model;

    void load(const Gguf& g) {
        model = g.get_str("tokenizer.ggml.model", "llama");
        tokens = g.get_str_array("tokenizer.ggml.tokens");
        if (tokens.empty()) throw std::runtime_error("model has no tokenizer vocabulary");
        scores = g.get_f32_array("tokenizer.ggml.scores");
        types = g.get_i32_array("tokenizer.ggml.token_type");
        scores.resize(tokens.size(), 0.f); types.resize(tokens.size(), TT_NORMAL);
        spm = model == "llama";
        if (!spm && model != "gpt2") throw std::runtime_error("tokenizer '" + model + "' is not supported (llama, gpt2)");
        for (size_t i = 0; i < tokens.size(); i++) lookup.emplace(tokens[i], (int32_t)i);
        auto merges = g.get_str_array("tokenizer.ggml.merges");
        for (size_t i = 0; i < merges.size(); i++) merge_rank.emplace(merges[i], (int32_t)i);
        bos = (int32_t)g.get_int("tokenizer.ggml.bos_token_id", spm ? 1 : -1);
        eos = (int32_t)g.get_int("tokenizer.ggml.eos_token_id", spm ? 2 : -1);
        unk = (int32_t)g.get_int("tokenizer.ggml.unknown_token_id", spm ? 0 : -1);
        eot = (int32_t)g.get_int("tokenizer.ggml.eot_token_id", -1);
        add_bos = g.get_bool("tokenizer.ggml.add_bos_token", spm);
        add_space_prefix = g.get_bool("tokenizer.ggml.add_space_prefix", spm);
        for (size_t i = 0; i < tokens.size(); i++)
            if ((types[i] == TT_CONTROL || types[i] == TT_USER) && !tokens[i].empty()) specials.push_back({tokens[i], (int32_t)i});
        std::sort(specials.begin(), specials.end(), [](auto& a, auto& b) { return a.first.size() > b.first.size(); });
        static const char* eog_names[] = {"<|im_end|>", "<|eot_id|>", "<|end|>", "<end_of_turn>", "<|endoftext|>", "<|end_of_text|>", "</s>", "<|eom_id|>"};
        for (auto n : eog_names) { auto it = lookup.find(n); if (it != lookup.end() && types[it->second] == TT_CONTROL) eog.push_back(it->second); }
        if (eos >= 0) eog.push_back(eos);
        if (eot >= 0) eog.push_back(eot);
        // GPT-2 byte <-> unicode table
        int n = 0;
        for (int b = 0; b < 256; b++) {
            bool direct = (b >= 33 && b <= 126) || (b >= 161 && b <= 172) || (b >= 174 && b <= 255);
            byte_enc[b] = direct ? (uint32_t)b : (uint32_t)(256 + n++);
            byte_dec[byte_enc[b]] = (uint8_t)b;
        }
    }

    bool is_eog(int32_t t) const { return std::find(eog.begin(), eog.end(), t) != eog.end(); }

    int32_t byte_token(uint8_t b) const {
        char buf[8]; std::snprintf(buf, sizeof buf, "<0x%02X>", b);
        auto it = lookup.find(buf); return it != lookup.end() ? it->second : unk;
    }

    void spm_encode(const std::string& raw, bool prefix, std::vector<int32_t>& out) const {
        std::string text;
        if (prefix && add_space_prefix) text += "\xE2\x96\x81";
        for (char c : raw) { if (c == ' ') text += "\xE2\x96\x81"; else text += c; }
        struct Sym { size_t start, n; int prev, next; };
        std::vector<Sym> sym;
        for (size_t i = 0; i < text.size();) {
            size_t n = std::min<size_t>(utf8_len((unsigned char)text[i]), text.size() - i);
            sym.push_back({i, n, (int)sym.size() - 1, (int)sym.size() + 1}); i += n;
        }
        if (sym.empty()) return;
        sym.back().next = -1;
        struct Big { float score; int left, right; size_t size; };
        auto cmp = [](const Big& a, const Big& b) { return a.score < b.score || (a.score == b.score && a.left > b.left); };
        std::priority_queue<Big, std::vector<Big>, decltype(cmp)> pq(cmp);
        auto try_add = [&](int l, int r) {
            if (l < 0 || r < 0) return;
            std::string s = text.substr(sym[l].start, sym[l].n + sym[r].n);
            auto it = lookup.find(s); if (it == lookup.end()) return;
            pq.push({scores[it->second], l, r, s.size()});
        };
        for (size_t i = 1; i < sym.size(); i++) try_add((int)i - 1, (int)i);
        while (!pq.empty()) {
            Big b = pq.top(); pq.pop();
            auto& L = sym[b.left]; auto& R = sym[b.right];
            if (L.n == 0 || R.n == 0 || L.n + R.n != b.size) continue;
            L.n += R.n; R.n = 0; L.next = R.next; if (R.next >= 0) sym[R.next].prev = b.left;
            try_add(L.prev, b.left); try_add(b.left, L.next);
        }
        for (int i = 0; i != -1; i = sym[i].next) {
            std::string s = text.substr(sym[i].start, sym[i].n);
            auto it = lookup.find(s);
            if (it != lookup.end()) out.push_back(it->second);
            else for (unsigned char c : s) out.push_back(byte_token(c));
        }
    }

    static bool is_letter(uint32_t c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= 0xC0 && !is_space(c) && c != 0x2014 && c != 0x2013 && !(c >= 0x2000 && c <= 0x206F) && !(c >= 0x3000 && c <= 0x303F)); }
    static bool is_digit(uint32_t c) { return c >= '0' && c <= '9'; }
    static bool is_space(uint32_t c) { return c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == 0x0B || c == 0x0C || c == 0xA0 || c == 0x3000; }
    static bool is_nl(uint32_t c) { return c == '\n' || c == '\r'; }

    // Approximates the GPT-2 / Llama-3 / Qwen pre-tokenizer regex.
    std::vector<std::string> pretokenize(const std::string& s) const {
        auto cp = to_cps(s); std::vector<std::string> out; size_t i = 0, n = cp.size();
        auto emit = [&](size_t a, size_t b) { std::string w; for (size_t k = a; k < b; k++) w += cp_to_utf8(cp[k]); out.push_back(w); };
        auto lower = [](uint32_t c) { return c >= 'A' && c <= 'Z' ? c + 32 : c; };
        auto other = [&](uint32_t c) { return !is_space(c) && !is_letter(c) && !is_digit(c); };
        while (i < n) {
            uint32_t c = cp[i];
            if (c == '\'' && i + 1 < n) {
                uint32_t a = lower(cp[i + 1]), b = i + 2 < n ? lower(cp[i + 2]) : 0;
                if ((a == 'r' && b == 'e') || (a == 'v' && b == 'e') || (a == 'l' && b == 'l')) { emit(i, i + 3); i += 3; continue; }
                if (a == 's' || a == 't' || a == 'm' || a == 'd') { emit(i, i + 2); i += 2; continue; }
            }
            if (is_letter(c) || (!is_nl(c) && !is_letter(c) && !is_digit(c) && i + 1 < n && is_letter(cp[i + 1]))) {
                size_t j = i + (is_letter(c) ? 0 : 1); while (j < n && is_letter(cp[j])) j++; emit(i, j); i = j; continue;
            }
            if (is_digit(c)) { size_t j = i; while (j < n && is_digit(cp[j]) && j - i < 3) j++; emit(i, j); i = j; continue; }
            size_t k = (c == ' ' && i + 1 < n && other(cp[i + 1])) ? i + 1 : i;
            if (other(cp[k])) { size_t j = k; while (j < n && other(cp[j])) j++; while (j < n && is_nl(cp[j])) j++; emit(i, j); i = j; continue; }
            size_t j = i; while (j < n && is_space(cp[j])) j++;
            size_t last_nl = std::string::npos; for (size_t q = i; q < j; q++) if (is_nl(cp[q])) last_nl = q;
            if (last_nl != std::string::npos) { emit(i, last_nl + 1); i = last_nl + 1; continue; }
            if (j < n && j - i > 1) { emit(i, j - 1); i = j - 1; continue; }
            emit(i, j); i = j;
        }
        return out;
    }

    void bpe_encode(const std::string& raw, std::vector<int32_t>& out) const {
        for (auto& word : pretokenize(raw)) {
            std::vector<std::string> sy;
            for (unsigned char b : word) sy.push_back(cp_to_utf8(byte_enc[b]));
            while (sy.size() > 1) {
                int best = -1; int32_t best_rank = INT32_MAX;
                for (size_t i = 0; i + 1 < sy.size(); i++) {
                    auto it = merge_rank.find(sy[i] + " " + sy[i + 1]);
                    if (it != merge_rank.end() && it->second < best_rank) { best_rank = it->second; best = (int)i; }
                }
                if (best < 0) break;
                sy[best] += sy[best + 1]; sy.erase(sy.begin() + best + 1);
            }
            for (auto& s : sy) { auto it = lookup.find(s); if (it != lookup.end()) out.push_back(it->second); else if (unk >= 0) out.push_back(unk); }
        }
    }

    std::vector<int32_t> encode(const std::string& text, bool with_bos, bool parse_special) const {
        std::vector<int32_t> out;
        if (with_bos && add_bos && bos >= 0) out.push_back(bos);
        size_t i = 0, seg = 0; bool first = true;
        auto flush = [&](size_t end) {
            if (end > seg) { std::string part = text.substr(seg, end - seg); if (spm) spm_encode(part, first, out); else bpe_encode(part, out); }
            first = false;
        };
        while (parse_special && i < text.size()) {
            bool hit = false;
            if (text[i] == '<' || text[i] == '[') {
                for (auto& sp : specials) {
                    if (text.compare(i, sp.first.size(), sp.first) == 0) { flush(i); out.push_back(sp.second); i += sp.first.size(); seg = i; hit = true; break; }
                }
            }
            if (!hit) i++;
        }
        flush(text.size());
        return out;
    }

    std::string token_bytes(int32_t id) const {
        if (id < 0 || (size_t)id >= tokens.size()) return {};
        int t = types[id]; const std::string& s = tokens[id];
        if (t == TT_CONTROL || t == TT_UNKNOWN || t == TT_UNUSED) return {};
        if (spm) {
            if (t == TT_BYTE && s.size() == 6) return std::string(1, (char)std::stoi(s.substr(3, 2), nullptr, 16));
            std::string o; for (size_t i = 0; i < s.size();) {
                if (s.compare(i, 3, "\xE2\x96\x81") == 0) { o += ' '; i += 3; } else o += s[i++];
            }
            return o;
        }
        if (t == TT_USER) return s;
        std::string o; for (uint32_t c : to_cps(s)) { auto it = byte_dec.find(c); if (it != byte_dec.end()) o += (char)it->second; }
        return o;
    }
};

// ---------------------------------------------------------------- model
struct Layer {
    std::vector<float> attn_norm, ffn_norm, bq, bk, bv, q_norm, k_norm;
    const TensorInfo *wq = nullptr, *wk = nullptr, *wv = nullptr, *wo = nullptr, *gate = nullptr, *up = nullptr, *down = nullptr;
};

std::vector<float> load_vec(const Gguf& g, const std::string& name, bool required, int64_t expect) {
    auto* t = g.tensor(name);
    if (!t) { if (required) throw std::runtime_error("missing tensor " + name); return {}; }
    std::vector<float> v((size_t)t->elements()); dequantize_row(t->type, t->data, v.data(), t->elements());
    if (expect > 0 && (int64_t)v.size() != expect) throw std::runtime_error("tensor " + name + " has wrong size");
    return v;
}

struct Llm {
    std::unique_ptr<Gguf> g;
    Vocab vocab;
    std::string arch;
    int n_vocab = 0, n_embd = 0, n_layer = 0, n_head = 0, n_head_kv = 0, n_ff = 0, head_dim = 0, n_ctx = 0, n_ctx_train = 0;
    float eps = 1e-5f, rope_base = 10000.f; bool neox = false;
    std::vector<float> rope_factors, out_norm;
    const TensorInfo *tok_embd = nullptr, *output = nullptr;
    std::vector<Layer> layers;
    std::vector<float> kcache, vcache; // [layer][pos][n_head_kv*head_dim]
    std::vector<int32_t> history;
    std::vector<float> logits;
    std::unique_ptr<Pool> pool;
    std::mt19937_64 rng{0xB1AC4u};
    // scratch
    std::vector<float> x, xb, xb2, q, k, v, att_out, hb, hb2;
    std::vector<std::vector<float>> scratch;

    void load(const std::string& path, int ctx, int threads) {
        g = std::make_unique<Gguf>(path);
        arch = g->get_str("general.architecture", "llama");
        static const char* ok[] = {"llama", "mistral", "qwen2", "qwen3", "granite", "internlm2", "deepseek2-lite"};
        bool supported = false; for (auto a : ok) if (arch == a) supported = true;
        if (!supported) throw std::runtime_error("architecture '" + arch + "' is not supported yet (llama, mistral, qwen2, qwen3)");
        neox = arch == "qwen2" || arch == "qwen3";
        auto key = [&](const char* s) { return arch + "." + s; };
        n_embd = (int)g->get_int(key("embedding_length"), 0);
        n_layer = (int)g->get_int(key("block_count"), 0);
        n_head = (int)g->get_int(key("attention.head_count"), 0);
        n_head_kv = (int)g->get_int(key("attention.head_count_kv"), n_head);
        n_ff = (int)g->get_int(key("feed_forward_length"), 0);
        n_ctx_train = (int)g->get_int(key("context_length"), 2048);
        eps = (float)g->get_float(key("attention.layer_norm_rms_epsilon"), 1e-5);
        rope_base = (float)g->get_float(key("rope.freq_base"), 10000.0);
        if (n_embd <= 0 || n_layer <= 0 || n_head <= 0 || n_head_kv <= 0 || n_head % n_head_kv) throw std::runtime_error("model hyper-parameters are missing or invalid");
        head_dim = (int)g->get_int(key("attention.key_length"), n_embd / n_head);
        vocab.load(*g);
        tok_embd = g->tensor("token_embd.weight");
        if (!tok_embd) throw std::runtime_error("missing tensor token_embd.weight");
        n_vocab = (int)tok_embd->ne[1];
        output = g->tensor("output.weight"); if (!output) output = tok_embd;
        out_norm = load_vec(*g, "output_norm.weight", true, n_embd);
        rope_factors = load_vec(*g, "rope_freqs.weight", false, head_dim / 2);
        layers.resize(n_layer);
        for (int l = 0; l < n_layer; l++) {
            auto p = "blk." + std::to_string(l) + ".";
            auto& L = layers[l];
            auto req = [&](const std::string& n) { auto* t = g->tensor(p + n); if (!t) throw std::runtime_error("missing tensor " + p + n); return t; };
            L.attn_norm = load_vec(*g, p + "attn_norm.weight", true, n_embd);
            L.ffn_norm = load_vec(*g, p + "ffn_norm.weight", true, n_embd);
            L.wq = req("attn_q.weight"); L.wk = req("attn_k.weight"); L.wv = req("attn_v.weight"); L.wo = req("attn_output.weight");
            L.gate = req("ffn_gate.weight"); L.up = req("ffn_up.weight"); L.down = req("ffn_down.weight");
            L.bq = load_vec(*g, p + "attn_q.bias", false, (int64_t)n_head * head_dim);
            L.bk = load_vec(*g, p + "attn_k.bias", false, (int64_t)n_head_kv * head_dim);
            L.bv = load_vec(*g, p + "attn_v.bias", false, (int64_t)n_head_kv * head_dim);
            L.q_norm = load_vec(*g, p + "attn_q_norm.weight", false, head_dim);
            L.k_norm = load_vec(*g, p + "attn_k_norm.weight", false, head_dim);
            if (n_ff <= 0) n_ff = (int)L.gate->ne[1];
        }
        n_ctx = ctx > 0 ? std::min(ctx, std::max(n_ctx_train, 256)) : std::min(n_ctx_train, 4096);
        n_ctx = std::max(n_ctx, 16);
        size_t kv = (size_t)n_layer * n_ctx * n_head_kv * head_dim;
        kcache.assign(kv, 0.f); vcache.assign(kv, 0.f);
        pool = std::make_unique<Pool>(clamp_threads(threads));
        x.resize(n_embd); xb.resize(n_embd); xb2.resize(n_embd);
        q.resize((size_t)n_head * head_dim); k.resize((size_t)n_head_kv * head_dim); v.resize((size_t)n_head_kv * head_dim);
        att_out.resize((size_t)n_head * head_dim); hb.resize(n_ff); hb2.resize(n_ff); logits.resize(n_vocab);
        int64_t widest = std::max<int64_t>({n_embd, n_ff, (int64_t)n_head * head_dim});
        scratch.assign(pool->size(), std::vector<float>((size_t)widest));
    }

    void matvec(const TensorInfo* w, const float* in, float* out) {
        int64_t cols = w->ne[0], rows = w->ne[1]; size_t rb = row_bytes(w->type, cols); int nt = pool->size();
        pool->run([&](int t) {
            int64_t chunk = (rows + nt - 1) / nt, r0 = t * chunk, r1 = std::min(rows, r0 + chunk);
            float* sc = scratch[t].data();
            for (int64_t r = r0; r < r1; r++) out[r] = row_dot(w->type, w->data + r * rb, in, cols, sc);
        });
    }

    void rope(float* vec, int heads, int pos) {
        int half = head_dim / 2;
        for (int h = 0; h < heads; h++) {
            float* hv = vec + (size_t)h * head_dim;
            for (int i = 0; i < half; i++) {
                float freq = std::pow(rope_base, -2.f * i / head_dim);
                if (!rope_factors.empty()) freq /= rope_factors[i];
                float th = pos * freq, c = std::cos(th), s = std::sin(th);
                int a = neox ? i : 2 * i, b = neox ? i + half : 2 * i + 1;
                float x0 = hv[a], x1 = hv[b]; hv[a] = x0 * c - x1 * s; hv[b] = x0 * s + x1 * c;
            }
        }
    }

    void rms(const float* in, const std::vector<float>& w, float* out, int n) {
        float ss = dot_f32(in, in, n) / n, sc = 1.f / std::sqrt(ss + eps);
        for (int i = 0; i < n; i++) out[i] = in[i] * sc * w[i];
    }

    int eval_one(int32_t token) {
        int pos = (int)history.size();
        if (pos >= n_ctx) return -1;
        if (token < 0 || token >= n_vocab) throw std::runtime_error("token id out of range");
        dequantize_row(tok_embd->type, tok_embd->data + (size_t)token * row_bytes(tok_embd->type, n_embd), x.data(), n_embd);
        int kvd = n_head_kv * head_dim, group = n_head / n_head_kv;
        float inv_sqrt = 1.f / std::sqrt((float)head_dim);
        for (int l = 0; l < n_layer; l++) {
            auto& L = layers[l];
            rms(x.data(), L.attn_norm, xb.data(), n_embd);
            matvec(L.wq, xb.data(), q.data()); matvec(L.wk, xb.data(), k.data()); matvec(L.wv, xb.data(), v.data());
            if (!L.bq.empty()) for (size_t i = 0; i < q.size(); i++) q[i] += L.bq[i];
            if (!L.bk.empty()) for (size_t i = 0; i < k.size(); i++) k[i] += L.bk[i];
            if (!L.bv.empty()) for (size_t i = 0; i < v.size(); i++) v[i] += L.bv[i];
            if (!L.q_norm.empty()) for (int h = 0; h < n_head; h++) rms(q.data() + (size_t)h * head_dim, L.q_norm, q.data() + (size_t)h * head_dim, head_dim);
            if (!L.k_norm.empty()) for (int h = 0; h < n_head_kv; h++) rms(k.data() + (size_t)h * head_dim, L.k_norm, k.data() + (size_t)h * head_dim, head_dim);
            rope(q.data(), n_head, pos); rope(k.data(), n_head_kv, pos);
            float* kc = kcache.data() + ((size_t)l * n_ctx) * kvd; float* vc = vcache.data() + ((size_t)l * n_ctx) * kvd;
            std::memcpy(kc + (size_t)pos * kvd, k.data(), (size_t)kvd * 4);
            std::memcpy(vc + (size_t)pos * kvd, v.data(), (size_t)kvd * 4);
            int nt = pool->size();
            pool->run([&](int t) {
                std::vector<float> att((size_t)pos + 1);
                for (int h = t; h < n_head; h += nt) {
                    int kh = h / group; const float* qh = q.data() + (size_t)h * head_dim;
                    float mx = -1e30f;
                    for (int p = 0; p <= pos; p++) { att[p] = dot_f32(qh, kc + (size_t)p * kvd + (size_t)kh * head_dim, head_dim) * inv_sqrt; mx = std::max(mx, att[p]); }
                    float sum = 0; for (int p = 0; p <= pos; p++) { att[p] = std::exp(att[p] - mx); sum += att[p]; }
                    float* o = att_out.data() + (size_t)h * head_dim; std::fill(o, o + head_dim, 0.f);
                    for (int p = 0; p <= pos; p++) {
                        float a = att[p] / sum; const float* vv = vc + (size_t)p * kvd + (size_t)kh * head_dim;
                        for (int d = 0; d < head_dim; d++) o[d] += a * vv[d];
                    }
                }
            });
            matvec(L.wo, att_out.data(), xb2.data());
            for (int i = 0; i < n_embd; i++) x[i] += xb2[i];
            rms(x.data(), L.ffn_norm, xb.data(), n_embd);
            matvec(L.gate, xb.data(), hb.data()); matvec(L.up, xb.data(), hb2.data());
            for (int i = 0; i < n_ff; i++) { float gv = hb[i]; hb[i] = gv / (1.f + std::exp(-gv)) * hb2[i]; }
            matvec(L.down, hb.data(), xb2.data());
            for (int i = 0; i < n_embd; i++) x[i] += xb2[i];
        }
        rms(x.data(), out_norm, xb.data(), n_embd);
        matvec(output, xb.data(), logits.data());
        history.push_back(token);
        return 0;
    }

    int32_t sample(float temp, int top_k, float top_p, float min_p, float rep, int rep_n) {
        std::vector<float> lg = logits;
        if (rep > 0 && rep != 1.f && rep_n != 0) {
            size_t n = rep_n < 0 ? history.size() : std::min(history.size(), (size_t)rep_n);
            std::vector<bool> seen(lg.size(), false);
            for (size_t i = history.size() - n; i < history.size(); i++) {
                int32_t t = history[i]; if (t < 0 || (size_t)t >= lg.size() || seen[t]) continue; seen[t] = true;
                lg[t] = lg[t] > 0 ? lg[t] / rep : lg[t] * rep;
            }
        }
        if (temp <= 0) return (int32_t)(std::max_element(lg.begin(), lg.end()) - lg.begin());
        std::vector<std::pair<float, int32_t>> c(lg.size());
        for (size_t i = 0; i < lg.size(); i++) c[i] = {lg[i] / temp, (int32_t)i};
        size_t keep = c.size();
        if (top_k > 0 && (size_t)top_k < keep) keep = (size_t)top_k;
        std::partial_sort(c.begin(), c.begin() + keep, c.end(), [](auto& a, auto& b) { return a.first > b.first; });
        c.resize(keep);
        float mx = c[0].first, sum = 0;
        for (auto& e : c) { e.first = std::exp(e.first - mx); sum += e.first; }
        for (auto& e : c) e.first /= sum;
        if (min_p > 0) { float lim = c[0].first * min_p; size_t n = 1; while (n < c.size() && c[n].first >= lim) n++; c.resize(n); }
        if (top_p > 0 && top_p < 1) { float cum = 0; size_t n = 0; while (n < c.size()) { cum += c[n].first; n++; if (cum >= top_p) break; } c.resize(std::max<size_t>(1, n)); }
        float total = 0; for (auto& e : c) total += e.first;
        float r = std::uniform_real_distribution<float>(0.f, total)(rng), acc = 0;
        for (auto& e : c) { acc += e.first; if (r <= acc) return e.second; }
        return c.back().second;
    }

    std::string info_json() const {
        std::ostringstream o;
        o << "{\"architecture\":\"" << json_escape(arch) << "\",\"name\":\"" << json_escape(g->get_str("general.name")) << "\""
          << ",\"vocab\":" << n_vocab << ",\"embedding\":" << n_embd << ",\"layers\":" << n_layer << ",\"heads\":" << n_head
          << ",\"kvHeads\":" << n_head_kv << ",\"feedForward\":" << n_ff << ",\"headDim\":" << head_dim
          << ",\"contextTrain\":" << n_ctx_train << ",\"context\":" << n_ctx << ",\"ropeBase\":" << rope_base
          << ",\"tokenizer\":\"" << json_escape(vocab.model) << "\",\"bos\":" << vocab.bos << ",\"eos\":" << vocab.eos
          << ",\"addBos\":" << (vocab.add_bos ? "true" : "false") << ",\"threads\":" << pool->size()
          << ",\"chatTemplate\":\"" << json_escape(g->get_str("tokenizer.chat_template")) << "\""
          << ",\"weightType\":\"";
        TypeInfo ti{}; o << (type_info(layers[0].wq->type, ti) ? ti.name : "?") << "\"}";
        return o.str();
    }
};

} // namespace

extern "C" {

BCX_API void* bcx_gguf_open(const char* path, char* err, int32_t err_cap) {
    try { return new Gguf(path ? path : ""); } catch (const std::exception& e) { set_err(err, err_cap, e.what()); return nullptr; }
}
BCX_API int32_t bcx_gguf_info_json(void* g, char* out, int32_t cap) { return g ? copy_out(((Gguf*)g)->info_json(), out, cap) : 0; }
BCX_API void bcx_gguf_close(void* g) { delete (Gguf*)g; }

BCX_API int32_t bcx_gguf_quantize(const char* in_path, const char* out_path, int32_t target, int32_t threads, char* err, int32_t err_cap) {
    try {
        if (target != T_Q8_0 && target != T_Q4_0 && target != T_F16) throw std::runtime_error("target must be Q8_0 (8), Q4_0 (2) or F16 (1)");
        Gguf in(in_path); GgufWriter w;
        for (auto& k : in.keys) { auto& v = in.kv.at(k); w.add_raw(k, v.type, v.raw, v.size); }
        w.add_u32("general.file_type", target == T_Q8_0 ? 7u : target == T_Q4_0 ? 2u : 1u);
        w.add_str("general.quantized_by", "Blackchamber-X bcxcore");
        for (auto& t : in.tensors) {
            int64_t cols = t.ne[0], rows = t.elements() / cols;
            bool weight = t.ne.size() == 2 && t.name.size() > 7 && t.name.compare(t.name.size() - 7, 7, ".weight") == 0;
            bool fits = target == T_F16 || cols % 32 == 0;
            uint32_t to = (weight && fits && t.type != (uint32_t)target) ? (uint32_t)target : t.type;
            TypeInfo ti{};
            if (to == t.type || !type_info(t.type, ti)) {
                w.add_tensor(t.name, t.type, t.ne, std::vector<uint8_t>(t.data, t.data + t.nbytes)); continue;
            }
            size_t in_rb = row_bytes(t.type, cols), out_rb = row_bytes(to, cols);
            std::vector<uint8_t> bytes((size_t)rows * out_rb);
            parallel_for(rows, threads, [&](int64_t r0, int64_t r1) {
                std::vector<float> buf((size_t)cols);
                for (int64_t r = r0; r < r1; r++) { dequantize_row(t.type, t.data + r * in_rb, buf.data(), cols); quantize_row(to, buf.data(), bytes.data() + r * out_rb, cols); }
            });
            w.add_tensor(t.name, to, t.ne, std::move(bytes));
        }
        w.write(out_path, in.alignment);
        return 0;
    } catch (const std::exception& e) { set_err(err, err_cap, e.what()); return -1; }
}

BCX_API int32_t bcx_gguf_write_tiny_llama(const char* path, uint32_t seed) {
    try {
        const int dim = 64, layers = 2, heads = 4, kv = 2, ff = 128, ctx = 256;
        std::vector<std::string> toks = {"<unk>", "<s>", "</s>"}; std::vector<int32_t> types = {TT_UNKNOWN, TT_CONTROL, TT_CONTROL};
        std::vector<float> scores = {0, 0, 0};
        for (int b = 0; b < 256; b++) { char buf[8]; std::snprintf(buf, sizeof buf, "<0x%02X>", b); toks.push_back(buf); types.push_back(TT_BYTE); scores.push_back(0); }
        const std::string sp = "\xE2\x96\x81";
        std::vector<std::string> pieces = {sp};
        for (char c = 'a'; c <= 'z'; c++) { pieces.push_back(std::string(1, c)); pieces.push_back(sp + c); }
        for (const char* w : {"he", "ll", "lo", "hel", "hello", "wor", "orld", "world", "the", "and", "test"}) { pieces.push_back(w); pieces.push_back(sp + w); }
        for (auto& p : pieces) { toks.push_back(p); types.push_back(TT_NORMAL); scores.push_back((float)to_cps(p).size()); }
        toks.push_back("<|im_start|>"); types.push_back(TT_CONTROL); scores.push_back(0);
        toks.push_back("<|im_end|>"); types.push_back(TT_CONTROL); scores.push_back(0);
        int vocab = (int)toks.size();
        GgufWriter w;
        w.add_str("general.architecture", "llama"); w.add_str("general.name", "bcx-tiny-llama"); w.add_u32("general.alignment", 32);
        w.add_u32("llama.context_length", ctx); w.add_u32("llama.embedding_length", dim); w.add_u32("llama.block_count", layers);
        w.add_u32("llama.feed_forward_length", ff); w.add_u32("llama.attention.head_count", heads); w.add_u32("llama.attention.head_count_kv", kv);
        w.add_f32("llama.attention.layer_norm_rms_epsilon", 1e-5f); w.add_f32("llama.rope.freq_base", 10000.f);
        w.add_str("tokenizer.ggml.model", "llama"); w.add_str_array("tokenizer.ggml.tokens", toks);
        w.add_f32_array("tokenizer.ggml.scores", scores); w.add_i32_array("tokenizer.ggml.token_type", types);
        w.add_u32("tokenizer.ggml.bos_token_id", 1); w.add_u32("tokenizer.ggml.eos_token_id", 2); w.add_u32("tokenizer.ggml.unknown_token_id", 0);
        w.add_bool("tokenizer.ggml.add_bos_token", true);
        w.add_str("tokenizer.chat_template", "{% for m in messages %}<|im_start|>{{ m.role }}\n{{ m.content }}<|im_end|>\n{% endfor %}");
        std::mt19937 rng(seed); std::normal_distribution<float> nd(0.f, 0.08f);
        auto mat = [&](const std::string& n, int64_t cols, int64_t rows) {
            std::vector<float> v((size_t)(cols * rows)); for (auto& e : v) e = nd(rng);
            std::vector<uint8_t> b(v.size() * 4); std::memcpy(b.data(), v.data(), b.size()); w.add_tensor(n, T_F32, {cols, rows}, std::move(b));
        };
        auto ones = [&](const std::string& n, int64_t len) {
            std::vector<float> v((size_t)len, 1.f); std::vector<uint8_t> b(v.size() * 4); std::memcpy(b.data(), v.data(), b.size()); w.add_tensor(n, T_F32, {len}, std::move(b));
        };
        mat("token_embd.weight", dim, vocab);
        for (int l = 0; l < layers; l++) {
            auto p = "blk." + std::to_string(l) + ".";
            ones(p + "attn_norm.weight", dim); ones(p + "ffn_norm.weight", dim);
            mat(p + "attn_q.weight", dim, dim); mat(p + "attn_k.weight", dim, dim / heads * kv); mat(p + "attn_v.weight", dim, dim / heads * kv);
            mat(p + "attn_output.weight", dim, dim);
            mat(p + "ffn_gate.weight", dim, ff); mat(p + "ffn_up.weight", dim, ff); mat(p + "ffn_down.weight", ff, dim);
        }
        ones("output_norm.weight", dim); mat("output.weight", dim, vocab);
        w.write(path, 32);
        return 0;
    } catch (...) { return -1; }
}

BCX_API void* bcx_llm_load(const char* path, int32_t n_ctx, int32_t threads, char* err, int32_t err_cap) {
    try { auto* m = new Llm(); try { m->load(path ? path : "", n_ctx, threads); } catch (...) { delete m; throw; } return m; }
    catch (const std::exception& e) { set_err(err, err_cap, e.what()); return nullptr; }
}
BCX_API int32_t bcx_llm_info_json(void* m, char* out, int32_t cap) { return m ? copy_out(((Llm*)m)->info_json(), out, cap) : 0; }

BCX_API int32_t bcx_llm_tokenize(void* m, const char* utf8, int32_t add_bos, int32_t parse_special, int32_t* out, int32_t cap) {
    if (!m || !utf8) return 0;
    auto ids = ((Llm*)m)->vocab.encode(utf8, add_bos != 0, parse_special != 0);
    for (int32_t i = 0; i < (int32_t)ids.size() && i < cap; i++) out[i] = ids[i];
    return (int32_t)ids.size();
}
BCX_API int32_t bcx_llm_token_bytes(void* m, int32_t token, char* out, int32_t cap) { return m ? copy_out(((Llm*)m)->vocab.token_bytes(token), out, cap) : 0; }
BCX_API int32_t bcx_llm_eos(void* m) { return m ? ((Llm*)m)->vocab.eos : -1; }
BCX_API int32_t bcx_llm_is_eog(void* m, int32_t t) { return m && ((Llm*)m)->vocab.is_eog(t) ? 1 : 0; }
BCX_API int32_t bcx_llm_n_ctx(void* m) { return m ? ((Llm*)m)->n_ctx : 0; }
BCX_API int32_t bcx_llm_n_past(void* m) { return m ? (int32_t)((Llm*)m)->history.size() : 0; }

BCX_API int32_t bcx_llm_eval(void* m, const int32_t* tokens, int32_t n) {
    if (!m) return -2;
    try { for (int32_t i = 0; i < n; i++) if (((Llm*)m)->eval_one(tokens[i]) != 0) return -1; return 0; }
    catch (...) { return -2; }
}
BCX_API int32_t bcx_llm_logits(void* m, float* out, int32_t cap) {
    if (!m) return 0;
    auto& l = ((Llm*)m)->logits;
    if (out) std::memcpy(out, l.data(), sizeof(float) * std::min<size_t>(l.size(), (size_t)std::max(0, cap)));
    return (int32_t)l.size();
}
BCX_API int32_t bcx_llm_sample(void* m, float temperature, int32_t top_k, float top_p, float min_p, float repeat_penalty, int32_t repeat_last_n) {
    return m ? ((Llm*)m)->sample(temperature, top_k, top_p, min_p, repeat_penalty, repeat_last_n) : -1;
}
BCX_API void bcx_llm_seed(void* m, uint64_t seed) { if (m) ((Llm*)m)->rng.seed(seed); }
BCX_API void bcx_llm_truncate(void* m, int32_t keep) {
    if (!m) return;
    auto* l = (Llm*)m;
    if (keep < 0) keep = 0;
    if ((size_t)keep < l->history.size()) l->history.resize((size_t)keep);
}
BCX_API void bcx_llm_free(void* m) { delete (Llm*)m; }

} // extern "C"
