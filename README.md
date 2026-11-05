# Custom LLM Studio
> **🛡 ZARQEV TECHNOLOGIES** — *Intelligence Innovation Beyond Limits*

[![.NET 10](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/)
[![Security](https://img.shields.io/badge/Security-Mandatory%20Access%20Control%20%28Bell--LaPadula%29-green.svg)]()
[![Air-Gapped](https://img.shields.io/badge/Mode-Air--Gapped%20Offline-blue.svg)]()
[![License](https://img.shields.io/badge/License-Proprietary-red.svg)](LICENSE)

An offline-first, high-assurance LLM studio and governed AI agent platform engineered in pure C# / .NET 10. Designed for defense, military, intelligence, and regulated enterprise environments where LLM models, agents, and bots **must never go outside their designated scope** and **must strictly respect security classifications and compartments**.

---

## Table of Contents
1. [Core Architectural Principles](#core-architectural-principles)
2. [Console Screens & UI Previews](#console-screens--ui-previews)
3. [Setup & Quick Start](#setup--quick-start)
4. [Security Architecture & High-Assurance Governance](#security-architecture--high-assurance-governance)
5. [Endpoints & API Examples](#endpoints--api-examples)
   - [Ollama Compatible API](#1-ollama-compatible-api)
   - [OpenAI & LM Studio Compatible API](#2-openai--lm-studio-compatible-api)
   - [Anthropic Messages API](#3-anthropic-messages-api)
   - [Model Context Protocol (MCP) Server](#4-model-context-protocol-mcp-server)
6. [Training & Inference](#training--inference)
7. [Reference Architecture & Attribution](#reference-architecture--attribution)
8. [Proprietary License](#proprietary-license)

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

Custom LLM Studio provides two dedicated UI experiences:
1. **Desktop Native Application (`src/CustomLLMStudio.UI`)**:
   - Native Windows desktop application built with .NET 10.
   - Company branding: `🛡 ZARQEV TECHNOLOGIES — Intelligence Innovation Beyond Limits`.
   - Every screen has `◀ Back` and `🏠 Home` buttons, and an `✕ Exit` button with confirmation.
   - Screen navigation never auto-closes or exits accidentally.
   - Pointer hand cursor on all interactive elements.
   - Run directly:
     ```bash
     dotnet run --project src/CustomLLMStudio.UI
     ```

2. **Web API & Web Console (`src/CustomLLMStudio.Api`)**:
   - High-throughput ASP.NET Core API server hosting the static SPA Web Console (`src/CustomLLMStudio.Api/wwwroot/`).
   - Embeddable multi-session chat widget (`wwwroot/widget.js`).
   - Run directly:
     ```bash
     dotnet run --project src/CustomLLMStudio.Api
     ```
     Access at `http://127.0.0.1:11435`.

---

## Console Screens & UI Previews

The studio features a responsive web console with persistent navigation (`← Back`, `🏠 Home`, `Exit`), dynamic session classification banners, and hand-pointer affordances on all interactive elements.

### 1. Sign In Screen (`/studio/auth/login`)
```text
+-----------------------------------------------------------------------------------+
| 🛡 ZARQEV TECHNOLOGIES   Intelligence Innovation Beyond Limits                     |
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
| Custom LLM Studio · offline, scope-locked agents · © 2026 Rakesh Kumar            |
+-----------------------------------------------------------------------------------+
```

### 2. Main Studio Dashboard
```text
+-----------------------------------------------------------------------------------+
| 🛡 ZARQEV TECHNOLOGIES   Intelligence Innovation Beyond Limits                     |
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
| 🛡 ZARQEV TECHNOLOGIES                               [← Back] [🏠 Home] [Exit]     |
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
cd customLLMStudio

# Build the solution
dotnet build CustomLLMStudio.slnx -m:1 /nr:false

# Run all unit, security, and integration tests
dotnet test tests/CustomLLMStudio.Tests/CustomLLMStudio.Tests.csproj

# Start the Studio API & Web Console
dotnet run --project src/CustomLLMStudio.Api
```

Open your browser at `http://localhost:5000` to access the console. Default superadmin: `rakkarajput@gmail.com`.

### 3. Command Line Interface (`clms`)
```bash
# Check studio integrity and status
dotnet run --project src/CustomLLMStudio.Cli -- status

# Run MCP server over stdio for Claude Desktop / Claude Code
dotnet run --project src/CustomLLMStudio.Cli -- mcp --api-key <YOUR_STUDIO_API_KEY>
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

---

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

Custom LLM Studio exposes an official MCP server at `/mcp` (Streamable HTTP) and via CLI stdio mode (`clms mcp`).

#### Claude Desktop Configuration (`claude_desktop_config.json`)
```json
{
  "mcpServers": {
    "custom-llm-studio": {
      "command": "dotnet",
      "args": [
        "run",
        "--project",
        "D:\\Official\\CustomAIAgentPlateform\\src\\CustomLLMStudio.Cli",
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

## Reference Architecture & Attribution

Custom LLM Studio re-implements concepts from leading open-source projects in .NET 10. Complete notices and licenses are documented in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

---

## Proprietary License

Copyright (c) 2026 Rakesh Kumar <rakkarajput@gmail.com>. All rights reserved.

This software and associated documentation files are proprietary and confidential. No rights are granted without written permission from the copyright holder.
