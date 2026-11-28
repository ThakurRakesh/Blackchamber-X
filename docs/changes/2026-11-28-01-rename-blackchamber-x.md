# 2026-11-28 · Rename to 🛡 Blackchamber-X

## Problem
The product was called "Custom LLM Studio". The owner renamed it to **🛡 Blackchamber-X**.

## Solution
- Projects, folders, solution and namespaces: `CustomLLMStudio.*` → `BlackchamberX.*` (`BlackchamberX.slnx`).
- Product name in the API (`/studio/about`), web console, desktop app, CLI help, docs, diagrams and Docker image names.
- Environment variables: new `BCX_*` names (`BCX_MASTER_KEY`, `BCX_API_URL`, …) through `Env.Get`, with the old `CLMS_*` names still accepted.
- Proof-of-work header renamed to `X-BCX-PoW`; `X-CLMS-PoW` still accepted.
- Kept on purpose: the `CLMS` magic bytes inside encrypted files, so data written before the rename still opens.

## Diagram
```mermaid
flowchart LR
  A[CustomLLMStudio.* projects] -->|git mv + namespace rewrite| B[BlackchamberX.* projects]
  C[CLMS_* env vars] --> D{Env.Get}
  E[BCX_* env vars] --> D
  D -->|BCX_ wins, CLMS_ fallback| F[Running app]
  G[Encrypted files with CLMS magic] -->|unchanged format| F
```

## Code changes
- `git mv` of every `CustomLLMStudio*` path; text rewrite in .cs, .csproj, .xaml, .json, .md, .html, .js, .svg, .yml, scripts.
- New `src/BlackchamberX.Domain/Common/Env.cs`.
- `Program.cs` (API, CLI), `StudioKeyRing.cs`: read env vars through `Env.Get`.

## Impact
- Build: clean. Tests: 120/120 pass.
- Existing installs: data, keys and old env var names keep working.
- The GitHub repository is still named `customLLMStudio`; renaming it on GitHub is a one-click owner action and GitHub redirects the old URL.
