# Feature: Compat

This file gives the workflow for the Compat feature.
The generator found this feature on branch `feature/full-studio` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Write the purpose of the Compat feature here in one sentence.
Write who uses it and why.

## Files

| Role | File |
|------|------|
| API endpoint | `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` |

## Entry points

| File | Route or method |
|------|-----------------|
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Get /api/version` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Get /api/tags` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Get /api/ps` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Post /api/show` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Post /api/chat` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Post /api/generate` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Post /api/embed` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Post /api/embeddings` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Get /v1/models` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Post /v1/chat/completions` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Post /v1/completions` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Post /v1/embeddings` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | `Post /v1/messages` |

## Key methods

| Class | Method |
|-------|--------|
| `CompatEndpoints` | `MapCompatEndpoints()` |

## Workflow

1. The API endpoint receives the request. Middleware applies rate limiting and authorization.
2. The result goes back to the caller.

```mermaid
flowchart LR
  C[Caller] --> API[API endpoint]
```

## Change this feature

1. Read the files in the Files table.
2. Write a failing test for the new behavior.
3. Change the code. Keep the change small.
4. Run all tests.
5. Start the app and do the workflow above by hand.
6. Update this file, the README, and the `docs/` change log.

## Tests

NOTE: The generator found no tests for this feature. Add tests.

## Checklist

1. The feature does not crash on bad input.
2. Each screen has a Back button and a Home button.
3. A loader shows while a process runs.
4. Sensitive data is encrypted.
5. Tests pass.
