# Feature: AgentChat

This file gives the workflow for the AgentChat feature.
The generator found this feature on branch `feature/full-studio` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Who is asking. Clearance comes from the authenticated account, never from the request body.

Source: XML doc comment in `src/CustomLLMStudio.Application/Chat/AgentChatService.cs`.

## Files

| Role | File |
|------|------|
| Screen / UI | `src/CustomLLMStudio.UI/Views/AgentChatView.xaml` |
| Screen / UI | `src/CustomLLMStudio.UI/Views/AgentChatView.xaml.cs` |
| Business logic | `src/CustomLLMStudio.Application/Chat/AgentChatService.cs` |

## Key methods

| Class | Method |
|-------|--------|
| `AgentChatService` | `CallerContext()` |
| `AgentChatService` | `ChatRequest()` |
| `AgentChatService` | `ToolCallRecord()` |
| `AgentChatService` | `ChatResult()` |
| `AgentChatService` | `ChatAsync()` |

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
