# Feature: WorkspaceTools

This file gives the workflow for the WorkspaceTools feature.
The generator found this feature on branch `feature/full-studio` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Hard token ceiling for any single tool response (leantoken-style explicit budgets).

Source: XML doc comment in `src/CustomLLMStudio.Infrastructure/Tools/WorkspaceTools.cs`.

## Files

| Role | File |
|------|------|
| Support code | `src/CustomLLMStudio.Infrastructure/Tools/WorkspaceTools.cs` |

## Workflow

1. The result goes back to the caller.

```mermaid
flowchart LR
  C[Caller] --> Other[Support code]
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
