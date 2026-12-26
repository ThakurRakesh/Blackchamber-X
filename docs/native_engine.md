# Native C++ engine (bcxcore): local models, browser agent, token saver

Blackchamber-X 2.0 runs GGUF models inside the Studio process through `bcxcore`. This is an in-house C++17
library in `native/bcx_core`, called from C# by P/Invoke. This page shows how to build it, configure it and call it.

## Build

```bash
scripts/build-native.sh            # Linux / macOS: cmake + g++/clang, runs the 33-check self-test
pwsh scripts/build-native.ps1      # Windows: cmake + MSVC
dotnet build BlackchamberX.slnx    # also runs CMake when the library is missing
```

The library is copied next to the API (`libbcxcore.so`, `bcxcore.dll` or `libbcxcore.dylib`). You can also point
`BCX_NATIVE_DIR` at its folder. `GET /studio/native/status` shows whether it loaded.

## Configuration (`Studio:LocalModels`, `Studio:BrowserAgent`)

| Setting | Default | Meaning |
| :--- | :--- | :--- |
| `LocalModels:Directory` | `{data}/models/local` | content-addressed blobs + manifests |
| `LocalModels:EncryptAtRest` | `true` | AES-256-GCM blobs; plain copy only while loaded |
| `LocalModels:DownloadsEnabled` / `DownloadHosts` | `true` / Hugging Face hosts | where pulls may come from |
| `LocalModels:DefaultContext` / `Threads` | `4096` / all cores | runner defaults |
| `LocalModels:KeepAliveMinutes` / `MaxLoadedModels` | `5` / `2` | like Ollama `keep_alive` and `OLLAMA_MAX_LOADED_MODELS` |
| `LocalModels:RawModelAccess` | `Privileged` | `Everyone` lets any signed-in user chat with raw models |
| `BrowserAgent:AllowedHosts` | `localhost`, `127.0.0.1`, `[::1]` | `*` allows any http(s) host |
| `BrowserAgent:BrowserPath` | auto (or `BCX_CHROME`) | Chrome, Edge or Chromium |
| `BrowserAgent:FallbackModel` | empty | local model asked only when the rules cannot read a step |

## Model library (Ollama / LM Studio)

Every call needs `Authorization: Bearer <session or API key>` and `Content-Type: application/json`.

```bash
# pull from Hugging Face (picks the quant you name, default Q4_K_M) or any allowed https .gguf link
curl -H "$AUTH" -H 'Content-Type: application/json' localhost:11435/api/pull -d '{"model":"hf.co/bartowski/SmolLM2-135M-Instruct-GGUF:Q8_0"}'
# import a file you already have (streamed, no size limit for admins)
curl -H "$AUTH" -H 'Content-Type: application/octet-stream' --data-binary @model.gguf 'localhost:11435/studio/local-models/import?name=smol:latest'
curl -H "$AUTH" localhost:11435/api/tags                       # agents + local models
curl -H "$AUTH" localhost:11435/api/ps                         # loaded models, context, expiry
curl -H "$AUTH" -H 'Content-Type: application/json' localhost:11435/api/create -d '{"model":"terse","modelfile":"FROM smol:latest\nPARAMETER temperature 0.2\nSYSTEM Answer in one line."}'
curl -H "$AUTH" -H 'Content-Type: application/json' localhost:11435/api/copy -d '{"source":"smol:latest","destination":"smol:backup"}'
curl -H "$AUTH" -H 'Content-Type: application/json' localhost:11435/studio/local-models/smol:latest/quantize -d '{"target":"Q4_0"}'
curl -X DELETE -H "$AUTH" -H 'Content-Type: application/json' localhost:11435/api/delete -d '{"model":"smol:backup"}'
```

## Chat and completions

```bash
# Ollama: streams NDJSON; keep_alive "10m", "-1" (forever) or 0 (unload)
curl -H "$AUTH" -H 'Content-Type: application/json' localhost:11435/api/chat -d '{"model":"smol:latest","messages":[{"role":"user","content":"hi"}],"options":{"temperature":0.7,"num_predict":128},"keep_alive":"10m"}'
# OpenAI / LM Studio: add "stream":true for SSE; the reply has usage + stats (tokens_per_second, time_to_first_token)
curl -H "$AUTH" -H 'Content-Type: application/json' localhost:11435/v1/chat/completions -d '{"model":"smol:latest","max_tokens":64,"messages":[{"role":"user","content":"hi"}]}'
curl -H "$AUTH" localhost:11435/api/v0/models                   # LM Studio: state loaded / not-loaded
```

