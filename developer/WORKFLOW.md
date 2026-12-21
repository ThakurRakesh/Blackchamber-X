# Development Workflow

This file gives the procedure to make a change from start to release.

## 1. Before you write code

1. Read `developer/ARCHITECTURE.md`.
2. Read the feature file in `developer/features/` for the area you change.
3. Write the goal of the change in one sentence.
4. Ask questions until each decision is clear: users, empty states, mobile, tests.
5. Write the acceptance criteria as a list.

## 2. Make a branch

1. Pull the latest default branch.
2. Make a branch with the name `feature/<short-name>` or `fix/<short-name>`.
3. Make one branch for one change.

## 3. Write the code

1. Write a failing test first.
2. Write the minimum code that makes the test pass.
3. Refactor the code. Keep the tests green.
4. Change only the files that the task needs.
5. Do not remove code or comments that you do not understand.
6. Follow `developer/CODING-STANDARDS.md`.

## 4. Check the change

1. Build the solution. Remove all new warnings.
2. Run all tests, including the startup crash tests.
3. Start the app. Make sure it opens without errors.
4. Check the UI on phone, tablet, desktop, and large (up to 8K) screens.
5. Make sure each screen has a Back button and a Home button.
6. Make sure each clickable item shows the hand cursor.
7. Make sure a loader shows while a process runs.
8. Do the checks in `developer/SECURITY.md`.

## 5. Commit

1. Write the commit message in the imperative: "Add export to PDF".
2. Keep the first line to a maximum of 72 characters.
3. Add an entry to the `docs/` change log. Include the code change, a diagram, the impact, and the solution.
4. Update the README and the feature file in `developer/features/`.

## 6. Review and merge

1. Open a pull request.
2. Give the goal, the changes, the test results, and screenshots.
3. Fix all review comments.
4. Merge only when the build and all tests pass.

## 7. Release

1. Increase the version number.
2. Sign the binaries (Authenticode or APK signing).
3. Run the integrity check on the release build.
4. Publish the release notes.

WARNING: Do not commit secrets, keys, or plain-text passwords. Encrypt config secrets with the `enc:` prefix.

## Flow diagram

```mermaid
flowchart LR
  A[Goal and questions] --> B[Branch]
  B --> C[Failing test]
  C --> D[Code]
  D --> E[Refactor]
  E --> F[Build and test]
  F -->|fail| D
  F -->|pass| G[Docs and change log]
  G --> H[Pull request]
  H --> I[Merge]
  I --> J[Sign and release]
```
