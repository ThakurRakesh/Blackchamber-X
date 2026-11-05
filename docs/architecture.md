# Custom LLM Studio — System Architecture

**ZARQEV TECHNOLOGIES** — *Intelligence Innovation Beyond Limits*  
Copyright (c) 2026 Rakesh Kumar <rakkarajput@gmail.com>. All rights reserved.

---

## 1. Architectural Overview

Custom LLM Studio is an offline-first, high-assurance AI platform built on .NET 10 using Clean Architecture principles. It enables defense, intelligence, and enterprise organizations to train models from scratch, fine-tune existing models, author scope-contained AI agents, and serve them over industry-standard APIs (Ollama, OpenAI, Anthropic, and Model Context Protocol).

```mermaid
flowchart TD
    subgraph Clients["Clients & Interfaces"]
        UI["Web Console (SPA)"]
        Widget["Embeddable Chat Widget (widget.js)"]
        CLI["clms CLI (NativeAOT)"]
        Claude["Claude Desktop / Claude Code"]
        SDK["OpenAI / Ollama / Anthropic SDKs"]
    end

    subgraph API["API & Ingress Layer (ASP.NET Core Minimal APIs)"]
        Auth["Argon2id Auth & API Key Validator"]
        OllamaEP["Ollama Compat (/api/*)"]
        OpenAIEP["OpenAI Compat (/v1/*)"]
        AnthropicEP["Anthropic Messages (/v1/messages)"]
        McpEP["MCP Server (/mcp & stdio)"]
        StudioEP["Studio Admin & Inbox APIs"]
    end

    subgraph Gateway["Governed Chat Gateway & Security Pipeline"]
        RateLimiter["Token-Bucket Rate Limiter"]
        MAC["Bell-LaPadula MAC Engine (No Read-Up / No Write-Down)"]
        InjScreen["Prompt Injection Detector (Unicode/Bidi/Heuristics)"]
        TopicGate["Topic Gate & Allowed/Blocked Mission Filter"]
        Retrieval["Hybrid RRF Search (BM25 + Embeddings + MMR)"]
        EvidenceCheck["Evidence Score Floor & Refusal Gate"]
        DLP["DLP Filter & Portion Marking Engine"]
    end

    subgraph Core["Execution Runtimes & Engine"]
        NativeGPT["Pure C# Scratch GPT (Autograd + MoE + LoRA)"]
        OllamaRT["Ollama Local Model Runtime"]
        AnthropicRT["Anthropic Messages Runtime (Classified-Locked)"]
        MoeStore["Memory-Mapped Expert Store (edge0)"]
    end

    subgraph Persistence["Storage & Persistence"]
        DB[("SQLite / Relational Studio DB")]
        EncStore["AES-256-GCM Encrypted Artifact Store"]
        AuditLog["Cryptographic Hash-Chained Audit Log"]
        Cache["Distributed Cache (Memory / Redis)"]
    end

    Clients --> API
    API --> Gateway
    Gateway --> Core
    Gateway --> Persistence
    Core --> Persistence
```

---

## 2. Clean Architecture Modules

The solution is divided into modular assemblies:

1. **`CustomLLMStudio.Domain`**:
   - Fundamental domain entities: `Agent`, `AgentVersion`, `Account`, `ApiKey`, `ModelArtifact`, `ModelVersion`, `Document`, `KnowledgeChunk`, `ConversationSession`, `ConversationMessage`, `PersonaTemplate`, `TrainingJob`.
   - Security primitives: `ClassificationLevel`, `SecurityLabel` lattice, `MandatoryAccess`, `AgentScopePolicy`.
   - No external framework dependencies.

2. **`CustomLLMStudio.Application`**:
   - Core interfaces and use cases: `AgentChatService`, `PromptInjectionDetector`, `OutputGuard`, `SkillRouter`, `CodeGraph`, `EvaluationMetrics`.
   - Contract definitions: `IModelRuntime`, `IEmbeddingProvider`, `IVectorStore`, `IIngestionPipeline`, `IAuditSink`.

