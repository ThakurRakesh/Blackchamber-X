# Architecture: Blackchamber-X

This file uses code from branch `feature/full-studio` of this repository.
The generator scanned the code and found the examples below. Each example shows where, when, why, how, a test, the impact, and the pros and cons.
All text uses ASD-STE100 Simplified Technical English.

Code files scanned: 108. Languages: .cs (97), .xaml (11).

## Projects in this repository

| Project | Type | Target |
|---------|------|--------|
| `src/CustomLLMStudio.Api/CustomLLMStudio.Api.csproj` | Web/API | - |
| `src/CustomLLMStudio.Application/CustomLLMStudio.Application.csproj` | Library/App | - |
| `src/CustomLLMStudio.Cli/CustomLLMStudio.Cli.csproj` | Library/App | - |
| `src/CustomLLMStudio.Domain/CustomLLMStudio.Domain.csproj` | Library/App | - |
| `src/CustomLLMStudio.Infrastructure/CustomLLMStudio.Infrastructure.csproj` | Library/App | - |
| `src/CustomLLMStudio.UI/CustomLLMStudio.UI.csproj` | Library/App | net10.0-windows |
| `tests/CustomLLMStudio.Tests/CustomLLMStudio.Tests.csproj` | Test | - |

## Project dependency graph

```mermaid
flowchart LR
  CustomLLMStudio_Api[CustomLLMStudio.Api] --> CustomLLMStudio_Infrastructure[CustomLLMStudio.Infrastructure]
  CustomLLMStudio_Application[CustomLLMStudio.Application] --> CustomLLMStudio_Domain[CustomLLMStudio.Domain]
  CustomLLMStudio_Cli[CustomLLMStudio.Cli] --> CustomLLMStudio_Infrastructure[CustomLLMStudio.Infrastructure]
  CustomLLMStudio_Infrastructure[CustomLLMStudio.Infrastructure] --> CustomLLMStudio_Application[CustomLLMStudio.Application]
  CustomLLMStudio_UI[CustomLLMStudio.UI] --> CustomLLMStudio_Domain[CustomLLMStudio.Domain]
  CustomLLMStudio_UI[CustomLLMStudio.UI] --> CustomLLMStudio_Application[CustomLLMStudio.Application]
  CustomLLMStudio_UI[CustomLLMStudio.UI] --> CustomLLMStudio_Infrastructure[CustomLLMStudio.Infrastructure]
  CustomLLMStudio_Tests[CustomLLMStudio.Tests] --> CustomLLMStudio_Infrastructure[CustomLLMStudio.Infrastructure]
  CustomLLMStudio_Tests[CustomLLMStudio.Tests] --> CustomLLMStudio_Api[CustomLLMStudio.Api]
```

## Top folders (code files)

| Folder | Files |
|--------|-------|
| `src` | 105 |
| `tests` | 3 |

## Layers found

`Domain` (16 files), `Application` (12 files), `Infrastructure` (48 files), `Api` (6 files), `UI` (22 files), `Services` (7 files), `Data` (1 files)

## Entry points

| File | Line |
|------|------|
| `src/CustomLLMStudio.Api/Program.cs` | 19 |

**Example from this repo**

```csharp
    Environment.Exit(3);
}

var builder = WebApplication.CreateBuilder(args);

// ---- decrypt enc: config values (key from CLMS_CONFIG_KEY; never committed)
ConfigProtector.DecryptInPlace(builder.Configuration);
```

## Request / data flow in this repo

```mermaid
flowchart LR
  U[User] --> P[Presentation]
  P --> S[Services 12 files]
  S --> D[Data 4 files]
  D --> DB[(Storage)]
```

DI registrations: 56. Docker files: `docker-compose.yml`, `Dockerfile`.

## Architecture checks for this repo

| Check | Status |
|-------|--------|
| Layers separated | Yes |
| Dependency injection used | Yes |
| Docker support | Yes |
| Test project | Yes |

**When:** Read this file before you add a project or move code between layers.
**Why:** Each layer has one job. Wrong references make the code hard to change.
**How:** Keep references pointing inward (UI -> Services -> Domain). Do not reference UI from Domain.

---

## Reference (general rules)

The rules below apply to all repositories.


This file gives the standard architecture for apps in this account.
Each repository can change details. The repository README gives those details.

### Layers (Clean Architecture)

```mermaid
flowchart TB
  UI[Presentation: MAUI / Blazor / API endpoints] --> APP[Application: use cases, validation]
  APP --> DOM[Domain: entities, rules]
  INF[Infrastructure: database, files, crypto, external services] --> APP
  INF --> DOM
```

1. The Domain layer has no dependency on other layers.
2. The Application layer depends only on the Domain layer.
3. The Infrastructure layer implements the interfaces of the Application layer.
4. The Presentation layer calls the Application layer only.

### Modular monolith

1. Start as a modular monolith. Split into services only when you must.
2. Give each module its own folder, data, and public interface.
3. A module must not read the tables of another module.

### Request flow (API)

```mermaid
sequenceDiagram
  participant C as Client
  participant M as Middleware (rate limit, auth, bot check)
  participant E as Endpoint
  participant S as Application service
  participant R as Repository
  participant D as Database
  C->>M: HTTPS request
  M->>E: Allowed request
  E->>S: Validated command
  S->>R: Query or save
  R->>D: SQL (parameterized)
  D-->>R: Rows
  R-->>S: Entities
  S-->>E: Result
  E-->>C: JSON or ProblemDetails
```

### Scale (target: 10 million+ concurrent users)

| Concern | Solution |
|---------|----------|
| Traffic spread | Load balancer, stateless app servers |
| Read speed | Cache (memory + distributed), CDN for static files |
| Data size | Sharding with consistent hashing, read replicas |
| Peaks | Message queue, background workers |
| Abuse | Rate limiting, bot protection |
| Failures | Circuit breaker, retry with backoff, timeouts |
| Repeats | Idempotency keys |
| Visibility | Logs, metrics, traces (OpenTelemetry) |

NOTE: Use the CAP trade-off for each data store. Select consistency or availability for each feature.

### Storage

1. Use local encrypted storage by default.
2. Use Azure Blob Storage only as an optional switch.

### Deployment

1. Add a `Dockerfile` and a `compose.yaml`.
2. Use health checks.
3. Keep config in environment variables and encrypted settings.

### Decisions

Write an Architecture Decision Record (ADR) for each large decision.
Put ADRs in `docs/adr/`.

