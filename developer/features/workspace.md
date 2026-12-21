# Feature: Workspace

This file gives the workflow for the Workspace feature.
The generator found this feature on branch `blackchamber-x` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Workspace modules converted to .NET from the reference repos: OpenProject (projects / work packages), cal.diy (event types, slots, bookings, .ics), open-seo (SEO audit), VoiceStudio (TTS), open-higgsfield (image studio), openwhispr + Cap (recordings, transcripts, share links), plus OpenAI-compatible audio / image endpoints.

Source: XML doc comment in `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs`.

## Files

| Role | File |
|------|------|
| API endpoint | `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` |
| Data access / storage | `src/BlackchamberX.Infrastructure/Workspace/WorkspaceDbContext.cs` |
| Support code | `src/BlackchamberX.Domain/Workspace/Workspace.cs` |
| Tests | `tests/BlackchamberX.Tests/WorkspaceUnitTests.cs` |

## Entry points

| File | Route or method |
|------|-----------------|
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Get /bot/challenge` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Get /projects` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Post /projects` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Get /projects/{id}` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Get /projects/{id}/work-packages` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Post /projects/{id}/work-packages` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Patch /work-packages/{id}` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Delete /work-packages/{id}` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Get /scheduling/event-types` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Post /scheduling/event-types` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Get /scheduling/bookings` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Post /scheduling/bookings/{id}/cancel` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Get /scheduling/bookings/{id}/ics` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Get /{eventTypeId}` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Get /{eventTypeId}/slots` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Post /{eventTypeId}` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Post /seo/audit` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Get /media-models` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Post /media-models/{id}/install` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Post /media-models/{id}/cancel` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Delete /media-models/{id}` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Post /media-models/import` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Post /voice/tts` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Get /images/status` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | `Post /images/generate` |

## Key methods

| Class | Method |
|-------|--------|
| `WorkspaceEndpoints` | `SeoAuditDto()` |
| `WorkspaceEndpoints` | `ShareDto()` |
| `WorkspaceEndpoints` | `OpenAiSpeechDto()` |
| `WorkspaceEndpoints` | `OpenAiImageDto()` |
| `WorkspaceEndpoints` | `MapWorkspaceEndpoints()` |
| `WorkspaceEndpoints` | `API()` |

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

- `tests/BlackchamberX.Tests/WorkspaceUnitTests.cs`

## Checklist

1. The feature does not crash on bad input.
2. Each screen has a Back button and a Home button.
3. A loader shows while a process runs.
4. Sensitive data is encrypted.
5. Tests pass.