3. **`CustomLLMStudio.Infrastructure`**:
   - **Native Engine**: Pure C# `GptModel`, `Autograd` (reverse-mode tape), `BpeTokenizer`, `AdamW`, `MoeLayer` (Mixture-of-Experts top-K routing), `MemoryMappedExpertStore` (expert weight offloading), `LoraAdapter` (low-rank parameter adaptation).
   - **Knowledge & Code Graph**: `CodebaseMemoryService` (C#, Python, TypeScript AST parser and symbol/caller indexer), `AudioTranscriptionService` (openwhispr speech-to-text pipeline).
   - **Storage & Security**: `AesGcmStreamingCrypto`, `AesGcmSecretProtector`, `Argon2PasswordHasher`, `FileSystemArtifactStorage`, `AzureBlobArtifactStorage`.
   - **Persistence**: `StudioDbContext` (Entity Framework Core), SQLite vector and memory stores.
   - **Sidecars**: `SoupTrainer` (soup.yaml fine-tuning runner).
   - **Diagnostics**: `StudioDiagnostics` (OpenTelemetry metrics & activity tracing).

4. **`CustomLLMStudio.Api`**:
   - ASP.NET Core minimal APIs.
   - Compatibility endpoints: Ollama (`/api/chat`, `/api/generate`, `/api/tags`), OpenAI (`/v1/chat/completions`, `/v1/models`), Anthropic (`/v1/messages`), MCP (`/mcp`).
   - Management endpoints: `/studio/*` (agents, personas, collections, databases, training, audit, inbox).
   - Web Console static assets (`wwwroot/`) with Home, Back, and Exit navigation; embeddable `widget.js`.

5. **`CustomLLMStudio.Cli` (`clms`)**:
   - Command-line interface for terminal operations, administrative commands, and stdio MCP server for Claude Desktop / Claude Code.

---

## 3. High-Assurance Military Security (Bell-LaPadula MAC)

Every operation in Custom LLM Studio is governed by Mandatory Access Control:

* **Clearance Lattices**:
  $$\text{Unclassified} < \text{Restricted} < \text{Confidential} < \text{Secret} < \text{TopSecret}$$
* **Compartments**: Orthogonal security categories (e.g. `CRYPTO`, `NOFORN`, `HUMINT`, `SI`).
* **Bell-LaPadula Rules**:
  - **Simple Security (No Read-Up)**: A subject with clearance $(L_s, C_s)$ can only read objects $(L_o, C_o)$ if $L_s \ge L_o$ and $C_o \subseteq C_s$.
  - **Star-Property (No Write-Down)**: An agent or user cannot write data to a classification lower than the information processed.
  - **Guest Boundary**: Guest accounts are hard-isolated to `Unclassified` agents and material.
  - **Effective Request Label**: The meet (infimum) of caller clearance and agent ceiling:
    $$\text{Effective} = \text{CallerClearance} \wedge \text{AgentCeiling}$$

---

## 4. Outside-the-Model Guardrail Pipeline

All interactions pass through deterministic guardrails external to the model weights:

1. **Prompt Injection Detector**:
   - Scans for Unicode bidirectional override attacks, invisible zero-width characters, instruction override patterns (`ignore previous instructions`), and jailbreak signatures.
   - Quarantines suspect inputs into the audit log before runtime invocation.
2. **Topic Gate**:
   - Enforces mission containment. If an agent specifies `AllowedTopics`, incoming messages must touch an approved topic. Any `BlockedTopics` triggers immediate refusal.
3. **Evidence-Only Refusal Gate**:
   - In `EvidenceOnly` scope mode, retrieved knowledge must satisfy `MinEvidenceScore`. If no evidence clears the floor, the agent refuses to speculate.
4. **Data Loss Prevention (DLP) & Output Filtering**:
   - Scans generated tokens for regex secrets (API keys, private keys, credit cards, SSNs).
   - Strips or refuses text exceeding the request's effective classification.
   - Blocks echoing of the system prompt.
   - Computes grounding overlap metrics between generated response and evidence chunks.

---

## 5. Pure C# Scratch GPT Engine (edge0)

* **Autograd**: Complete reverse-mode automatic differentiation graph built on row-major `Mat` tensors.
* **Architecture**: Decoder-only transformer with causal multi-head self-attention, pre-LayerNorm, learned position embeddings, and BPE tokenizer.
* **Mixture-of-Experts (MoE)**:
  - Dynamic routing with `MoeRouter` and Top-K softmax gating.
  - Offloaded expert execution via `MemoryMappedExpertStore` using `MemoryMappedFile` for edge deployments with constrained resident RAM.
* **LoRA (Low-Rank Adaptation)**:
  - Parameter-efficient fine-tuning with rank $r$ adapter matrices:
    $$W_{\text{eff}} = W + \frac{\alpha}{r} (A \times B)$$
  - Dynamic attachment and detachment of `.lora` binary adapters during inference.

---

## 6. Integrations & Compatibility

* **Model Context Protocol (MCP)**:
  - Streamable HTTP endpoint at `/mcp` and CLI stdio mode (`clms mcp`).
  - Tools exposed: `list_agents`, `ask_agent`, `search_knowledge`, `code_search`, `code_symbols`, `get_usage`.
* **Code Knowledge Graph (codebase-memory)**:
  - Ingests source trees across C#, Python, TypeScript.
  - Extracts classes, methods, interfaces, functions, and cross-file references.
* **Persona Library (Agency Agents)**:
  - Imports YAML frontmatter agent definitions directly into scope-contained personas.
* **Speech-to-Text Ingestion (openwhispr)**:
  - Ingests audio files (`.wav`, `.mp3`, `.m4a`) into timestamped knowledge chunks.
* **Embeddable Chat Widget & Inbox (chatwoot)**:
  - Multi-session chat widget (`widget.js`) with responsive navigation and inbox dashboard endpoints.
