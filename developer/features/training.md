# Feature: Training

This file gives the workflow for the Training feature.
The generator found this feature on branch `feature/full-studio` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Datasets → training jobs → approval → promoted model. Rules enforced here: a dataset must be privacy-reviewed by a privileged account other than its uploader; a trained model inherits the dataset's label; and promotion requires a second privileged account (two-person integrity) — the requester can never approve their own model.

Source: XML doc comment in `src/CustomLLMStudio.Infrastructure/Services/TrainingService.cs`.

## Files

| Role | File |
|------|------|
| Business logic | `src/CustomLLMStudio.Infrastructure/Services/TrainingService.cs` |
| Support code | `src/CustomLLMStudio.Domain/Training/TrainingJob.cs` |

## Key methods

| Class | Method |
|-------|--------|
| `TrainingService` | `TrainingJobSpec()` |
| `TrainingService` | `UploadDatasetAsync()` |
| `TrainingService` | `ReviewDatasetAsync()` |
| `TrainingService` | `CreateJobAsync()` |
| `TrainingService` | `DecideAsync()` |
| `TrainingService` | `ListJobsAsync()` |
| `TrainingService` | `ListDatasetsAsync()` |
| `TrainingService` | `EnqueueAsync()` |
| `TrainingService` | `ReadAllAsync()` |
| `TrainingService` | `RunJobAsync()` |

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
