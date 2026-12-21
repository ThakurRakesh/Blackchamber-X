# Feature: TestingGround

This file gives the workflow for the TestingGround feature.
The generator found this feature on branch `blackchamber-x` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Sends the prompt to the real agent and shows what the guardrails decided.

Source: XML doc comment in `src/BlackchamberX.UI/Views/TestingGroundView.xaml.cs`.

## Files

| Role | File |
|------|------|
| Tests | `src/BlackchamberX.UI/Views/TestingGroundView.xaml` |
| Tests | `src/BlackchamberX.UI/Views/TestingGroundView.xaml.cs` |

## Workflow

1. The result goes back to the caller.

```mermaid
flowchart LR
  C[Caller]
```

## Change this feature

1. Read the files in the Files table.
2. Write a failing test for the new behavior.
3. Change the code. Keep the change small.
4. Run all tests.
5. Start the app and do the workflow above by hand.
6. Update this file, the README, and the `docs/` change log.

## Tests

- `src/BlackchamberX.UI/Views/TestingGroundView.xaml`
- `src/BlackchamberX.UI/Views/TestingGroundView.xaml.cs`

## Checklist

1. The feature does not crash on bad input.
2. Each screen has a Back button and a Home button.
3. A loader shows while a process runs.
4. Sensitive data is encrypted.
5. Tests pass.
