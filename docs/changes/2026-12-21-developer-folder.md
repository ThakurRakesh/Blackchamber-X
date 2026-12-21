# 2026-12-21: Add developer folder

## Change

Added the `developer/` folder. It has workflow, coding standards, OOP, SOLID, DSA,
memory management, security, design patterns, architecture, and AI-model (.NET) files.
It also has 26 feature workflow files in `developer/features/`.

```mermaid
flowchart LR
  R[README] --> D[developer/README.md]
  D --> S[Standards files]
  D --> F[features/*.md]
```

## Impact

Documentation only. No code changed. No build or runtime impact.

## Solution

Developers read one folder for all rules and feature workflows.
All files use ASD-STE100 Simplified Technical English.
