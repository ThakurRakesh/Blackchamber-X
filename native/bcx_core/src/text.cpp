// Text search (BM25), readable snippets and the token saver (query-aware context compression).
#include "../include/bcx_core.h"
#include "common.hpp"
#include <unordered_map>
#include <unordered_set>

using namespace bcx;

namespace {

struct Tok { std::string term; size_t start, end; };

bool word_byte(unsigned char c) { return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c >= 0x80 || c == '_'; }

// Light English stemmer: enough to match "tests"/"testing"/"tested" with "test".
std::string stem(std::string w) {
    auto ends = [&](const char* s) { size_t n = std::strlen(s); return w.size() > n && w.compare(w.size() - n, n, s) == 0; };
    if (w.size() > 5 && ends("ing")) w.resize(w.size() - 3);
    else if (w.size() > 4 && ends("ies")) { w.resize(w.size() - 3); w += 'y'; }
    else if (w.size() > 4 && ends("ed")) w.resize(w.size() - 2);
    else if (w.size() > 4 && ends("es") && !ends("ses")) w.resize(w.size() - 2);
    else if (w.size() > 3 && ends("s") && !ends("ss") && !ends("us")) w.resize(w.size() - 1);
    if (w.size() > 4 && w.back() == 'e') w.pop_back(); // rotate / rotates / rotated -> rotat
    return w;
}

const std::unordered_set<std::string>& stopwords() {
    static const std::unordered_set<std::string> s = {
        "a", "an", "and", "are", "as", "at", "be", "but", "by", "for", "from", "has", "have", "how", "i", "in", "into", "is", "it",
        "its", "of", "on", "or", "that", "the", "their", "then", "there", "these", "this", "to", "was", "were", "what", "when",
        "where", "which", "who", "why", "will", "with", "you", "your", "we", "our", "can", "do", "does", "not", "no", "so", "if"};
    return s;
}

std::vector<Tok> tokenize(const std::string& text, bool drop_stop) {
    std::vector<Tok> out; size_t i = 0, n = text.size();
    while (i < n) {
        while (i < n && !word_byte((unsigned char)text[i])) i++;
        size_t s = i;
        while (i < n && word_byte((unsigned char)text[i])) i++;
        if (i > s) {
            std::string w = text.substr(s, i - s);
            for (auto& ch : w) if (ch >= 'A' && ch <= 'Z') ch = (char)(ch - 'A' + 'a');
            if (drop_stop && stopwords().count(w)) continue;
            out.push_back({stem(w), s, i});
        }
    }
    return out;
}

struct Doc { int64_t id; int len; std::unordered_map<std::string, int> tf; };

struct Bm25 {
    std::vector<Doc> docs;
    std::unordered_map<std::string, int> df;
    double total = 0;
    void add(int64_t id, const std::string& text) {
        Doc d{id, 0, {}};
        for (auto& t : tokenize(text, true)) { d.tf[t.term]++; d.len++; }
        for (auto& kv : d.tf) df[kv.first]++;
        total += d.len; docs.push_back(std::move(d));
    }
    std::vector<std::pair<float, size_t>> score(const std::string& query) const {
        std::vector<std::pair<float, size_t>> out;
        if (docs.empty()) return out;
        std::unordered_map<std::string, int> q;
        for (auto& t : tokenize(query, true)) q[t.term]++;
        if (q.empty()) for (auto& t : tokenize(query, false)) q[t.term]++;
        double avg = std::max(1.0, total / docs.size()); const double k1 = 1.2, b = 0.75; double N = (double)docs.size();
        for (size_t i = 0; i < docs.size(); i++) {
            double s = 0;
            for (auto& qt : q) {
                auto it = docs[i].tf.find(qt.first); if (it == docs[i].tf.end()) continue;
                double dfv = df.at(qt.first), idf = std::log(1.0 + (N - dfv + 0.5) / (dfv + 0.5)), tf = it->second;
                s += idf * tf * (k1 + 1) / (tf + k1 * (1 - b + b * docs[i].len / avg));
            }
            if (s > 0) out.push_back({(float)s, i});
        }
        std::sort(out.begin(), out.end(), [](auto& x, auto& y) { return x.first > y.first || (x.first == y.first && x.second < y.second); });
        return out;
    }
};

uint64_t simhash(const std::vector<Tok>& toks) {
    int v[64] = {0};
    for (auto& t : toks) {
        uint64_t h = 1469598103934665603ULL; for (unsigned char c : t.term) { h ^= c; h *= 1099511628211ULL; }
        for (int b = 0; b < 64; b++) v[b] += (h >> b) & 1 ? 1 : -1;
    }
    uint64_t r = 0; for (int b = 0; b < 64; b++) if (v[b] > 0) r |= 1ULL << b;
    return r;
}

int popcount64(uint64_t x) { int c = 0; while (x) { x &= x - 1; c++; } return c; }

int32_t estimate_tokens(const std::string& s) {
    // ~4 bytes per token for English, never fewer tokens than words.
    size_t words = 0; bool in = false;
    for (unsigned char c : s) { bool w = !std::isspace(c); if (w && !in) words++; in = w; }
    return (int32_t)std::max<size_t>(words, (s.size() + 3) / 4);
}

struct Sentence { std::string text; int para; int index_in_para; };

std::vector<Sentence> split_sentences(const std::string& ctx) {
    std::vector<Sentence> out; int para = 0, idx = 0; std::string cur;
    auto flush = [&]() {
        size_t a = cur.find_first_not_of(" \t\r\n"), b = cur.find_last_not_of(" \t\r\n");
        if (a != std::string::npos) { out.push_back({cur.substr(a, b - a + 1), para, idx++}); }
        cur.clear();
    };
    for (size_t i = 0; i < ctx.size(); i++) {
        char c = ctx[i];
        if (c == '\n') {
            flush();
            size_t j = i + 1; while (j < ctx.size() && (ctx[j] == ' ' || ctx[j] == '\t' || ctx[j] == '\r')) j++;
            if (j < ctx.size() && ctx[j] == '\n') { para++; idx = 0; }
            continue;
        }
        cur += c == '\t' ? ' ' : c;
        if ((c == '.' || c == '!' || c == '?') && (i + 1 >= ctx.size() || ctx[i + 1] == ' ' || ctx[i + 1] == '\n')) flush();
    }
    flush();
    return out;
}

} // namespace

