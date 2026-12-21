# Feature: Audit

This file gives the workflow for the Audit feature.
The generator found this feature on branch `feature/full-studio` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Append-only security/operational event. Never contains secrets. Events form a hash chain: Hash = SHA-384(PrevHash || canonical(event)), so deletion, insertion or edits anywhere in the log are detectable by re-walking the chain.

Source: XML doc comment in `src/CustomLLMStudio.Domain/Audit/AuditEvent.cs`.

## Files

| Role | File |
|------|------|
| Screen / UI | `src/CustomLLMStudio.UI/Views/AuditView.xaml` |
| Screen / UI | `src/CustomLLMStudio.UI/Views/AuditView.xaml.cs` |
| Support code | `src/CustomLLMStudio.Domain/Audit/AuditEvent.cs` |
| Support code | `src/CustomLLMStudio.Infrastructure/Audit/EfAuditSink.cs` |

## Workflow

1. The user opens the screen and does an action.
2. The app shows a loader.
3. The result goes back to the caller.
4. The app removes the loader.
5. The screen shows the result or a clear error message.

```mermaid
flowchart LR
  U[User] --> UI[Screen / UI] --> Other[Support code]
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
