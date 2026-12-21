# Feature: Studio

This file gives the workflow for the Studio feature.
The generator found this feature on branch `blackchamber-x` on 2026-12-21.
Update this file when you change the feature.

## Purpose

An API call failed. is the Studio's own error text, safe to show to the user.

Source: XML doc comment in `src/BlackchamberX.Client/StudioClient.cs`.

## Files

| Role | File |
|------|------|
| API endpoint | `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` |
| Business logic | `src/BlackchamberX.Client/StudioClient.cs` |
| Data access / storage | `src/BlackchamberX.Infrastructure/Persistence/StudioDbContext.cs` |
| Support code | `src/BlackchamberX.Infrastructure/Observability/StudioDiagnostics.cs` |
| Support code | `src/BlackchamberX.Infrastructure/Security/StudioKeyRing.cs` |

## Entry points

| File | Route or method |
|------|-----------------|
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Get /about` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Get /health` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /auth/login` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /auth/logout` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Get /me` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /accounts` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Get /accounts` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /apikeys` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Get /apikeys` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Delete /apikeys/{id}` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Get /models` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /models/ollama` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /models/import` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /models/{versionId}/promote` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Get /agents` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Get /agents/{id}` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /agents` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Put /agents/{id}` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /agents/{id}/publish` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /agents/{id}/unpublish` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /agents/{id}/disable` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /agents/{id}/enable` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /agents/{id}/redteam` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Post /chat` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | `Get /collections` |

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
| `StudioClient` | `AccountInfo()` |
| `StudioClient` | `AboutInfo()` |
| `StudioClient` | `AgentInfo()` |
| `StudioClient` | `ChatMessage()` |
| `StudioClient` | `Citation()` |
| `StudioClient` | `ChatMeta()` |
| `StudioClient` | `ChatReply()` |

## Workflow

1. The API endpoint receives the request. Middleware applies rate limiting and authorization.
2. The service applies the business rules.
3. The repository reads or writes the data. Sensitive data uses AES-256-GCM.
4. The result goes back to the caller.

```mermaid
flowchart LR
  C[Caller] --> API[API endpoint] --> Logic[Business logic] --> Data[Data access / storage] --> Other[Support code]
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
