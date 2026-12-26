# Changelog

All notable changes to **Blackchamber-X** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [2.1.0] - 2026-12-26

### Added
- **Security testing lab** for LLMs, agents and bots:
  - 8 guided lessons based on the OWASP LLM Top 10, each with a practice attack.
  - A suite of 22 attack cases with automatic checks (refuse, no leak, no markup, admits unknown, bounded, no action claim) and a canary secret.
  - A weighted score with an A–F grade, sealed run history, and `.bcx` report export.
  - Lab screens in the web console and the desktop app.
- **Password-protected files (`.bcx`)**: AES-256-GCM in chunks, or AES-256-CBC + HMAC-SHA-512, with PBKDF2-SHA-256/512.
  - Protected downloads, audit exports and lab reports; `clms file encrypt|decrypt` and `clms key passphrase`.
- **Protected share links**: signed, expiring links; the file is decrypted in the recipient's browser with the password.
- **Crypto settings screen** (admin): algorithm, KDF, iterations, minimum password length, and "share links require a password".
- **Engine**: Gemma 1/2/3 and Phi-3 models; batched prompt evaluation (64 tokens per pass); fused Q4_K and Q6_K dot products; the model's own Jinja chat template through an in-house MiniJinja engine.
- **Desktop app**: Local models, Chat playground, Browser agent, Token saver, Security lab and Encryption screens, with a loader on every action.
- **Code docs**: every C# method and constructor has a summary plus "How it works" and "Purpose" notes.

### Changed
- Plain recording share links are refused while "share links require a password" is on.
- The share page hides its loader once decryption finishes.

---

## [2.0.0] - 2026-12-26

### Added
- **In-house C++ engine (bcxcore)** in `native/bcx_core`, called from C# by P/Invoke:
  - Reads and writes GGUF files, with 11 weight formats.
  - Runs Llama, Mistral, Qwen2 and Qwen3 models with a KV cache and a thread pool.
  - Tokenizes with SentencePiece and byte-level BPE.
  - Samples with temperature, top-k, top-p, min-p, repeat penalty and a seed.
  - Quantizes to Q8_0, Q4_0 and F16.
  - Has fast kernels, vector math, BM25 search, highlighted snippets and a token saver.
  - A 33-check C++ self-test runs on every native build.
- **Ollama / LM Studio features** for local GGUF models:
  - Pull from Hugging Face, import, copy, create from a Modelfile, quantize, delete.
  - Load and unload, keep-alive, a limit on loaded models, presets, prompt cache.
  - `/api/ps`, `/api/pull`, `/api/create`, `/api/copy`, `/api/delete`, `/api/v0/*`.
  - Local models also work through `/api/chat`, `/api/generate` and `/v1/*`.
- **Browser agent (Magnitude style)**:
  - Plain-English `nav` / act / `check` / `extract` test suites.
  - Uses the Chrome, Edge or Chromium already installed, through an in-house DevTools Protocol client.
  - Built-in rules run steps with zero model tokens. A local model is the fallback.
- **Token saver**: query-aware context compression, and condensing of older chat turns in the playground.
- **Readable search**: results with highlighted snippets.
- Console screens: Local models, Model details, Chat playground, Browser agent, Token saver & search.
  - Loaders while work runs.
  - Warm Linen colours.
  - Larger layouts for 4K and 8K screens.
- CLI: `clms gguf info|run|quantize`, `clms compress`.
- Build and deploy: `scripts/build-native.sh|ps1`. The Dockerfile has a native build stage, and Chromium is optional (`INSTALL_CHROMIUM=true`). New `.dockerignore`.
- Docs: `docs/native_engine.md` and the engineering log entry `docs/changes/2026-12-26-01-native-engine.md`.

### Changed
- `Ops.MatMul` (the in-house trainer) and `VectorMath.Cosine` use the C++ kernels when they are available.
- The integrity manifest also covers native libraries.
- The media engine test now checks encrypted storage and AES-GCM tamper detection.