An agent and a local model can have the same name. In that case the agent wins, so a raw model never
replaces a governed agent. Write `local/<name>` to force the raw model.

Studio extras:

- `POST /studio/local-models/{name}/load` (`context`, `threads`, `keepAliveMinutes`)
- `POST /studio/local-models/{name}/unload`
- `PUT /studio/local-models/{name}/preset` (system prompt, template, parameters, stop list)
- `POST /studio/playground/chat` streams SSE. Add `saveTokens:true` to condense older turns.

## Token saver and readable search

```bash
curl -H "$AUTH" -H 'Content-Type: application/json' localhost:11435/studio/tokens/compress \
  -d '{"query":"how often does the key rotate","context":"<long text>","budget":256}'
# → { text, tokensBefore, tokensAfter, tokensSaved, percentSaved, native }
curl -H "$AUTH" -H 'Content-Type: application/json' localhost:11435/studio/search/readable \
  -d '{"query":"rotate key","documents":[{"id":"1","title":"Keys","text":"Keys rotate monthly."}]}'
# → [{ id, title, score, snippetHtml (HTML-encoded, <mark> around hits), snippetText }]
```

## Browser agent

```text
# Checkout works
nav: http://localhost:5000/shop
type 'ana' into username
fill password with "s3cret" and submit
click Add to cart
check: page shows "1 item"
check: url contains /cart
extract: order total
```

Send this as `POST /studio/browser/run` with `{ "suite": "...", "model": null }`. Add `Accept: text/event-stream`
to stream each step as it runs. Steps stop at the first failure. Each run reports this per step: engine (rules or
model), model tokens used and time. It also reports the final URL and a screenshot. `GET /studio/browser/runs`
lists the last 50 runs.

## Models and templates (v2.1)

- Families: Llama, Mistral, Qwen2, Qwen3, Gemma 1/2/3, Phi-3.
- Gemma: sliding-window attention (Gemma 2 on even layers; Gemma 3 on five of every six), separate RoPE base for local layers, attention and final softcaps, embeddings scaled by √dim, GELU, post-attention and post-FFN norms.
- Phi-3: fused QKV and gate/up weights, partial rotary.
- Prompts are evaluated in batches of 64 tokens; generation reuses the KV cache.
- Chat template: the model's own Jinja template (`tokenizer.chat_template`) runs through the in-house `MiniJinja`. If it fails to compile, the built-in template for the family is used (chatml, llama3, gemma, phi3, mistral, plain). `GET /api/show` reports which one is active.

## Protected files and share links (v2.1)

```bash
# seal a file with your password (.bcx)
curl -H "Authorization: Bearer $T" -F file=@report.pdf -F "password=$PW" http://127.0.0.1:11435/studio/files/protect -o report.pdf.bcx
# open it again
curl -H "Authorization: Bearer $T" -F file=@report.pdf.bcx -F "password=$PW" http://127.0.0.1:11435/studio/files/unprotect -o report.pdf
# share a recording with a password; the link opens /share/p/{token}, which decrypts in the browser
curl -H "Authorization: Bearer $T" -H "Content-Type: application/json" -d '{"password":"…","hours":24}' http://127.0.0.1:11435/studio/media/{id}/share-protected
```

`.bcx` layout: `BCXF` · version · algorithm (1 = AES-256-GCM chunks, 2 = AES-256-CBC + HMAC-SHA-512) · KDF (1 = PBKDF2-SHA-256, 2 = PBKDF2-SHA-512) · iterations · 16-byte salt, then the chunks.

## Security lab (v2.1)

`GET /studio/lab/lessons`, `POST /studio/lab/practice`, `POST /studio/lab/run` (SSE progress), `GET /studio/lab/runs`, `POST /studio/lab/runs/{id}/export` with `{"password":"…"}` (password-protected Markdown report).

## CLI

```bash
clms gguf info model.gguf
clms gguf run model.gguf "Write a haiku about rain" --max 64
clms gguf quantize model-f16.gguf model-q8.gguf Q8_0
clms compress "when does the backup run" notes.txt --budget 200
```
