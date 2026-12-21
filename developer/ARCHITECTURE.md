# Architecture

This file gives the standard architecture for apps in this account.
Each repository can change details. The repository README gives those details.

## Layers (Clean Architecture)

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

## Modular monolith

1. Start as a modular monolith. Split into services only when you must.
2. Give each module its own folder, data, and public interface.
3. A module must not read the tables of another module.

## Request flow (API)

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

## Scale (target: 10 million+ concurrent users)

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

## Storage

1. Use local encrypted storage by default.
2. Use Azure Blob Storage only as an optional switch.

## Deployment

1. Add a `Dockerfile` and a `compose.yaml`.
2. Use health checks.
3. Keep config in environment variables and encrypted settings.

## Decisions

Write an Architecture Decision Record (ADR) for each large decision.
Put ADRs in `docs/adr/`.
