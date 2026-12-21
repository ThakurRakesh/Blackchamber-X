# Feature: CodeGraph

This file gives the workflow for the CodeGraph feature.
The generator found this feature on branch `feature/full-studio` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Lightweight multi-language parser for C#, TypeScript, JavaScript, Python, and Go files. Extracts symbol definitions, signatures, line numbers, and call references. Ported from codebase-memory-mcp concepts with pure C# regex & lexical scanning.

Source: XML doc comment in `src/CustomLLMStudio.Infrastructure/Knowledge/CodeGraphService.cs`.

## Files

| Role | File |
|------|------|
| Screen / UI | `src/CustomLLMStudio.UI/Views/CodeGraphView.xaml` |
| Screen / UI | `src/CustomLLMStudio.UI/Views/CodeGraphView.xaml.cs` |
| Business logic | `src/CustomLLMStudio.Infrastructure/Knowledge/CodeGraphService.cs` |
| Support code | `src/CustomLLMStudio.Domain/Knowledge/CodeGraph.cs` |

## Key methods

| Class | Method |
|-------|--------|
| `CodeGraphService` | `DetectLanguage()` |
| `CodeGraphService` | `IndexWorkspaceAsync()` |
| `CodeGraphService` | `SearchSymbolsAsync()` |
| `CodeGraphService` | `GetCallersAsync()` |
| `CodeGraphService` | `GetFileOutlineAsync()` |

## Workflow

1. The user opens the screen and does an action.
2. The app shows a loader.
3. The service applies the business rules.
4. The result goes back to the caller.
5. The app removes the loader.
6. The screen shows the result or a clear error message.

```mermaid
flowchart LR
  U[User] --> UI[Screen / UI] --> Logic[Business logic] --> Other[Support code]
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