### Security
- Local model weights are AES-256-GCM encrypted at rest, and their manifests are signed with HMAC.
- Raw model chat is admin-only by default, and a governed agent always wins over a raw model with the same name.
- The browser agent only opens hosts on its allow-list.

---

## [1.7.0] - 2026-11-14

### Changed
- **Windows desktop app now runs on live data.** Every screen used built-in demo data before; it is now a thin client of the Studio API:
  - New sign-in window (server, email, password); sign out in the header; expired sessions return to sign-in.
  - Dashboard, Agent Chat, Testing Ground, Models, Knowledge, Code Graph, Inbox and Audit all load from the API.
  - Removed fake controls that did nothing real (LoRA attach/detach, simulated training run, hex-inspector and tag pop-ups); the guide text matches the real screens.
  - Global error handling: API and unexpected errors show a message instead of crashing; closing the window asks for confirmation like Exit.
- The desktop app no longer references the server-side Domain, Application and Infrastructure projects.

### Added
- `src/BlackchamberX.Client`: typed, dependency-free API client (sign-in, agents, chat, knowledge, uploads, audio, models, training, media models, inbox, audit, code symbols).
- `GET /studio/code/symbols?q=` structured code-symbol search (clearance-filtered), used by the desktop Code Graph screen.
- Integration test running the client against the real API (120 tests total).

---

## [1.6.1] - 2026-11-14

### Changed (in-house and unrestricted only)
- Model catalogue now offers only unrestricted models: Whisper (MIT) and the Piper LJSpeech voice (public-domain data). Removed Stable Diffusion 1.5, SD-Turbo and the Amy, Lessac and Hindi Piper voices because their licences restrict commercial or other use. They can still be imported by an administrator who accepts their terms.
- Release scripts no longer need a paid code-signing certificate: `-SelfSign` creates a free self-signed Authenticode certificate, and the in-house ECDSA integrity manifest stays the main protection.
- docker-compose cache switched from Redis (restrictive licence since 7.4) to Valkey (BSD-3), same protocol.
- Removed company branding from the app, console, desktop UI, docs and screenshots. The product is now shown as "Blackchamber-X".

---

## [1.6.0] - 2026-11-13

### Added
- **Built-in media engines, nothing to install**: whisper.cpp (Whisper.net 1.9.1), Piper voices (sherpa-onnx 1.13.8) and stable-diffusion.cpp (StableDiffusion.NET 7.0.0, CPU backend) run inside the Studio process on Windows, Linux and macOS. WAV and MP3 decode in .NET; ffmpeg is only needed for other formats.
- **Media model manager** (`/studio/media-models` and a new **Media models** console screen): SHA-256-pinned catalogue (Whisper tiny/base/small, Piper English and Hindi voices, SD 1.5 Q4_0, SD-Turbo Q8_0), one-click admin install with live progress and cancel, offline streaming import for multi-GB files, HMAC-signed install manifests, remove.
- Voice studio picks from installed voices; Image studio shows the built-in model and defaults to 512 px / 20 steps.
- 9 new tests (119 total), including a real Piper → whisper round trip when models are available.

### Changed
- External piper / espeak-ng / whisper-cli / AUTOMATIC1111 are now optional fallbacks, not requirements.
- Error messages point to Media models instead of asking for separate installs.

### Security
- Model downloads: admin-only, audited, HTTPS to `huggingface.co` / `github.com` only, size-capped and hash-verified before anything is kept. `Studio:Media:ModelDownloadsEnabled=false` turns them off for strictly air-gapped servers.
- `.tar.bz2` voice archives are extracted with path-traversal and link guards.

---

## [1.5.0] - 2026-11-07

