# Feature: Inbox

This file gives the workflow for the Inbox feature.
The generator found this feature on branch `feature/full-studio` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Conversation session and inbox management for customer-facing chat widgets and agents. Re-implemented with attribution to the Chatwoot inbox architecture.

Source: XML doc comment in `src/CustomLLMStudio.Infrastructure/Services/InboxService.cs`.

## Files

| Role | File |
|------|------|
| Screen / UI | `src/CustomLLMStudio.UI/Views/InboxView.xaml` |
| Screen / UI | `src/CustomLLMStudio.UI/Views/InboxView.xaml.cs` |
| Business logic | `src/CustomLLMStudio.Infrastructure/Services/InboxService.cs` |

## Key methods

| Class | Method |
|-------|--------|
| `InboxService` | `CreateInboxSessionDto()` |
| `InboxService` | `PostInboxMessageDto()` |
| `InboxService` | `CreateSessionAsync()` |
| `InboxService` | `ListSessionsAsync()` |
| `InboxService` | `ResolveSessionAsync()` |

## Workflow

1. The user opens the screen and does an action.
2. The app shows a loader.
3. The service applies the business rules.
4. The result goes back to the caller.
5. The app removes the loader.
6. The screen shows the result or a clear error message.

```mermaid
flowchart LR
  U[User] --> UI[Screen / UI] --> Logic[Business logic]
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
