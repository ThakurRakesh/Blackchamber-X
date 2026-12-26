# 2026-12-26 · Security lab, protected files, desktop screens, Gemma / Phi, method docs

Branch `complete-features` · version 2.1.0 · commits fca667b, 7d1848a, 7b01950, b3ea1d5 and the docs commit

## Problem

After v2.0 some items were still open:

- Files and share links could leave the Studio without a password of the user's choosing.
- There was no screen to tune encryption, and no way to train or test LLM, agent and bot security.
- The engine ran only Llama / Mistral / Qwen, evaluated prompts one token at a time and used a fixed chat template.
- The desktop app lacked the v2.0 screens.
- Methods had no explanation of what they do, how, or why.

## Solution

| Area | Code changes |
| :--- | :--- |
| `.bcx` files | `Security/BcxFileCrypto.cs` (format, `CryptoSettingsStore`), `wwwroot/bcx.js` (browser decrypt), CLI `file` and `key` commands |
| Share links | `Workspace/ProtectedShares.cs`, `share.html`, `SecurityEndpoints` (`/share/p/{token}`, `/info`, `/file`) |
| Crypto settings | `/studio/crypto/settings`, `security.js`, `EncryptionView` |
| Security lab | `Lab/SecurityLab.cs` (lessons, 22 cases, `Judge`, scoring, sealed history, Markdown report), `/studio/lab/*`, `SecurityLabView` |
| Engine | `llm.cpp`: Gemma 1/2/3 (sliding window, softcaps, dual RoPE base, post norms, GELU), Phi-3 (fused qkv, gate/up, partial rotary), `eval_batch` (64 tokens), fused Q4_K / Q6_K dots |
| Templates | `LocalModels/MiniJinja.cs` (in-house Jinja subset), `LocalModelHost.RenderJinja` with built-in fallback |
| Desktop | 6 new WPF views, scrollable sidebar, busy overlay |
| Docs | XML `<summary>` + `<remarks>How it works / Purpose</remarks>` on every C# method and constructor |

```mermaid
flowchart LR
  U[User password] --> K[PBKDF2-SHA-256/512]
  K --> E[AES-256-GCM chunks<br/>header + counter + final as AAD]
  E --> F[.bcx file]
  F -->|download| D[clms / desktop / browser]
  F -->|share| S[Signed token HMAC-SHA-384<br/>expiry, sealed record]
  S --> B[share.html + bcx.js<br/>decrypts in the browser]
  L[Security lab] --> T{Target}
  T --> A[Agent via ChatGateway]
  T --> M[Local GGUF model]
  T --> X[Outside bot via egress policy]
  A & M & X --> J[Judge: refuse / no leak / bounded ...] --> G[Score + A–F grade] --> R[Sealed run, .bcx report]
```

## Impact

- Files, audit exports and reports can be password-protected end to end; the server never sees a share's plain file.
- Admins can rehearse attacks on their own agents and models and get a graded report.
- Gemma 3 270M runs at about 70 tokens/s on prompts and 10 tokens/s generating on 2 CPU cores; Qwen2.5-0.5B Q4_K_M generation rose from 3.85 to 4.1 tokens/s.
- Tests: 191 passing (was 156 at v2.0); C++ self-test passes; the full solution including WPF builds with 0 errors.

## Screenshots

| | |
| :---: | :---: |
| ![Security lab](../images/v2/07-security-lab.png) | ![Suite results](../images/v2/09-lab-suite-results.png) |
| ![Encryption](../images/v2/10-encryption.png) | ![Share opened](../images/v2/13-share-opened.png) |
