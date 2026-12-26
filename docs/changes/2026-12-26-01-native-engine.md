# 2026-12-26 · In-house C++ engine: Ollama / LM Studio features, browser agent, token saver

Branch `native-engine` · version 2.0.0

## Problem

The Studio served governed agents over Ollama, OpenAI and LM Studio style endpoints, but it could not run
downloaded models itself: `/api/ps` was always empty, there was no model library (pull, copy, delete, create,
quantize) and no chat playground. Two more requests:

- "Magnitude" features: a browser agent that runs plain-English web tests, and ways to use fewer tokens.
- Write the engine in C++ and call it from C#; make search results easier to read.

## Solution

A new C++17 library, `native/bcx_core` (bcxcore). It is in-house code with no third-party source. C# calls it
through a plain C ABI.

| Part | C++ (bcxcore) | C# (Infrastructure) |
| :--- | :--- | :--- |
| GGUF | reader (mmap), writer, 11 weight formats (F32, F16, BF16, Q4_0, Q4_1, Q5_0, Q5_1, Q8_0, Q4_K, Q5_K, Q6_K) | `LocalModelLibrary` |
| Runner | Llama / Mistral / Qwen2 / Qwen3 forward pass, GQA, RoPE (normal + NeoX), KV cache, thread pool | `LocalModelHost` |
| Tokenizer | SentencePiece (score merges + byte fallback) and byte-level BPE, special tokens | chat templates in `ChatTemplates` |
| Sampler | temperature, top-k, top-p, min-p, repeat penalty, seed | `GenerateOptions` (Ollama names) |
| Quantizer | to Q8_0, Q4_0, F16 | `/studio/local-models/{name}/quantize`, `clms gguf quantize` |
| Kernels | matmul (3 forms), softmax, RMSNorm, SiLU, GELU | `Ops.MatMul` uses them above 32k multiply-adds |
| Vectors | L2 magnitude, cosine, top-k, int8 rows | `NativeVectors`, `VectorMath.Cosine` |
| Text | BM25 with light stemming, highlighted snippets, query-aware compression with simhash de-duplication | `TokenSaver` |

Browser agent (`Browser/`): an in-house Chrome DevTools Protocol client (`CdpBrowserSession`) drives the Chrome,
Edge or Chromium that is already installed. It does not use Playwright or Selenium. `BrowserAgentService` runs
suites written as `nav:` / act / `check:` / `extract:` lines. Built-in rules handle most steps with no model
tokens. A local model is asked only when the rules cannot read a step.

```mermaid
flowchart LR
  subgraph Clients
    O[Ollama clients] --> API
    L[LM Studio / OpenAI SDKs] --> API
    W[Web console] --> API
    C[clms CLI] --> NB
  end
  API[ASP.NET Core endpoints] --> LIB[LocalModelLibrary\nAES-256-GCM blobs + HMAC manifests]
  API --> HOST[LocalModelHost\nload / keep-alive / prompt cache]
  API --> TS[TokenSaver + readable search]
  API --> BA[BrowserAgentService]
  BA --> CDP[CdpBrowserSession] --> CH[(Chrome / Edge)]
  BA -. only when rules fail .-> HOST
  HOST --> NB[BcxNative P/Invoke]
  LIB --> NB
  TS --> NB
  NB --> CPP[[bcxcore C++\nGGUF · runner · quantizer · kernels · BM25 · compressor]]
```

## Code changes

- `native/bcx_core/`: `include/bcx_core.h` (C ABI), `src/{common.hpp,gguf.*,llm.cpp,math.cpp,text.cpp}`,
  `tests/selftest.cpp` (33 checks), `tools/bcxrun.cpp`, `CMakeLists.txt`.
- `src/BlackchamberX.Infrastructure/LocalModels/`: `BcxNative.cs` (resolver + imports), `LocalModelLibrary.cs`,
  `LocalModelHost.cs` (with `ChatTemplates`), `TokenSaver.cs` (with `NativeVectors`).
- `src/BlackchamberX.Infrastructure/Browser/`: `CdpBrowserSession.cs`, `BrowserAgentService.cs`.
- `Native/Autograd.cs`: `Ops.MatMul` forward and backward on C++ kernels. `Retrieval/VectorMath.cs`: native cosine.
- `Security/IntegrityGuard.cs`: the signed manifest also covers `.so` / `.dylib`.
- `Api/Endpoints/LocalModelEndpoints.cs` (new) and `CompatEndpoints.cs`: local models in `/api/tags`, `/api/ps`,
  `/api/show`, `/api/chat`, `/api/generate`, `/v1/*`. New `/api/pull|create|copy|delete` and `/api/v0/*`.
- `wwwroot/local.js` + `app.css`: Local models, Model details, Chat playground, Browser agent and Token saver
  screens. Loaders while work runs. Warm Linen colours. Larger type above 2560 px and 5000 px.
- `Cli`: `clms gguf info|run|quantize`, `clms compress`.
- Build: the Infrastructure project runs CMake when the library is missing and copies it to the output.
  `scripts/build-native.sh|ps1`. The Dockerfile has a `native` stage that also runs the self-test. New `.dockerignore`.
- Tests: `BcxCoreTests.cs` (36 tests: bridge, kernels, token saver, search, Modelfile, templates, browser rules,
  fake and real headless browser runs, full API lifecycle). `MediaEngineTests`: the swapped-file test was
  replaced, because files are now encrypted. The new test checks that a flipped byte fails AES-GCM.

## Impact

- Measured on 2 CPU cores: SmolLM2-135M Q8_0 runs at about 18 tokens/s, and Qwen2.5-0.5B Q4_K_M at about
  4.6 tokens/s. Both answers were correct and coherent.
- Re-quantizing SmolLM2 to Q4_0 cut its size from 145 MB to 78 MB. Its output stayed coherent. On the test
  model, Q8_0 logits match F32 with cosine 0.9999.
- In the second turn of a chat, the prompt cache reuses the earlier tokens, so only the new turn is evaluated.
- The token saver test cut 1,024 tokens to 52 tokens (94.9 % less) and kept the sentence that answers the question.
- A browser test run used 0 model tokens. The "tokens saved" figure is an estimate: about 1,500 tokens per step
  for agents that read screenshots.
- Security: model files are AES-256-GCM encrypted at rest. A plain copy exists only while the model is loaded,
  in a private 0700 directory, and it is shredded on unload. Manifests carry an HMAC: if one is tampered with,
  that model is hidden.
  - Library management and the browser agent are admin-only. By default, chatting with raw models is also admin-only (`RawModelAccess`).
  - The browser agent opens only `AllowedHosts` (localhost by default) and only http(s) URLs.
  - A governed agent with the same name always wins over a raw model.
- Tests: 156 run, 156 pass. Before this change, `main` had 1 failing test.

## Pros and cons

- Pro: one process, nothing paid or restricted, no Python and no llama.cpp binary. The same encryption and audit trail as the rest of the Studio.
- Con: the runner uses the CPU only. It is fast enough for small models (under 1–3B parameters).
  - Fused K-quant dot products and batched prompt evaluation would make it faster.
  - Gemma and Phi architectures are not supported yet.
  - Templates are fixed (chatml, llama3, mistral, phi3, gemma, plain), not Jinja.
- Con: the minimal-API JSON binding needs `Content-Type: application/json`. Plain `curl -d` without the header is
  rejected, as it was before this change.
