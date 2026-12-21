# Feature: Memory

This file gives the workflow for the Memory feature.
The generator found this feature on branch `feature/full-studio` on 2026-12-21.
Update this file when you change the feature.

## Purpose

A persistent memory item for an agent (mem0-style): durable facts, conversation summaries and curated training examples, each embedded for recall. Scoped per agent AND per account, and labelled with the highest classification of the material it was derived from (no write-down).

Source: XML doc comment in `src/CustomLLMStudio.Domain/Memory/MemoryRecord.cs`.

## Files

| Role | File |
|------|------|
| Business logic | `src/CustomLLMStudio.Application/Memory/MemoryManager.cs` |
| Data access / storage | `src/CustomLLMStudio.Infrastructure/Memory/SqliteMemoryStore.cs` |
| Support code | `src/CustomLLMStudio.Domain/Memory/MemoryRecord.cs` |

## Key methods

| Class | Method |
|-------|--------|
| `MemoryManager` | `MemoryDecision()` |
| `MemoryManager` | `ExtractFacts()` |
| `MemoryManager` | `Decide()` |
| `MemoryManager` | `ProcessTurnAsync()` |
| `MemoryManager` | `RecallAsync()` |
| `SqliteMemoryStore` | `AddAsync()` |
| `SqliteMemoryStore` | `UpdateAsync()` |
| `SqliteMemoryStore` | `DeleteAsync()` |
| `SqliteMemoryStore` | `SearchAsync()` |

## Workflow

1. The service applies the business rules.
2. The repository reads or writes the data. Sensitive data uses AES-256-GCM.
3. The result goes back to the caller.

```mermaid
flowchart LR
  C[Caller] --> Logic[Business logic] --> Data[Data access / storage] --> Other[Support code]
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