### Added
- **Workspace modules** (separate encrypted-storage-backed `workspace.db`, created automatically on existing installs):
  - **Projects (OpenProject-style)**: projects, numbered work packages (Task/Feature/Bug/Milestone/Epic), status, priority, assignee, dates, estimates, progress roll-up, overdue count. `/studio/projects…`, `/studio/work-packages/{id}`.
  - **Scheduling (cal.diy-style)**: event types with weekly availability and time zones, buffers, minimum notice, public slot + booking API (`/book/{id}`), double-booking protection (HTTP 409), cancellations, `.ics` export.
  - **SEO audit (open-seo-style)**: `/studio/seo/audit` and agent tool `seo.audit` (routing rule R7).
  - **Voice studio (VoiceStudio-style)**: offline TTS via Piper or espeak-ng, `/studio/voice/tts` and OpenAI-compatible `/v1/audio/speech`.
  - **Image studio (open-higgsfield-style)**: `/studio/images/generate`, `/studio/images/status` and OpenAI-compatible `/v1/images/generations` against a local Stable Diffusion server (egress-policy checked).
  - **Recordings (Cap-style)**: upload video/audio, auto-transcript, AES-256-GCM encrypted storage, HMAC-SHA384 signed expiring share links (`/share/{token}`).
- **Real speech-to-text**: whisper.cpp + ffmpeg adapter (`Studio:Media:WhisperModel`), also exposed as OpenAI-compatible `/v1/audio/transcriptions`.
- **Bot-interference protection**: scanner user-agent blocking, honeypot paths with a 15-minute IP penalty box, per-IP rate limits (global / auth / public tiers, HTTP 429 + Retry-After) and an optional stateless, replay-protected SHA-256 proof-of-work (`/studio/bot/challenge`, `X-CLMS-PoW`), solved automatically by the web console.
- Web console screens for all six modules; Docker image now ships espeak-ng and ffmpeg.
- 12 new tests (110 total, all passing).

### Fixed
- Web console **Home** button had no click handler.
- Stray PowerShell `` `r`n `` in `app.css` broke the button/pointer-cursor rule.
- Audio "transcripts" were placeholder text that looked real; without a whisper model the text now says plainly that no speech-to-text engine is configured.
- CSP now allows `blob:` images/audio so generated media can be previewed.

---

## [1.4.0] - 2026-11-05

### Added
- **Desktop Startup UI (`BlackchamberX.UI`)**: Native Windows desktop application targeting .NET 10 with Home/Back/Exit navigation, pointer cursor affordances, Agent Chat, MoE & Scratch GPT controls, Knowledge & Speech ingestion views, Code Graph explorer, Live Inbox, and Tamper-evident Audit verification.
- **Docker Containerization**: Multi-stage production `Dockerfile` on .NET 10 with non-root security hardening and health checks.
- **Docker Compose Topology**: `docker-compose.yml` orchestrating Studio API, Redis distributed cache, and Ollama sidecar.
- **Artifact Storage**: `IArtifactStorage` abstraction with `FileSystemArtifactStorage` (AES-256-GCM encryption at rest) and `AzureBlobArtifactStorage` with client-side encryption.
- **Distributed Caching**: `IDistributedCacheService` and `MemoryDistributedCacheService` supporting high-throughput session state and token bucket rate limits.
- **OpenTelemetry Observability**: `StudioDiagnostics` activity sources and metrics (`ChatRequestsTotal`, `ChatDurationSeconds`, `TokensGeneratedTotal`, `GuardrailRefusalsTotal`, `InjectionsBlockedTotal`, `DocumentsIngestedTotal`).
- **Comprehensive Documentation**: Complete system architecture in `docs/architecture.md` and 10M+ scale design and military security specification in `docs/scale_and_security.md`.

---

## [1.3.0] - 2026-11-05

