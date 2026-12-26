// bcxrun: tiny command-line runner for GGUF models through bcxcore (like "ollama run", one prompt).
// usage: bcxrun model.gguf "prompt" [max_tokens] [threads]
#include "../include/bcx_core.h"
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <string>
#include <vector>

int main(int argc, char** argv) {
    if (argc < 3) { std::fprintf(stderr, "usage: bcxrun model.gguf \"prompt\" [max_tokens] [threads]\n"); return 2; }
    int max_tokens = argc > 3 ? std::atoi(argv[3]) : 64, threads = argc > 4 ? std::atoi(argv[4]) : 0;
    char err[512] = {0};
    void* m = bcx_llm_load(argv[1], 2048, threads, err, sizeof err);
    if (!m) { std::fprintf(stderr, "load failed: %s\n", err); return 1; }
    int need = bcx_llm_info_json(m, nullptr, 0); std::string info(need, '\0'); bcx_llm_info_json(m, &info[0], need);
    std::string prompt;
    if (info.find("<start_of_turn>") != std::string::npos) prompt = std::string("<start_of_turn>user\n") + argv[2] + "<end_of_turn>\n<start_of_turn>model\n";
    else if (info.find("<|user|>") != std::string::npos) prompt = std::string("<|user|>\n") + argv[2] + "<|end|>\n<|assistant|>\n";
    else prompt = std::string("<|im_start|>user\n") + argv[2] + "<|im_end|>\n<|im_start|>assistant\n";
    std::vector<int32_t> ids(4096);
    int n = bcx_llm_tokenize(m, prompt.c_str(), 1, 1, ids.data(), (int)ids.size()); ids.resize(n);
    auto t0 = std::chrono::steady_clock::now();
    if (bcx_llm_eval(m, ids.data(), n) != 0) { std::fprintf(stderr, "eval failed\n"); return 1; }
    auto t1 = std::chrono::steady_clock::now(); int gen = 0;
    for (; gen < max_tokens; gen++) {
        int t = bcx_llm_sample(m, 0, 0, 1, 0, 1.1f, 64);
        if (bcx_llm_is_eog(m, t)) break;
        char buf[64]; int l = bcx_llm_token_bytes(m, t, buf, sizeof buf); std::fwrite(buf, 1, (size_t)l, stdout); std::fflush(stdout);
        if (bcx_llm_eval(m, &t, 1) != 0) break;
    }
    auto t2 = std::chrono::steady_clock::now();
    double pe = std::chrono::duration<double>(t1 - t0).count(), ge = std::chrono::duration<double>(t2 - t1).count();
    std::fprintf(stderr, "\n[prompt %d tok %.1f tok/s | gen %d tok %.1f tok/s]\n", n, n / pe, gen, gen / (ge > 0 ? ge : 1));
    bcx_llm_free(m);
    return 0;
}
