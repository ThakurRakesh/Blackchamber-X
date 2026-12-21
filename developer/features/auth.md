# Feature: Auth

This file gives the workflow for the Auth feature.
The generator found this feature on branch `feature/full-studio` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Thrown for expected, user-facing failures; the API maps it to a status code.

Source: XML doc comment in `src/CustomLLMStudio.Infrastructure/Services/AuthService.cs`.

## Files

| Role | File |
|------|------|
| Business logic | `src/CustomLLMStudio.Infrastructure/Services/AuthService.cs` |
| Support code | `src/CustomLLMStudio.Api/Endpoints/Auth.cs` |

## Key methods

| Class | Method |
|-------|--------|
| `AuthService` | `StudioException()` |
| `AuthService` | `Forbidden()` |
| `AuthService` | `NotFound()` |
| `AuthService` | `BadRequest()` |
| `AuthService` | `Unauthorized()` |
| `AuthService` | `StudioPrincipal()` |
| `AuthService` | `CreateAccountRequest()` |
| `AuthService` | `Sha384()` |
| `AuthService` | `LogoutAsync()` |
| `AuthService` | `AuthenticateAsync()` |
| `AuthService` | `RevokeApiKeyAsync()` |
| `AuthService` | `CreateAccountAsync()` |
| `AuthService` | `ValidatePassword()` |
| `AuthService` | `BootstrapAsync()` |

## Workflow

1. The service applies the business rules.
2. The result goes back to the caller.

```mermaid
flowchart LR
  C[Caller] --> Logic[Business logic] --> Other[Support code]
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
