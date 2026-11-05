# Third-Party Notices & Attribution

Custom LLM Studio (ZARQEV TECHNOLOGIES) re-implements selected design patterns, algorithms, and architectural concepts from several open-source projects in idiomatic C# / .NET 10 with Clean Architecture. No proprietary code is copied where prohibited, and original author copyrights and licenses are acknowledged below.

---

### 1. Soup (`MakazhanAlpamys/Soup`)
- **License:** Apache License 2.0
- **Attribution:** Makazhan Alpamys & Soup Contributors
- **Ported Capabilities:** Fine-tuning sidecar configuration (`soup.yaml`), dataset linting & hygiene doctor, memorization canary probe, air-gapped training pipeline, evaluation harness.

### 2. edge0 (`edge0-ai/edge0`)
- **License:** Apache License 2.0
- **Attribution:** edge0-ai Contributors
- **Ported Capabilities:** Mixture-of-Experts (MoE) streaming inference architecture, memory-mapped expert weight offloading from disk, top-K router gating, and LoRA adapter integration. Note: Original Apple MLX framework is replaced with native C# tensors and memory-mapped files.

### 3. leantoken
- **License:** MIT License / Apache License 2.0
- **Attribution:** LeanToken Contributors
- **Ported Capabilities:** Explicit context token budgeting, prompt packing, token accounting, per-call inference usage tracking.

### 4. AgentScope (`modelscope/agentscope`)
- **License:** Apache License 2.0
- **Attribution:** Alibaba Group & AgentScope Contributors
- **Ported Capabilities:** Scope-bound agent abstractions, model runtime routing middleware, SOP step-based task plans, A2A (agent-to-agent) mutual authentication protocols.

### 5. rag-from-scratch, ai-agents-from-scratch, ai-product-from-scratch
- **License:** MIT License
- **Attribution:** Harrison Chase, LangChain, & AI-From-Scratch Contributors
- **Ported Capabilities:** Hybrid BM25 + Vector retrieval with Reciprocal Rank Fusion (RRF), heuristic query rewriting, Maximal Marginal Relevance (MMR) diversity re-ranking, ReAct reasoning loop, JSON Schema validation with bounded retry.

### 6. how-to-build-a-coding-agent
- **License:** Concept only (ideas only; clean-room reimplementation in C#)
- **Ported Capabilities:** Sandboxed, read-only workspace navigation tools (`files.list`, `files.read`, `files.search`) with path traversal guards and label inheritance.

### 7. qwen-code & deepseek-harness
- **License:** Apache License 2.0 (qwen-code) / MIT License (deepseek-harness)
- **Ported Capabilities:** Secure plugin system, SHA-256 hash-pinned manifest verification, sub-agent skills routing, multi-provider runtime switching.

### 8. Agency Agents (`msitarzewski/agency-agents`)
- **License:** MIT License
- **Attribution:** Mike Sitarzewski & Agency Agents Contributors
- **Ported Capabilities:** Persona library catalogue, front-matter persona definition importer, scope-checked agent provisioning templates.

### 9. mem0 (`mem0ai/mem0`)
- **License:** Apache License 2.0
- **Attribution:** Mem0 Inc. & Contributors
- **Ported Capabilities:** Long-term episodic and factual memory manager implementing cognitive memory operations (`ADD`, `UPDATE`, `DELETE`, `NONE`) with classification filtering.

### 10. codebase-memory-mcp
- **License:** MIT License
- **Attribution:** Codebase Memory MCP Contributors
- **Ported Capabilities:** Local codebase knowledge graph for agents: symbol parsing (classes, interfaces, methods, structs), reference tracking, call-graph indexing, structural code search, outline generation exposed over MCP.

### 11. reverse-skill
- **License:** MIT License
- **Attribution:** reverse-skill Contributors
- **Ported Capabilities:** Deterministic regex and keyword skill routing table format (`routing.json`), tool guardrails, and red-team regression benchmarking.

### 12. REA (`morluto/rea`) & awesome-reverse-engineering
- **License:** MIT License (REA) / CC0 1.0 Universal
- **Ported Capabilities:** Static, defensive artifact inspection of model weights and plugin assemblies: GGUF header validation, safetensors metadata parsing, PyTorch pickle deserialization exploit scanning, PE/.NET assembly inspection.

### 13. openwhispr / VoiceStudio
- **License:** MIT / Apache 2.0
- **Ported Capabilities:** Offline audio ingestion sidecar pattern (whisper.cpp) for transcribing sensitive audio logs into knowledge collections.

### 14. chatwoot
- **License:** MIT License
- **Attribution:** Chatwoot Inc.
- **Ported Capabilities:** Embeddable agent chat widget component and conversational session management.

---

### Third-Party NuGet Dependencies

| Package | License | Purpose |
| :--- | :--- | :--- |
| `Konscious.Security.Cryptography.Argon2` | MIT | Password hashing with memory-hard Argon2id |
| `Microsoft.EntityFrameworkCore.Sqlite` | MIT | SQLite database provider with encryption support |
| `Microsoft.Data.Sqlite` | MIT | Low-level SQLite database access |
| `SQLitePCLRaw.bundle_e_sqlite3` | Apache-2.0 | Native SQLite binary packaging |
| `YamlDotNet` | MIT | Safe YAML parsing for Soup configurations |
| `Microsoft.AspNetCore.Mvc.Testing` | MIT | Integration testing harness |
| `coverlet.collector` | MIT | Code coverage collection |
| `Microsoft.NET.Test.Sdk` | MIT | .NET Test Platform |
| `xunit` / `xunit.runner.visualstudio` | Apache-2.0 | Unit and integration test framework |