extern "C" {

BCX_API void* bcx_bm25_create(void) { return new Bm25(); }
BCX_API void bcx_bm25_add(void* index, int64_t id, const char* utf8) { if (index && utf8) ((Bm25*)index)->add(id, utf8); }
BCX_API int32_t bcx_bm25_count(void* index) { return index ? (int32_t)((Bm25*)index)->docs.size() : 0; }
BCX_API void bcx_bm25_free(void* index) { delete (Bm25*)index; }

BCX_API int32_t bcx_bm25_search(void* index, const char* query, int32_t k, int64_t* out_ids, float* out_scores) {
    if (!index || !query || k <= 0) return 0;
    auto* b = (Bm25*)index; auto hits = b->score(query);
    int32_t n = std::min<int32_t>(k, (int32_t)hits.size());
    for (int32_t i = 0; i < n; i++) { out_ids[i] = b->docs[hits[i].second].id; out_scores[i] = hits[i].first; }
    return n;
}

BCX_API int32_t bcx_estimate_tokens(const char* utf8) { return utf8 ? estimate_tokens(utf8) : 0; }

BCX_API int32_t bcx_snippet(const char* text_c, const char* query_c, int32_t max_chars, char* out, int32_t cap) {
    std::string text = text_c ? text_c : "", query = query_c ? query_c : "";
    if (max_chars < 40) max_chars = 40;
    std::unordered_set<std::string> q; for (auto& t : tokenize(query, true)) q.insert(t.term);
    auto toks = tokenize(text, false);
    std::vector<size_t> hits; for (size_t i = 0; i < toks.size(); i++) if (q.count(toks[i].term)) hits.push_back(i);

    size_t ws = 0, we = std::min(text.size(), (size_t)max_chars);
    if (!hits.empty()) {
        // slide a window over hits; prefer most distinct terms, then most hits
        size_t best_distinct = 0, best_count = 0, best_start = toks[hits[0]].start;
        for (size_t a = 0; a < hits.size(); a++) {
            size_t start = toks[hits[a]].start; std::unordered_set<std::string> seen; size_t count = 0;
            for (size_t b = a; b < hits.size() && toks[hits[b]].end - start <= (size_t)max_chars; b++) { seen.insert(toks[hits[b]].term); count++; }
            if (seen.size() > best_distinct || (seen.size() == best_distinct && count > best_count)) { best_distinct = seen.size(); best_count = count; best_start = start; }
        }
        // back up a little for context, preferring a sentence start
        size_t back = std::min<size_t>(best_start, (size_t)max_chars / 4);
        ws = best_start - back;
        for (size_t i = best_start; i > ws; i--) if (text[i - 1] == '.' || text[i - 1] == '\n') { ws = i; break; }
        while (ws < text.size() && (unsigned char)text[ws] == ' ') ws++;
        we = std::min(text.size(), ws + (size_t)max_chars);
    }
    // snap to whole words and whole UTF-8 sequences
    while (ws > 0 && ws < text.size() && word_byte((unsigned char)text[ws]) && word_byte((unsigned char)text[ws - 1])) ws--;
    if (we < text.size()) { size_t w = we; while (w > ws && word_byte((unsigned char)text[w]) && word_byte((unsigned char)text[w - 1])) w--; if (w > ws) we = w; }
    while (we < text.size() && ((unsigned char)text[we] & 0xC0) == 0x80) we++;

    std::string o;
    if (ws > 0) o += "\xE2\x80\xA6 ";
    size_t pos = ws;
    for (size_t hi : hits) {
        auto& t = toks[hi]; if (t.start < ws || t.end > we) continue;
        for (; pos < t.start; pos++) o += text[pos] == '\n' ? ' ' : text[pos];
        o += '\x02'; o.append(text, t.start, t.end - t.start); o += '\x03'; pos = t.end;
    }
    for (; pos < we; pos++) o += text[pos] == '\n' ? ' ' : text[pos];
    while (!o.empty() && o.back() == ' ') o.pop_back();
    if (we < text.size()) o += " \xE2\x80\xA6";
    return copy_out(o, out, cap);
}

BCX_API int32_t bcx_compress(const char* query_c, const char* context_c, int32_t budget_tokens, char* out, int32_t cap) {
    std::string query = query_c ? query_c : "", ctx = context_c ? context_c : "";
    if (budget_tokens <= 0) budget_tokens = 256;
    if (estimate_tokens(ctx) <= budget_tokens) {
        // already fits: just normalise whitespace
        std::string o; bool sp = false;
        for (char c : ctx) { bool w = c == ' ' || c == '\t' || c == '\r'; if (w) { if (!sp) o += ' '; sp = true; } else { o += c; sp = false; } }
        return copy_out(o, out, cap);
    }
    auto sents = split_sentences(ctx);
    Bm25 idx; for (size_t i = 0; i < sents.size(); i++) idx.add((int64_t)i, sents[i].text);

    std::string q = query;
    if (tokenize(q, true).empty()) {
        // summary mode: use the most frequent content words as the query
        std::unordered_map<std::string, int> freq; for (auto& t : tokenize(ctx, true)) freq[t.term]++;
        std::vector<std::pair<int, std::string>> v; for (auto& kv : freq) v.push_back({kv.second, kv.first});
        std::sort(v.begin(), v.end(), [](auto& a, auto& b) { return a.first > b.first || (a.first == b.first && a.second < b.second); });
        q.clear(); for (size_t i = 0; i < v.size() && i < 12; i++) q += v[i].second + " ";
    }
    std::vector<float> score(sents.size(), 0.f);
    for (auto& h : idx.score(q)) score[h.second] = h.first;
    float top = 0; for (float s : score) top = std::max(top, s);
    for (size_t i = 0; i < sents.size(); i++) {
        float s = top > 0 ? score[i] / top : 0.f;
        if (sents[i].index_in_para == 0) s += 0.12f;  // topic sentences carry context
        if (i == 0) s += 0.05f;
        int t = estimate_tokens(sents[i].text); if (t > 80) s *= 0.85f;  // long sentences cost more
        score[i] = s;
    }
    std::vector<size_t> order(sents.size()); for (size_t i = 0; i < order.size(); i++) order[i] = i;
    std::stable_sort(order.begin(), order.end(), [&](size_t a, size_t b) { return score[a] > score[b]; });

    std::vector<bool> keep(sents.size(), false); std::vector<uint64_t> hashes; int used = 0;
    for (size_t i : order) {
        int t = estimate_tokens(sents[i].text) + 1;
        if (used + t > budget_tokens) continue;
        uint64_t h = simhash(tokenize(sents[i].text, true));
        bool dup = false; for (auto o : hashes) if (popcount64(o ^ h) <= 3) { dup = true; break; }
        if (dup) continue;
        keep[i] = true; hashes.push_back(h); used += t;
    }
    std::string o; int last_para = -1; size_t last_i = (size_t)-1;
    for (size_t i = 0; i < sents.size(); i++) {
        if (!keep[i]) continue;
        if (!o.empty()) o += sents[i].para != last_para ? "\n" : (last_i + 1 == i ? " " : " \xE2\x80\xA6 ");
        o += sents[i].text; last_para = sents[i].para; last_i = i;
    }
    if (o.empty() && !sents.empty()) { // budget smaller than any sentence: hard cut the best one
        std::string s = sents[order[0]].text; size_t lim = (size_t)budget_tokens * 4;
        if (s.size() > lim) { s.resize(lim); while (!s.empty() && ((unsigned char)s.back() & 0xC0) == 0x80) s.pop_back(); if (!s.empty() && (unsigned char)s.back() >= 0xC0) s.pop_back(); s += "\xE2\x80\xA6"; }
        o = s;
    }
    return copy_out(o, out, cap);
}

} // extern "C"
