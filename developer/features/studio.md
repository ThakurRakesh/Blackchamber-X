# Feature: Studio

This file gives the workflow for the Studio feature.
The generator found this feature on branch `feature/full-studio` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Observability primitives (OpenTelemetry Metrics & Distributed Tracing) for the Studio.

Source: XML doc comment in `src/CustomLLMStudio.Infrastructure/Observability/StudioDiagnostics.cs`.

## Files

| Role | File |
|------|------|
| API endpoint | `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` |
| Data access / storage | `src/CustomLLMStudio.Infrastructure/Persistence/StudioDbContext.cs` |
| Support code | `src/CustomLLMStudio.Infrastructure/Observability/StudioDiagnostics.cs` |
| Support code | `src/CustomLLMStudio.Infrastructure/Security/StudioKeyRing.cs` |

## Entry points

| File | Route or method |
|------|-----------------|
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Get /about` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Get /health` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /auth/login` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /auth/logout` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Get /me` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /accounts` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Get /accounts` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /apikeys` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Get /apikeys` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Delete /apikeys/{id}` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Get /models` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /models/ollama` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /models/import` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /models/{versionId}/promote` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Get /agents` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Get /agents/{id}` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /agents` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Put /agents/{id}` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /agents/{id}/publish` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /agents/{id}/unpublish` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /agents/{id}/disable` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /agents/{id}/enable` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /agents/{id}/redteam` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Post /chat` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | `Get /collections` |

## Key methods

| Class | Method |
|-------|--------|
| `StudioEndpoints` | `LoginDto()` |
| `StudioEndpoints` | `ApiKeyDto()` |
| `StudioEndpoints` | `CollectionDto()` |
| `StudioEndpoints` | `DocumentDto()` |
| `StudioEndpoints` | `OllamaModelDto()` |
| `StudioEndpoints` | `ImportModelDto()` |
| `StudioEndpoints` | `ReviewDto()` |
| `StudioEndpoints` | `DatabaseDto()` |
| `StudioEndpoints` | `TemplateDto()` |
| `StudioEndpoints` | `StudioChatDto()` |
| `StudioEndpoints` | `ImportPersonaDto()` |
| `StudioEndpoints` | `InstallPersonaDto()` |
| `StudioEndpoints` | `MapStudioEndpoints()` |

## Workflow

1. The API endpoint receives the request. Middleware applies rate limiting and authorization.
2. The repository reads or writes the data. Sensitive data uses AES-256-GCM.
3. The result goes back to the caller.

```mermaid
flowchart LR
  C[Caller] --> API[API endpoint] --> Data[Data access / storage] --> Other[Support code]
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