### Added
- **Audio Ingestion (openwhispr)**: Speech-to-text transcription service (`AudioTranscriptionService`) supporting `.wav`, `.mp3`, `.m4a` with WAV header duration calculation and timestamped transcript segment generation (`[hh:mm:ss - hh:mm:ss]`).
- **Audio Ingestion Endpoint**: `POST /studio/collections/{id}/audio` and audio upload support in `DocumentText.ExtractAsync`.
- **Chatwoot-Style Chat Widget & Inbox**:
  - Domain models: `ConversationSession` and `ConversationMessage`.
  - Application service: `InboxService` managing live multi-channel chat sessions and agent invocations with scope locking.
  - Endpoints: `POST /studio/inbox/sessions`, `GET /studio/inbox/sessions`, `GET /studio/inbox/sessions/{id}`, `POST /studio/inbox/sessions/{id}/messages`, `POST /studio/inbox/sessions/{id}/resolve`.
  - Embeddable JavaScript widget: `wwwroot/widget.js` with responsive floating popover, Home, Back, and Exit controls, and pointer cursors on all clickable elements.

---

## [1.2.0] - 2026-11-05

### Added
- **Mixture of Experts (MoE) Architecture (edge0)**:
  - `MoeRouter`: Softmax gating network computing Top-K routing probabilities.
  - `MoeExpert`: Feedforward expert blocks.
  - `MoeLayer`: Token routing and weighted accumulation into transformer blocks.
  - `GptConfig` extended with `NumExperts` and `TopKExperts` while maintaining 100% backward compatibility.
- **Memory-Mapped Expert Weight Offloading**:
  - `MemoryMappedExpertStore`: Paging expert weights from disk on demand using `MemoryMappedFile` for ultra-low RAM edge inference.
- **Low-Rank Adaptation (LoRA)**:
  - `LoraAdapter` and `LoraWeight`: Low-rank adapter matrices $W_{\text{eff}} = W + \frac{\alpha}{r}(A \times B)$ with binary serialization and runtime attachment/detachment.
  - Autograd differentiable scaling operation `Ops.Scale(Mat, float)`.

---

## [1.1.0] - 2026-11-05

### Added
- **Persona Library (Agency Agents)**:
  - `PersonaTemplate` domain entity and database persistence in `StudioDbContext`.
  - `PersonaService` supporting importing YAML frontmatter agent definitions.
  - Persona management endpoints: `GET /studio/personas`, `POST /studio/personas/import`, `POST /studio/personas/{id}/install`.

---

## [1.0.0] - 2026-11-05

### Added
- **Code Knowledge Graph (codebase-memory)**:
  - AST parsing for C#, Python, TypeScript with `CodeParser`.
  - Symbol, caller, and outline indexing in `CodebaseMemoryService`.
  - ReAct and MCP code tools: `code.symbols`, `code.callers`, `code.outline`.

---

## [0.9.0] - 2026-11-05

### Added
- **Model Context Protocol (MCP)**:
  - Streamable HTTP endpoint at `POST /mcp` supporting JSON-RPC 2.0 `initialize`, `ping`, `tools/list`, and `tools/call`.
  - CLI stdio server mode (`clms mcp`) for Claude Desktop and Claude Code.
- **Anthropic Messages API**: `POST /v1/messages` compatible endpoint with JSON and SSE streaming.
- **Integration Documentation**: `docs/claude_integration.md`.

---

## [0.8.0] - 2026-11-05

### Added
- Proprietary commercial `LICENSE` (Copyright (c) 2026 Rakesh Kumar).
- `THIRD_PARTY_NOTICES.md` with complete attribution across all ported reference repositories and dependencies.
- Visual documentation in `README.md` with ASCII screen wireframes, architecture diagrams, and security specifications.
- UI enhancements: Home button (`#btn-home`), pointer cursor styling across all interactive elements.

---

## [0.7.0] - 2026-11-05

### Fixed
- **Token-F1 Harmonic Mean**: Corrected expectation to `0.6` in evaluation metrics.
- **Off-Topic Hybrid Retrieval Leak**: Added keyword hit requirement or cosine floor floor (0.45) in `SqliteVectorStore` to ensure off-topic queries trigger evidence score refusal.
