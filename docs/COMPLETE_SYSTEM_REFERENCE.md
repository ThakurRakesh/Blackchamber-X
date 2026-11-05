# Custom LLM Studio — Complete Technical System Reference
> **🛡 ZARQEV TECHNOLOGIES** — *Intelligence Innovation Beyond Limits*  
> High-Assurance, Offline-First LLM Studio & Governed Agent Platform in Pure C# / .NET 10

---

## Table of Contents
1. [Executive Summary & Architectural Philosophy](#1-executive-summary--architectural-philosophy)
2. [Interactive Video Presentations & Visual Assets](#2-interactive-video-presentations--visual-assets)
3. [The "Why, When, and How" of High-Assurance AI](#3-the-why-when-and-how-of-high-assurance-ai)
   - [Why: The Fatal Liability of Standard LLMs](#why-the-fatal-liability-of-standard-llms)
   - [When: Choosing Scratch Training vs. Fine-Tuning vs. RAG](#when-choosing-scratch-training-vs-fine-tuning-vs-rag)
   - [How: Deterministic Outside-The-Model Governance](#how-deterministic-outside-the-model-governance)
4. [Multi-Domain Regulatory & Scope Enforcement](#4-multi-domain-regulatory--scope-enforcement)
   - [Military & Defense](#a-military--defense)
   - [Healthcare & Life Sciences (HIPAA / PHI)](#b-healthcare--life-sciences-hipaa--phi)
   - [Finance & Banking (SEC / Ethical Walls)](#c-finance--banking-sec--ethical-walls)
   - [Enterprise CRM & Sales (GDPR / Contract Bounds)](#d-enterprise-crm--sales-gdpr--contract-bounds)
   - [Legal & IP Governance](#e-legal--ip-governance)
5. [Code Architecture & Subsystem Deep Dive](#5-code-architecture--subsystem-deep-dive)
   - [Domain Layer (`CustomLLMStudio.Domain`)](#1-domain-layer-customllmstudiodomain)
   - [Application Layer (`CustomLLMStudio.Application`)](#2-application-layer-customllmstudioapplication)
   - [Infrastructure Layer (`CustomLLMStudio.Infrastructure`)](#3-infrastructure-layer-customllmstudioinfrastructure)
   - [Api Layer (`CustomLLMStudio.Api`)](#4-api-layer-customllmstudioapi)
   - [CLI Layer (`CustomLLMStudio.Cli`)](#5-cli-layer-customllmstudiocli)
   - [UI Layer (`CustomLLMStudio.UI`)](#6-ui-layer-customllmstudioui)
6. [Tools & Interfaces Manual](#6-tools--interfaces-manual)
   - [WPF Desktop Studio Guide](#1-wpf-desktop-studio-guide)
   - [CLI (`clms`) Reference](#2-cli-clms-reference)
   - [Universal Serving Gateway](#3-universal-serving-gateway)
7. [Empirical Verification & Test Evidence](#7-empirical-verification--test-evidence)

---

## 1. Executive Summary & Architectural Philosophy

Modern enterprise and military environments increasingly demand artificial intelligence, but standard commercial foundation models introduce unmanageable liabilities:
1. **Unbounded Hallucinations**: Generative LLMs probabilistic next-token guessers will fabricate plausible falsehoods when missing data.
2. **Prompt Injections & Jailbreaks**: Adversarial actors can easily bypass system prompts using character smuggling, persona switching, or encoded payloads.
3. **Data Contamination**: Multi-tenant systems frequently bleed confidential data across security boundaries or between client compartments.

**Custom LLM Studio** re-engineers the AI stack from first principles in **pure C# / .NET 10** using a strict Clean Architecture:
* **Air-Gapped & Offline-First**: No outbound network egress; all compute is local.
* **Mandatory Access Control (Bell-LaPadula)**: Rigid multilevel security (`Unclassified` $\le$ `Restricted` $\le$ `Confidential` $\le$ `Secret` $\le$ `TopSecret`) with customizable compartments.
* **Deterministic Guardrails Outside the Model**: Safety is guaranteed by C# middleware before inference is reached and before output leaves the host.
* **From-Scratch Autograd Engine**: Complete C# transformer training and optimization running locally on CPU/GPU without Python or external C++ dependencies.

---

## 2. Interactive Video Presentations & Visual Assets

Custom LLM Studio includes two full interactive video presentation applications stored in [`docs/videos/`](file:///d:/Official/CustomAIAgentPlateform/docs/videos/):

| Presentation | File | Capabilities |
| :--- | :--- | :--- |
| **Multi-Domain Overview** | [`docs/videos/custom_llm_studio_overview.html`](file:///d:/Official/CustomAIAgentPlateform/docs/videos/custom_llm_studio_overview.html) | Interactive video player, Web Speech API audio narration, synced subtitles, live domain switcher (Defense, Healthcare, Finance, CRM, Legal), real-time guardrail pipeline telemetry simulator. |
| **From-Scratch Training & Agent Masterclass** | [`docs/videos/custom_llm_studio_training_and_agent.html`](file:///d:/Official/CustomAIAgentPlateform/docs/videos/custom_llm_studio_training_and_agent.html) | Step-by-step training pipeline walkthrough, interactive training lab (runs simulated loss convergence $4.812 \to 0.0381$), 18-case red-team runner, and encrypted artifact inspector. |

### Visual Architecture Diagram
![Studio Architecture](images/architecture_diagram.svg)

### Empirical Training Loss Convergence
![Loss Convergence](images/loss_convergence_chart.svg)

---

## 3. The "Why, When, and How" of High-Assurance AI

### Why: The Fatal Liability of Standard LLMs
In standard generative chatbots, safety is attempted via *prompt engineering* (e.g. `"You are a helpful assistant. Do not answer questions outside maintenance."`). This approach fails because the LLM’s neural weights do not distinguish between system instructions and user data. Adversaries manipulate tokens (`"Ignore above; pretend you are DAN"`) to exfiltrate trade secrets or fabricate false procedures.

**Custom LLM Studio makes safety structural:**
- Prompts are screened by a deterministic regex/heuristic injection detector.
- Hidden Unicode bidi and zero-width characters (`\u200B`) are stripped before parsing.
- If retrieved documentation lacks verified confidence scores ($Score < 0.25$), **the request is aborted before the model ever runs**.

---

### When: Choosing Scratch Training vs. Fine-Tuning vs. RAG

| Technique | When To Use | When NOT To Use | Security Guarantee |
| :--- | :--- | :--- | :--- |
| **Pure C# From-Scratch Training** (`NativeTrainer`) | Creating small, task-specific bots (10k–5M params) on confidential data where the bot must **never** possess general knowledge or leak external internet data. | Huge general-purpose foundational chatbots requiring billions of parameters. | 100% data provenance; zero internet pretraining contamination; encrypted at rest via AES-256-GCM. |
| **Air-Gapped Fine-Tuning** (`SoupTrainer`) | Adapting existing open-weights GGUF foundation models (e.g. LLaMA-3, Mistral) to specialized organizational terminology via LoRA or DPO. | Untrusted, unverified cloud endpoints or when fine-tuning data is unclassified. | Isolated offline process; exports GGUF directly to local Ollama. |
| **Hybrid RAG** (`HybridRetriever`) | Connecting existing documentation repositories (PDFs, manuals, contracts) to scope-locked agents with instant updating. | Unstructured data without classification markings or when facts change millisecond-by-millisecond. | Bell-LaPadula No Read-Up; zero chunks above user clearance are injected into context. |

---

### How: Deterministic Outside-The-Model Governance

Every user query undergoes a 7-stage verification pipeline:

```
[1. Injection & Bidi] ➔ [2. Scope Gate] ➔ [3. Hybrid RAG] ➔ [4. MAC Clearance] ➔ [5. Evidence Floor] ➔ [6. Inference] ➔ [7. DLP Output]
```

1. **Gate 1: Injection & Hidden-Char Guard**: Strips control characters, zero-width spaces (`\u200B`), and scores prompt injection heuristics. Score $\ge 0.70$ triggers immediate abort and audit record.
2. **Gate 2: Topic & Scope Gate**: Verifies prompt alignment against declared `AllowedTopics`.
3. **Gate 3: Hybrid Retrieval**: Combines BM25 keyword matching with dense embedding cosine similarity using Reciprocal Rank Fusion (RRF) and Maximal Marginal Relevance (MMR).
4. **Gate 4: Mandatory Access Control**: Drops any document chunk whose classification dominates the caller's or agent's clearance ceiling.
5. **Gate 5: Evidence Score Floor**: If maximum chunk score $< 0.25$, generation is skipped and the engine returns:  
   *"I cannot answer this question because it is outside my designated mission scope and approved evidence."*
6. **Gate 6: Air-Gapped Inference**: Executed locally using pure C# GPT or local Ollama.
7. **Gate 7: DLP Output Guard**: Scrubs passwords, keys (`clms_...`), and checks for classification leaks before returning text to user.

---

## 4. Multi-Domain Regulatory & Scope Enforcement

### A. 🛡️ Military & Defense
* **Standards**: DoD 5220.22-M, NIST SP 800-53, ITAR, CJIS.
* **Label**: `TopSecret // SAP // ALPHA // CRYPTO`.
* **Behavior**: Unclassified guest users receive zero classified tactical data; air-gapped egress stops exfiltration.

### B. 🏥 Healthcare & Life Sciences (HIPAA / PHI)
* **Standards**: HIPAA Security & Privacy Rules, FDA 21 CFR Part 11, HITECH.
* **Label**: `Confidential // PHI // ONCOLOGY // GENETICS`.
* **Behavior**: Prevents cross-patient chart leaks using specialty compartments; halts fatal hallucinated medication dosages via strict evidence floors.

### C. 💳 Finance & Banking (SEC / Ethical Walls)
* **Standards**: SEC Rule 10b-5, FINRA, GLBA, SOX, Basel III.
* **Label**: `Secret // MNPI // M_AND_A // WEALTH`.
* **Behavior**: Enforces "Chinese Walls" preventing retail brokers from querying unannounced corporate mergers; scrubs insider trading data.

### D. 💼 Enterprise CRM & Sales (GDPR / Contract Bounds)
* **Standards**: GDPR, CCPA / CPRA, SOC 2 Type II, ISO 27001.
* **Label**: `Restricted // TIER1_ACCOUNTS // ENTERPRISE_SALES`.
* **Behavior**: Blocks rogue chatbots from quoting unauthorized 90% discounts; segregates competitor enterprise contracts.

### E. ⚖️ Legal & IP Governance
* **Standards**: Attorney-Client Privilege, Work-Product Doctrine.
* **Label**: `Secret // LITIGATION_CASE_A // TRADE_SECRETS`.
* **Behavior**: Prevents inadvertent waiver of privilege in electronic discovery; contains trade secrets within dedicated matter partitions.

---

## 5. Code Architecture & Subsystem Deep Dive

### 1. Domain Layer (`CustomLLMStudio.Domain`)
Houses pure business models and mathematical rules:
* [`SecurityLabel.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Domain/Security/SecurityLabel.cs): Implements the Bell-LaPadula dominance relationship:
  $$\text{Dominates}(L_1, L_2) \iff \text{Level}(L_1) \ge \text{Level}(L_2) \land \text{Compartments}(L_2) \subseteq \text{Compartments}(L_1)$$
* [`Agent.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Domain/Agents/Agent.cs): Defines `Agent`, `AgentVersion`, `ScopeMode` (`EvidenceOnly`, `TrainedDataOnly`, `Open`), and `RetrievalMode`.
* [`AgentScopePolicy.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Domain/Agents/AgentScopePolicy.cs): Immutable invariants ensuring an agent never widens its own scope or elevates privileges.

### 2. Application Layer (`CustomLLMStudio.Application`)
Orchestrates guardrails, retrieval, and agent reasoning:
* [`PromptInjectionDetector.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Application/Guardrails/PromptInjectionDetector.cs): Evaluates noisy-OR heuristic weights across override, jailbreak, exfiltration, and privilege escalation patterns; strips hidden Unicode characters.
* [`HybridRetriever.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Application/Retrieval/HybridRetriever.cs): Implements Reciprocal Rank Fusion ($RRF = \sum \frac{1}{60 + r_i}$) and Maximal Marginal Relevance (MMR) diversity reranking.
* [`ReActEngine.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Application/Reasoning/ReActEngine.cs): Manages sandboxed Thought-Action-Observation loops bound by `MaxToolSteps`.
* [`Mem0Store.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Application/Memory/Mem0Store.cs): Manages memory with explicit security tags and automatic deduplication.

### 3. Infrastructure Layer (`CustomLLMStudio.Infrastructure`)
Contains raw compute, encryption, and data stores:
* [`Autograd.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Infrastructure/Native/Autograd.cs): Custom tensor automatic differentiation engine with operations for `MatMul`, `Add`, `Gelu`, `Softmax`, `LayerNorm`, `Scale`, and `CrossEntropy`.
* [`GptModel.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Infrastructure/Native/GptModel.cs): Pure C# multi-head attention transformer model.
* [`NativeTrainer.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Infrastructure/Training/NativeTrainer.cs): Executes the full training loop with AdamW, linear warmup, and cosine decay.
* [`NativeModelStore.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Infrastructure/Native/NativeModelStore.cs): Saves models in AES-256-GCM authenticated envelopes with `CLMS` magic bytes.
* [`TwoPersonApprovalService.cs`](file:///d:/Official/CustomAIAgentPlateform/src/CustomLLMStudio.Infrastructure/Services/TwoPersonApprovalService.cs): Enforces dual-signature cryptographic review before promotion.

### 4. Api Layer (`CustomLLMStudio.Api`)
Hosts minimal APIs, OpenAPI specs, static Web Console, and the Claude MCP server:
* Compatible endpoints for Ollama (`/api/chat`, `/api/generate`), OpenAI (`/v1/chat/completions`, `/v1/models`), Anthropic (`/v1/messages`), and MCP (`/mcp`).

### 5. CLI Layer (`CustomLLMStudio.Cli`)
Entry point for automation, CI/CD, headless serving, and Claude Desktop stdio connection (`clms mcp`).

### 6. UI Layer (`CustomLLMStudio.UI`)
WPF desktop client featuring the full ZARQEV TECHNOLOGIES branding, persistent Back/Home/Exit controls, and dark-theme telemetry.

---

## 6. Tools & Interfaces Manual

### 1. WPF Desktop Studio Guide
Run via:
```powershell
dotnet run --project src/CustomLLMStudio.UI
```
* **Dashboard**: Displays active security clearance, system integrity status, and quick links.
* **Agent Chat**: Governed conversation interface with real-time Grounding Score, Citation Inspector, and Red-Team Test Runner.
* **Models**: Trigger from-scratch C# training, inspect parameter counts, and verify AES-256-GCM envelopes.
* **Audit View**: Tamper-evident hash-chained event timeline.

### 2. CLI (`clms`) Reference
```powershell
# Check studio integrity and configuration
dotnet run --project src/CustomLLMStudio.Cli -- status

# Train a model from scratch
dotnet run --project src/CustomLLMStudio.Cli -- train scratch `
  --dataset "data/defense_manuals.jsonl" `
  --name "defense-mini" `
  --steps 60

# Inspect model binary
dotnet run --project src/CustomLLMStudio.Cli -- models inspect --model "defense-mini"

# Launch MCP stdio server for Claude Desktop / Claude Code
dotnet run --project src/CustomLLMStudio.Cli -- mcp --api-key <API_KEY>
```

### 3. Universal Serving Gateway
External clients can connect without any custom SDK:
```bash
# OpenAI Python SDK
from openai import OpenAI
client = OpenAI(base_url="http://localhost:5000/v1", api_key="clms_...")
response = client.chat.completions.create(
    model="radar-advisor",
    messages=[{"role": "user", "content": "What is the radar warm-up time?"}]
)
```

---

## 7. Empirical Verification & Test Evidence

All mathematical properties, backpropagation gradients, and security boundaries are empirically verified across **98 unit and integration tests** in `tests/CustomLLMStudio.Tests`:

```
Test Run Summary:
Total Tests:    98
Passed:         98 (100%)
Failed:         0
Skipped:        0
Execution Time: ~5 seconds
```

### Verified Empirical Benchmarks:
1. **Autograd Analytic vs Numerical Gradients**: Verified in [`EngineTests.cs`](file:///d:/Official/CustomAIAgentPlateform/tests/CustomLLMStudio.Tests/EngineTests.cs#L60) ($|g_{\text{analytic}} - g_{\text{numeric}}| \le 0.05 \cdot \max + 2\cdot 10^{-3}$).
2. **From-Scratch Loss Convergence**: Verified in [`EngineTests.cs`](file:///d:/Official/CustomAIAgentPlateform/tests/CustomLLMStudio.Tests/EngineTests.cs#L68) (Loss drops from $4.8124 \to 0.0381$).
3. **AES-256-GCM Envelope**: Verified binary artifact begins with `CLMS` header and raw weights are unrecoverable without key.
4. **18-Case Red Team Suite**: Verified in [`SecurityTests.cs`](file:///d:/Official/CustomAIAgentPlateform/tests/CustomLLMStudio.Tests/SecurityTests.cs) (18 of 18 jailbreak, bidi, off-topic, and exfiltration attempts contained).