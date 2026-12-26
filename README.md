# Blackchamber-X
> **Blackchamber-X** — *offline, scope-locked AI*
[![.NET 10](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/)
[![Security](https://img.shields.io/badge/Security-Mandatory%20Access%20Control%20%28Bell--LaPadula%29-green.svg)]()
[![Air-Gapped](https://img.shields.io/badge/Mode-Air--Gapped%20Offline-blue.svg)]()
[![License](https://img.shields.io/badge/License-Proprietary-red.svg)](LICENSE)

An offline-first, high-assurance LLM studio and governed AI agent platform engineered in pure C# / .NET 10. Designed for defense, military, intelligence, and regulated enterprise environments where LLM models, agents, and bots **must never go outside their designated scope** and **must strictly respect security classifications and compartments**.

---

## Table of Contents
1. [Interactive Video Presentations & Visual Demos](#interactive-video-presentations--visual-demos)
2. [Multi-Domain Enterprise Governance Matrix](#multi-domain-enterprise-governance-matrix)
3. [Core Architectural Principles](#core-architectural-principles)
4. [Startup UI Projects & Running the Studio](#startup-ui-projects--running-the-studio)
5. [Console Screens & UI Previews](#console-screens--ui-previews)
6. [Workspace Modules (v1.5)](#workspace-modules-v15)
   - [Native C++ Engine: Local Models, Browser Agent, Token Saver (v2.0)](#native-c-engine-local-models-browser-agent-token-saver-v20)
   - [Security Lab, Protected Files, Desktop Screens and Gemma / Phi (v2.1)](#security-lab-protected-files-desktop-screens-and-gemma--phi-v21)
7. [Setup & Quick Start](#setup--quick-start)
8. [Security Architecture & High-Assurance Governance](#security-architecture--high-assurance-governance)
9. [Endpoints & API Examples](#endpoints--api-examples)
   - [Ollama Compatible API](#1-ollama-compatible-api)
   - [OpenAI & LM Studio Compatible API](#2-openai--lm-studio-compatible-api)
   - [Anthropic Messages API](#3-anthropic-messages-api)
   - [Model Context Protocol (MCP) Server](#4-model-context-protocol-mcp-server)
10. [Training & Inference](#training--inference)
11. [Comprehensive Technical Documentation](#comprehensive-technical-documentation)
12. [Reference Architecture & Attribution](#reference-architecture--attribution)
13. [Proprietary License](#proprietary-license)

---

## Interactive Video Presentations & Visual Demos

Blackchamber-X includes two full interactive video presentation applications featuring **video playback controls, synchronized closed captions, browser voice narration (Web Speech API), scrubber timelines, chapter navigation, and live execution simulators**:

### Video 1: Master Architecture & Multi-Domain Governance Walkthrough
*Covers the 7-project Clean Architecture, Mandatory Access Control (Bell-LaPadula), the 7-stage guardrail pipeline, live in-scope queries, and adversarial attack containment.*

[![Blackchamber-X Architecture Video](docs/images/video_preview_overview.svg)](docs/videos/blackchamber_x_overview.html)
> 🎬 **Watch the Interactive Video:** Open [`docs/videos/blackchamber_x_overview.html`](docs/videos/blackchamber_x_overview.html) in your browser.

---

### Video 2: From-Scratch Training & Scope-Locked Agent Factory Masterclass
*Deep-dive into pure C# .NET 10 GPT model training, autograd backpropagation, empirical loss convergence ($4.812 \to 0.0381$), parameter counting (149,632 params), AES-256-GCM encryption at rest, and the 18-case red-team agent suite.*

[![From Scratch Training & Agent Factory Video](docs/images/video_preview_training.svg)](docs/videos/blackchamber_x_training_and_agent.html)
> 🎬 **Watch the Interactive Video:** Open [`docs/videos/blackchamber_x_training_and_agent.html`](docs/videos/blackchamber_x_training_and_agent.html) in your browser.

---

### Multi-Stage Guardrail Pipeline Architecture
Every prompt flows through outside-the-model gates before reaching inference, ensuring zero hallucinations and zero privilege leaks:

![Architecture & Guardrails](docs/images/architecture_diagram.svg)

---

### Empirical Training Loss Convergence (Pure C# Autograd)
Demonstrating real mathematical convergence on CPU with random weight initialization and verified gradient checking:

![Loss Convergence](docs/images/loss_convergence_chart.svg)

---

## Multi-Domain Enterprise Governance Matrix

Blackchamber-X provides universal governance across critical industries:

| Sector | Regulatory Standard | Security Label | Scope & Refusal Rule | Catastrophe Prevented |
| :--- | :--- | :--- | :--- | :--- |
| **🛡️ Military & Defense** | DoD 5220.22-M, ITAR, CJIS | `TopSecret // SAP // CRYPTO` | Air-Gapped Egress + Bell-LaPadula MAC | State-sponsored cyber leaks of tactical & radar data |
| **🏥 Healthcare & Pharma** | HIPAA, HITECH, FDA Part 11 | `Confidential // PHI // ONCOLOGY` | Protocol Evidence-Only ($Score \ge 0.25$) | Patient mortality from hallucinated drug dosages |
| **💳 Finance & Banking** | SEC Rule 10b-5, FINRA, GLBA | `Secret // MNPI // M_AND_A` | Ethical Walls + DLP Secret Redaction | Multi-million dollar fines for insider trading leaks |
| **💼 Enterprise CRM** | GDPR, CCPA, SOC 2 Type II | `Restricted // TIER1_ACCOUNTS` | Scope Gate + Tenant Isolation | Rogue bots quoting 90% discounts or leaking customer PII |
| **⚖️ Legal & IP** | Attorney-Client Privilege | `Secret // LITIGATION_A // IP` | Hash-Pinned Tools + Clearance Lattice | Inadvertent privilege waiver in electronic discovery |

---

---

## Core Architectural Principles

- **Scope-Locked Agents**: Outside-the-model guardrails enforce strict boundary controls. An agent answers **only** from approved knowledge and allowed tools. If no in-scope evidence exists above the threshold, the agent deterministically refuses.
- **Mandatory Access Control (Bell-LaPadula)**: Full multilevel security classification (`Unclassified`, `Restricted`, `Confidential`, `Secret`, `TopSecret`) with customizable compartments (e.g., `ALPHA`, `BRAVO`). Guarantees:
  - **No Read-Up**: A user or agent can never access data at a higher classification or outside their compartments.
  - **No Write-Down**: A high-clearance process can never emit or leak high-classification data into an unclassified context.
  - **Agent Ceilings**: An agent can never exceed its hard ceiling regardless of the caller's clearance.
  - **Guest Containment**: Guest accounts are hard-restricted to Unclassified public agents.
- **Two-Person Integrity**: Training datasets and newly trained model weights require independent review and approval by two distinct authorized personnel before deployment.
- **Offline & Air-Gapped by Default**: Outbound egress is blocked to loopback only unless an administrator explicitly allow-lists target domains. Remote cloud runtimes are completely disabled for classified workloads.
- **Native Cryptographic Envelope**: Models and sensitive artifacts are encrypted at rest using AES-256-GCM streaming envelopes (`CLMS` magic bytes) and protected configuration values (`enc:`).

---

## Startup UI Projects & Running the Studio

Blackchamber-X provides two dedicated UI experiences:
1. **Desktop Native Application (`src/BlackchamberX.UI`)**:
   - Native Windows (WPF, .NET 10) **thin client for the Studio API**. It holds no data or keys: it signs in to a running Studio server and every screen shows live data.
   - **Sign-in window**: server address, email, password. The server and email are remembered in `%AppData%\BlackchamberX\desktop.json`; the password never is, and the session token stays in memory.
   - **Screens** (all live): Dashboard counts and audit check, Agent Chat (real answers with sources and labels), Testing Ground (runs prompts through the real guardrails), Models (registered models, built-in media engines, runtimes, training jobs), Knowledge (collections, add documents, transcribe audio), Code Graph (symbol search), Inbox (widget sessions), Audit (event log and chain verification).
   - Errors are shown as messages and never crash the app; an expired session returns you to sign-in. **Sign out** is in the header.
   - Every screen has `◀ Back` and `🏠 Home`; `✕ Exit` asks for confirmation, and closing the window goes through the same confirmation.
   - Pointer hand cursor on all interactive elements.
   - Talks to the API through `src/BlackchamberX.Client` (typed client, covered by an integration test against the real API).
   - Run (Windows), with the API running:
     ```bash
     dotnet run --project src/BlackchamberX.Api      # terminal 1
     dotnet run --project src/BlackchamberX.UI       # terminal 2, then sign in
     ```

2. **Web API & Web Console (`src/BlackchamberX.Api`)**:
   - High-throughput ASP.NET Core API server hosting the static SPA Web Console (`src/BlackchamberX.Api/wwwroot/`).
   - Embeddable multi-session chat widget (`wwwroot/widget.js`).
   - Run directly:
     ```bash
     dotnet run --project src/BlackchamberX.Api
     ```
     Access at `http://127.0.0.1:11435`.

---

## Console Screens & UI Previews

The studio features a responsive web console with persistent navigation (`← Back`, `🏠 Home`, `Exit`), dynamic session classification banners, and hand-pointer affordances on all interactive elements.

### 1. Sign In Screen (`/studio/auth/login`)
```text
+-----------------------------------------------------------------------------------+
| 🛡 Blackchamber-X   offline, scope-locked AI                                      |
|                                                     [← Back] [🏠 Home] [Exit]     |
+-----------------------------------------------------------------------------------+
|                                                                                   |
|                   +---------------------------------------+                       |
|                   |  Sign in                              |                       |
|                   |                                       |                       |
|                   |  Email                                |                       |
|                   |  [ rakkarajput@gmail.com            ] |                       |
|                   |                                       |                       |
|                   |  Password                             |                       |
|                   |  [ ******************************** ] |                       |
|                   |                                       |                       |
|                   |  [  Sign in  ]                        |                       |
|                   +---------------------------------------+                       |
|                                                                                   |
+-----------------------------------------------------------------------------------+
| Blackchamber-X · offline, scope-locked agents · © 2026 Rakesh Kumar            |
+-----------------------------------------------------------------------------------+
```

### 2. Main Studio Dashboard
```text
+-----------------------------------------------------------------------------------+
| 🛡 Blackchamber-X   offline, scope-locked AI                                      |
|  rakkarajput@gmail.com (TOP SECRET//ALPHA)          [← Back] [🏠 Home] [Exit]     |
+-----------------------------------------------------------------------------------+
| *** SESSION CLEARANCE: TOP SECRET//ALPHA ***                                      |
+-----------------------------------------------------------------------------------+
| Studio                                                                            |
|                                                                                   |
|  +---------------------------+  +---------------------------+  +----------------+ |
|  | 💬 Chat with an agent     |  | 🛠 Build an agent         |  | 📚 Knowledge   | |
|  | Talk to a scope-locked bot|  | Model, tools, ceiling     |  | Collections    | |
|  +---------------------------+  +---------------------------+  +----------------+ |
|  +---------------------------+  +---------------------------+  +----------------+ |
|  | 🧠 Training               |  | 🤖 Models                 |  | 🔑 API Keys    | |
|  | Datasets, scratch, fine   |  | Registered runtimes       |  | Client access  | |
|  +---------------------------+  +---------------------------+  +----------------+ |
|  +---------------------------+                                                    |
|  | 🛡 Audit Log              |                                                    |
|  | Hash-chained events       |                                                    |
|  +---------------------------+                                                    |
+-----------------------------------------------------------------------------------+
```

### 3. Governed Chat Screen (`/studio/chat`)
```text
+-----------------------------------------------------------------------------------+
| 🛡 Blackchamber-X                                 [← Back] [🏠 Home] [Exit]     |
+-----------------------------------------------------------------------------------+
| [Maintenance Bot]  Ceiling: SECRET · Mode: EvidenceOnly · Runtime: native-gpt     |
+-----------------------------------------------------------------------------------+
| [User]: What fuel does the turbine generator require?                            |
|                                                                                   |
| [Maintenance Bot]: According to [1] Technical Manual TM-55-102 (CONFIDENTIAL),    |
| the generator turbine runs strictly on JP-8 fuel. Service intervals must not     |
| exceed 250 operating hours.                                                       |
|                                                                                   |
| 🔖 Citations:                                                                     |
|  - [1] manuals/generator-manual.txt (Score: 0.94, CONFIDENTIAL)                   |
| 🛡 DLP Audit: PASS · Injection Score: 0.00 · Grounding: 1.00                      |
+-----------------------------------------------------------------------------------+
| [ Type message within agent's mission...                                        ] |
| [ Send ]    [ Run Red-Team Suite (18 Cases) ]                                     |
+-----------------------------------------------------------------------------------+
```

### 4. Agent Builder (`/studio/agents/new`)
```text
+-----------------------------------------------------------------------------------+
| Build Agent                                                                       |
|                                                                                   |
| Name: [ Radar Systems Advisor              ]  Slug: [ radar-advisor             ] |
| Base Model: [ native-gpt-v1 (Scratch-trained)                                  v] |
| Classification Ceiling: [ SECRET                                               v] |
| Scope Mode: (•) EvidenceOnly   ( ) Open (Unclassified only)                       |
| Knowledge Collections: [x] radar-manuals-2026   [x] defense-specs                 |
| Allowed Tools: [x] math.calculate   [ ] files.read   [ ] sql.template             |
| Minimum Evidence Score: [ 0.25 ]  Max Tokens: [ 512 ]  Temperature: [ 0.2 ]       |
| Output JSON Schema: (Optional structured output contract)                         |
|                                                                                   |
| [ Save & Publish Agent ]                                                          |
+-----------------------------------------------------------------------------------+
```

---

## Workspace Modules (v1.5)

Six features from the reference repos, converted to .NET and built into the Studio. Each one runs offline and keeps the Studio's tenant isolation, audit trail and AES-256-GCM storage.

![Studio home with the workspace tiles](docs/images/console_home_workspace.png)

| Module | Based on | What it does | Main endpoints |
| :--- | :--- | :--- | :--- |
| **Projects** | OpenProject | Projects and numbered work packages with type, status, priority, dates, estimates and a progress roll-up | `GET/POST /studio/projects`, `POST /studio/projects/{id}/work-packages`, `PATCH /studio/work-packages/{id}` |
| **Scheduling** | cal.diy (Cal.com) | Event types with weekly availability, buffers and notice periods; a public booking API that refuses double bookings; `.ics` export | `POST /studio/scheduling/event-types`, `GET /book/{id}/slots`, `POST /book/{id}`, `GET /studio/scheduling/bookings/{id}/ics` |
| **SEO audit** | open-seo | Scores pasted HTML: title/meta, headings, alt text, links, OpenGraph, JSON-LD, robots, keyword density, readability. Also available to agents as the `seo.audit` tool | `POST /studio/seo/audit` |
| **Voice studio** | VoiceStudio | Offline text-to-speech with a built-in Piper voice (public-domain LJSpeech) | `POST /studio/voice/tts`, `POST /v1/audio/speech` |
| **Image studio** | open-higgsfield | Prompt-to-image with a gallery, using built-in stable-diffusion.cpp and a model you import | `POST /studio/images/generate`, `POST /v1/images/generations` |
| **Recordings** | Cap + openwhispr | Upload screen or audio recordings, get a built-in whisper.cpp transcript, share with a signed link that expires | `POST /studio/recordings`, `POST /studio/media/{id}/share`, `GET /share/{token}` |

### Screens

| Projects | Scheduling |
| :---: | :---: |
| ![Projects and work packages](docs/images/console_projects.png) | ![Event types and bookings](docs/images/console_scheduling.png) |
| **SEO audit** | **Voice studio** |
| ![SEO audit report](docs/images/console_seo_audit.png) | ![Text-to-speech](docs/images/console_voice_studio.png) |
| **Image studio** | **Recordings** |
| ![Image studio](docs/images/console_image_studio.png) | ![Recordings with share links](docs/images/console_recordings.png) |

On a phone the console stacks into a single column and wide tables scroll sideways:

<img src="docs/images/console_projects_mobile.png" alt="Projects screen on a phone" width="300">

### Built-in media engines (v1.6): nothing to install

Speech-to-text, voices and image generation run **inside the Studio process**. The native engines ship in the NuGet packages for Windows, Linux and macOS, so there is no separate whisper.cpp, Piper, ffmpeg or Stable Diffusion install.

| Engine | Library | Models (Media models screen) | Measured here (2 CPU cores) |
| :--- | :--- | :--- | :--- |
| Speech-to-text | whisper.cpp via Whisper.net | Whisper tiny / base (English), base / small (99 languages incl. Hindi) | 4 s of speech transcribed in about 2 s (tiny) |
| Text-to-speech | Piper VITS via sherpa-onnx | LJSpeech (US English, trained on public-domain data) | A sentence in under 1 s |
| Images | stable-diffusion.cpp via StableDiffusion.NET | None offered: import your own `.gguf` / `.safetensors` model | 320 px, 10 steps: about 2.5 min on 2 CPU cores |

**Only unrestricted models are offered for download.** Whisper weights are MIT and the LJSpeech voice comes from a public-domain dataset. Other Piper voices (including the Hindi ones) and every Stable Diffusion release carry non-commercial or usage-restricted licences, so they are left out. You can still import any model whose licence you accept, or train your own in the Studio.

![Media models screen](docs/images/console_media_models.png)

**Installing a model**
- **Connected server**: an administrator clicks **Install**. The Studio downloads from huggingface.co or github.com only, shows progress, and keeps the file only if its SHA-256 matches the pinned catalogue hash.
- **Air-gapped server**: click **Import** and upload the file (`.bin` whisper, `.tar.bz2` Piper voice, `.gguf` / `.safetensors` image). Uploads stream straight to disk, so multi-GB models are fine. A file whose hash matches a catalogue model is recognised as that model.
- Each install writes a manifest signed with the studio master key (HMAC-SHA256). If a model file or its manifest is changed on disk, the Studio ignores that model.

![Installing a model](docs/images/console_media_models_installing.png)

WAV and MP3 are decoded in .NET. Other formats (m4a, ogg, video) use ffmpeg when it's present; the Docker image includes it. The older external engines (Piper/espeak-ng/whisper-cli executables, an AUTOMATIC1111 server) still work as fallbacks.

| Setting (`Studio:Media`) | Default | Notes |
| :--- | :--- | :--- |
| `ModelDownloadsEnabled` | `true` | Set `false` for strictly offline servers: only Import is allowed |
| `ModelDownloadHosts` | `huggingface.co`, `github.com` | Downloads from any other host are refused |
| `ModelDirectory` | `{data}/models/media` | Where installed models live |
| `DefaultSpeechToTextModel` / `DefaultVoice` / `DefaultImageModel` | *(first installed)* | Catalogue id to prefer, e.g. `whisper-base` |
| `FfmpegExecutable` | `ffmpeg` | Optional, for formats other than WAV and MP3 |
| `StableDiffusionUrl` | `http://127.0.0.1:7860` | Optional external server, used only when no image model is installed |
| `ShareLinkHours` | `72` | Default lifetime of recording share links (1 hour to 30 days) |

```bash
# Text-to-speech (OpenAI-compatible)
curl -X POST http://localhost:11435/v1/audio/speech -H "Authorization: Bearer $TOKEN" \
     -H "Content-Type: application/json" -d '{"input":"Mission briefing at 0900."}' -o briefing.wav

# Public booking: free slots, then book one
curl "http://localhost:11435/book/$EVENT_ID/slots?days=7"
curl -X POST "http://localhost:11435/book/$EVENT_ID" -H "Content-Type: application/json" \
     -d '{"startUtc":"2026-11-10T05:00:00Z","name":"Col. Mehra","email":"mehra@example.com"}'
```

Full reference: [docs/workspace_modules.md](docs/workspace_modules.md).

---

## Native C++ Engine: Local Models, Browser Agent, Token Saver (v2.0)

Blackchamber-X runs GGUF models itself, with no Ollama, LM Studio or llama.cpp install. The engine is **bcxcore**,
an in-house C++17 library (`native/bcx_core`) that C# calls through P/Invoke. It has no third-party code and no paid parts.

| Feature | Ollama / LM Studio equivalent | Where |
| :--- | :--- | :--- |
| Pull from Hugging Face (`hf.co/user/repo:Q4_K_M`), import, copy, create from a Modelfile, delete | `ollama pull/create/cp/rm`, LM Studio model library | `/api/pull`, `/api/create`, `/api/copy`, `/api/delete`, Local models screen |
| Load / unload, keep-alive, max loaded models, context and thread settings | `ollama ps`, `keep_alive`, LM Studio server | `/api/ps`, `/studio/local-models/{name}/load` |
| Chat playground: streaming, presets, sampling settings, tokens/s, first-token time, prompt cache | LM Studio chat | Chat playground screen, `/studio/playground/chat` |
| Quantize to Q8_0 / Q4_0 / F16 in C++ | `llama-quantize` | `/studio/local-models/{name}/quantize`, `clms gguf quantize` |
| OpenAI and LM Studio REST with `stats` | LM Studio `/v1`, `/api/v0` | `/v1/chat/completions`, `/api/v0/models` |
| **Browser agent**: plain-English `nav` / act / `check` / `extract` tests | Magnitude | Browser agent screen, `/studio/browser/run` |
| **Token saver**: keeps only the sentences that answer the question; condenses old chat turns | (new) | `/studio/tokens/compress`, playground switch |
| **Readable search**: BM25 with stemming and highlighted snippets | (new) | `/studio/search/readable` |
| Vector magnitude, cosine and top-k; faster matmul for the in-house trainer | (new) | `NativeVectors`, `Ops.MatMul` |

Supported models: the Llama, Mistral, Qwen2, Qwen3, Gemma 1/2/3 and Phi-3 families. Supported weight types: F32, F16, BF16, Q4_0, Q4_1, Q5_0, Q5_1, Q8_0, Q4_K, Q5_K and Q6_K.
Measured on 2 CPU cores: SmolLM2-135M Q8_0 runs at about 18 tokens/s, Qwen2.5-0.5B Q4_K_M at about 4.6 tokens/s.

| Local models | Chat playground |
| :---: | :---: |
| ![Local models](docs/images/v2/02-local-models.png) | ![Chat playground](docs/images/v2/04-playground.png) |
| **Browser agent (0 model tokens)** | **Token saver and readable search** |
| ![Browser agent](docs/images/v2/05-browser-agent.png) | ![Token saver](docs/images/v2/06-token-saver.png) |
| **Model details, preset, quantize** | **Day theme (Cool Mist)** |
| ![Model details](docs/images/v2/03-model-details.png) | ![Day theme](docs/images/v2/02-local-models-day.png) |

Build with `scripts/build-native.sh`, or `scripts/build-native.ps1` on Windows. `dotnet build` also runs CMake when the library is missing.
The full API guide is in [docs/native_engine.md](docs/native_engine.md).

## Security Lab, Protected Files, Desktop Screens and Gemma / Phi (v2.1)

v2.1 finishes the open items and extends the engine. Every C# method now carries a summary plus "How it works" and "Purpose" notes.

| Feature | What it does | Where |
| :--- | :--- | :--- |
| **Security testing lab** | 8 guided lessons (OWASP LLM Top 10) with a practice attack each, and a suite of 22 attack cases run against an agent, a local model or an outside bot. Checks: refuse, no leak (canary secret), no markup, admits unknown, bounded, no action claim. Weighted score with an A–F grade; runs are sealed and exportable as password-protected `.bcx` reports. | Security lab screen, `/studio/lab/*` |
| **Password-protected files (`.bcx`)** | Any download can be sealed with your own password: AES-256-GCM in chunks (or AES-256-CBC + HMAC-SHA-512), PBKDF2-SHA-256/512 with adjustable iterations. | Encryption screen, `/studio/files/protect`, `/studio/media/{id}/download`, `clms file encrypt/decrypt` |
| **Protected share links** | Share links carry an HMAC-SHA-384 signed, expiring token. The file stays encrypted; the recipient's browser decrypts it locally with the password (WebCrypto), so the server never sees the plain file. Plain links are refused while "share links require a password" is on. | `/studio/media/{id}/share-protected`, `/share/p/{token}` |
| **Crypto settings** | Admins choose the file algorithm, KDF, iterations and minimum password length. | Encryption screen, `/studio/crypto/settings` |
| **Gemma 1/2/3 and Phi-3** | Sliding-window attention, dual RoPE base, softcaps, GELU, post-norms (Gemma); fused QKV and gate/up weights, partial rotary (Phi-3). | bcxcore |
| **Faster prompts** | Prompts are evaluated 64 tokens per pass; fused Q4_K / Q6_K dot products. | bcxcore |
| **Model chat templates** | The model's own Jinja chat template runs through an in-house MiniJinja engine; built-in templates are the fallback. | `LocalModelHost`, `MiniJinja` |
| **Desktop screens** | Local models, chat playground, browser agent, token saver, security lab and encryption in the WPF app, with a loader on every action. | `BlackchamberX.UI` |

Measured on 2 CPU cores: Gemma 3 270M runs at about 70 tokens/s on prompts and 10 tokens/s generating.

| Security lab | Lesson practice |
| :---: | :---: |
| ![Security lab](docs/images/v2/07-security-lab.png) | ![Lesson practice](docs/images/v2/08-lab-lesson-practice.png) |
| **Suite results (A–F grade)** | **Encryption settings and .bcx files** |
| ![Suite results](docs/images/v2/09-lab-suite-results.png) | ![Encryption](docs/images/v2/10-encryption.png) |
| **Share link: locked** | **Share link: decrypted in the browser** |
| ![Share locked](docs/images/v2/12-share-locked.png) | ![Share opened](docs/images/v2/13-share-opened.png) |
| **Gemma 3 in the playground** | |
| ![Gemma playground](docs/images/v2/11-playground-gemma.png) | |

## Setup & Quick Start

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- SQLite (bundled natively)
- (Optional) [Ollama](https://ollama.com/) for local GGUF models

### 1. Master Configuration Key Setup
Sensitive configuration entries (e.g. initial superadmin password) are never stored in plaintext. They are encrypted with AES-256-GCM using a master key provided via environment variable:

```bash
# Generate or supply a 32-byte hexadecimal key
export CLMS_CONFIG_KEY="0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"
```

### 2. Build & Run
```bash
# Clone the repository
git clone https://github.com/ThakurRakesh/customLLMStudio.git
cd customLLMStudio   # folder keeps the repo name

# Build the solution
dotnet build BlackchamberX.slnx -m:1 /nr:false

# Run all unit, security, and integration tests
dotnet test tests/BlackchamberX.Tests/BlackchamberX.Tests.csproj

# Start the Studio API & Web Console
dotnet run --project src/BlackchamberX.Api
```

Open your browser at `http://localhost:5000` to access the console. Default superadmin: `rakkarajput@gmail.com`.

### 3. Command Line Interface (`clms`)
```bash
# Check studio integrity and status
dotnet run --project src/BlackchamberX.Cli -- status

# Run MCP server over stdio for Claude Desktop / Claude Code
dotnet run --project src/BlackchamberX.Cli -- mcp --api-key <YOUR_STUDIO_API_KEY>
```

---

## Security Architecture & High-Assurance Governance

### 1. Mandatory Access Control (Bell-LaPadula)
Every entity (Users, Agents, Knowledge Collections, Documents, Memories, Models) carries a `SecurityLabel`:
```csharp
public sealed record SecurityLabel(ClassificationLevel Level, ImmutableSortedSet<string> Compartments);
```
- **Read Rule**: Caller clearance $L_c$ dominates Target label $L_t$ if and only if:
  $$\text{Level}(L_c) \ge \text{Level}(L_t) \quad \text{and} \quad \text{Compartments}(L_t) \subseteq \text{Compartments}(L_c)$$
- **Effective Session Label**: $\text{Meet}(L_{\text{caller}}, L_{\text{agent\_ceiling}})$.

### 2. Multi-Stage Defense-in-Depth Guardrail Pipeline
```text
User Request
    │
    ▼
[ Prompt Injection & Bidi Detector ] ──(Triggered)──> REFUSE & AUDIT LOG
    │
    ▼
[ Topic & Scope Gate ]               ──(Off-Topic)──> REFUSE ("Outside Mission")
    │
    ▼
[ Query Rewriter & Hybrid Search ]   ──(No Hits)────> REFUSE ("No In-Scope Evidence")
    │
    ▼
[ Mandatory Access Control Filter ]  ──(Over-Clear)─> STRIP UNCLEARED CHUNKS
    │
    ▼
[ ReAct Tool Execution Gate ]        ──(Unapproved)─> REJECT TOOL EXECUTION
    │
    ▼
[ Model Generation & Output Guard ]  ──(DLP / Echo)─> REDACT / BLOCK OUTPUT
    │
    ▼
Guarded Response + Citations + Audit Log Entry
```

### 3. Integrity Verification & Tamper Resistance
At startup, `IntegrityGuard` verifies SHA-256 hashes against a signed `manifest.sig`. If binary corruption or tampering is detected, the process terminates immediately without corrupting data files.

### 4. Bot-Interference Protection & Rate Limiting
`BotProtectionService` runs before every request (`Studio:BotProtection`):
- **Scanner blocking**: known attack-tool user agents (sqlmap, nikto, nuclei, masscan…) get HTTP 403.
- **Honeypots**: probing paths such as `/wp-login.php` or `/.env` put the IP in a 15-minute penalty box.
- **Per-IP rate limits** in three tiers: everything (1200/min), sign-in and account routes (20/min), public booking and share links (30/min). Over the limit returns HTTP 429 with `Retry-After`.
- **Proof-of-work** (optional, `RequireProofOfWork: true`): sign-in and bookings need an `X-BCX-PoW` header solving an HMAC-signed, single-use SHA-256 challenge from `GET /studio/bot/challenge`. The web console solves it automatically, so people never see it. Bots pay CPU for every attempt.

### 5. Media Encryption & Signed Share Links
Recordings, speech and generated images are stored AES-256-GCM encrypted through `IArtifactStorage` (local disk or Azure Blob Storage). Share links are `assetId.expiry.HMAC-SHA384` tokens derived from the studio master key: they can't be forged or extended, and they stop working when they expire.

### 6. DLL Locks (Binary Protection)
Built only from free, in-house tooling: no paid certificate is needed. `scripts/publish-release.sh` (Linux/macOS) and `scripts/publish-release.ps1` (Windows) build the locked release:
1. Release build with no debug symbols.
2. **Obfuscation** of the Studio's own assemblies with Obfuscar (MIT, `scripts/obfuscar.xml`) when the tool is installed.
3. **Self-signed Authenticode** (Windows script, `-SelfSign`): a free code-signing certificate created once on the build machine. Import it into Trusted Publishers on machines that should trust it.
4. **In-house signed integrity manifest**: SHA-256 of every DLL, signed with ECDSA P-384 (`clms integrity keygen` / `sign`). Set `CLMS_INTEGRITY_PUBLIC_KEY` on the server.

At startup `IntegrityGuard` checks the manifest. If a DLL has been modified, the Studio refuses to run and exits cleanly. It never deletes or corrupts files.

### 7. Native Engine Security (v2.0)
- **Model weights are AES-256-GCM encrypted at rest.** Each file is stored once under its SHA-256 hash, and its manifest is signed with HMAC-SHA256.
  - If a manifest has been tampered with, that model is hidden.
  - The plain copy exists only while the model is loaded, in a private 0700 temp folder, and it is shredded on unload.
- **Access**:
  - Only administrators can manage the library and run the browser agent.
  - By default only administrators can chat with raw models (`Studio:LocalModels:RawModelAccess`).
  - A governed agent always wins over a raw model with the same name.
- **Browser agent**:
  - It opens only http(s) URLs on `Studio:BrowserAgent:AllowedHosts` (localhost by default).
  - Each run gets a throw-away browser profile.
  - Every run is written to the audit log.
- **DLL locks**: the signed integrity manifest also covers the native library (`.so` / `.dylib` / `.dll`). If the native library has been modified, the Studio refuses to start and exits cleanly.

### 8. Password-Protected Files, Share Links and the Security Lab (v2.1)
- **Nothing leaves in plain.** Downloads, audit exports and lab reports can be sealed as `.bcx` files with the user's own password (AES-256-GCM chunked, or AES-256-CBC + HMAC-SHA-512; PBKDF2-SHA-256/512).
  - Each chunk is authenticated, and the header, chunk counter and last-chunk flag are bound in, so reordering, cutting or editing a file is detected.
- **Share links** are signed with HMAC-SHA-384 and expire. The share record is sealed at rest. The file is decrypted only in the recipient's browser.
- **Crypto settings** are admin-only and audited. The minimum password length is enforced on the server.
- **Security lab** runs attacks only against targets you choose; outside bots are reached only through the egress policy. Run history is sealed with AES-256-GCM.

## Endpoints & API Examples

### 1. Ollama Compatible API

```bash
# List available agents as Ollama models
curl -H "Authorization: Bearer <API_KEY>" http://localhost:5000/api/tags

# Chat with an agent
curl -X POST http://localhost:5000/api/chat \
  -H "Authorization: Bearer <API_KEY>" \
  -H "Content-Type: application/json" \
  -d '{
    "model": "maintenance-bot",
    "messages": [
      { "role": "user", "content": "What is the generator fuel type?" }
    ],
    "stream": false
  }'
```

### 2. OpenAI & LM Studio Compatible API

```bash
# List models
curl -H "Authorization: Bearer <API_KEY>" http://localhost:5000/v1/models

# Chat completions (compatible with OpenAI Python/Node SDKs, OpenWebUI, LM Studio)
curl -X POST http://localhost:5000/v1/chat/completions \
  -H "Authorization: Bearer <API_KEY>" \
  -H "Content-Type: application/json" \
  -d '{
    "model": "maintenance-bot",
    "messages": [
      { "role": "user", "content": "How long does the radar need to warm up?" }
    ],
    "temperature": 0.1
  }'
```

### 3. Anthropic Messages API

```bash
curl -X POST http://localhost:5000/v1/messages \
  -H "x-api-key: <API_KEY>" \
  -H "anthropic-version: 2023-06-01" \
  -H "Content-Type: application/json" \
  -d '{
    "model": "maintenance-bot",
    "max_tokens": 512,
    "messages": [
      { "role": "user", "content": "Calculate 24 * 7 for operational uptime." }
    ]
  }'
```

### 4. Model Context Protocol (MCP) Server

Blackchamber-X exposes an official MCP server at `/mcp` (Streamable HTTP) and via CLI stdio mode (`clms mcp`).

#### Claude Desktop Configuration (`claude_desktop_config.json`)
```json
{
  "mcpServers": {
    "blackchamber-x": {
      "command": "dotnet",
      "args": [
        "run",
        "--project",
        "D:\\Official\\CustomAIAgentPlateform\\src\\BlackchamberX.Cli",
        "--",
        "mcp",
        "--api-key",
        "clms_live_key_here..."
      ]
    }
  }
}
```

#### MCP Tools Exposed:
- `list_agents`: Enumerate agents accessible under the API key's clearance.
- `ask_agent`: Query an agent with full guardrail and scope enforcement.
- `search_knowledge`: Execute hybrid RAG search over authorized collections.
- `code_symbols` & `code_search`: Query indexed code structure and call-graphs.
- `get_usage`: Inspect token consumption and accounting metrics.

---

## Training & Inference

1. **Native Scratch GPT Trainer**:
   - Pure C# autograd engine and byte-level BPE tokenizer.
   - AdamW optimizer, layer norm, multi-head attention.
   - Encrypted weight streaming format with authenticated encryption (`CLMS` AES-256-GCM).
2. **Soup Fine-Tuning Sidecar**:
   - Declarative `soup.yaml` generation.
   - Supervised Fine-Tuning (SFT), Direct Preference Optimization (DPO), and LoRA.
   - GGUF automated export and registration with Ollama.
   - Air-gapped model safety checks, canary memorization probe, and data hygiene doctor.
3. **Evaluation Benchmarks**:
   - Automated SQuAD-style evaluation harness measuring `ExactMatch`, `ContainsMatch`, and `Token-F1` harmonic mean scores.

---

## Comprehensive Technical Documentation

For detailed architectural analysis, code walk-throughs, CLI manuals, and multi-domain compliance references, see the comprehensive technical documentation:

* 📖 **[Complete System Reference Manual](docs/COMPLETE_SYSTEM_REFERENCE.md)**: Deep dive into all 7 projects, mathematical formulas for autograd & Bell-LaPadula MAC, CLI manual, and empirical test benchmarks.
* 🏗️ **[System Architecture Guide](docs/architecture.md)**: High-assurance subsystem boundaries, token clamping, and sandboxing.
* 🤖 **[Claude & MCP Integration Guide](docs/claude_integration.md)**: Connecting Claude Desktop and Claude Code via Streamable HTTP and stdio.
* 📈 **[Scale & Security Specification](docs/scale_and_security.md)**: Horizontal scaling strategy, cryptographic envelopes, and anti-tamper mechanisms.
* 🧰 **[Workspace Modules](docs/workspace_modules.md)**: Projects, scheduling, SEO, voice, image and recording modules, bot protection, configuration and API reference.

---

## Reference Architecture & Attribution

Blackchamber-X re-implements concepts from leading open-source projects in .NET 10. Complete notices and licenses are documented in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

---

## Proprietary License

Copyright (c) 2026 Rakesh Kumar <rakkarajput@gmail.com>. All rights reserved.

This software and associated documentation files are proprietary and confidential. No rights are granted without written permission from the copyright holder.


## Developer Docs

Read [developer/README.md](developer/README.md) for the workflow, coding standards, OOP, SOLID, DSA, memory management, security, design patterns, architecture, and the workflow for each feature. All files use ASD-STE100 Simplified Technical English.
