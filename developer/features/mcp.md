# Feature: Mcp

This file gives the workflow for the Mcp feature.
The generator found this feature on branch `feature/full-studio` on 2026-12-21.
Update this file when you change the feature.

## Purpose

Model Context Protocol (MCP) streamable HTTP endpoint at /mcp. Implements standard JSON-RPC 2.0 for tools/list and tools/call. Allows Claude Desktop, Claude Code, and other MCP clients to query agents, search knowledge, explore code symbols, and inspect usage. Every call is authenticated and governed by the caller's security clearance.

Source: XML doc comment in `src/CustomLLMStudio.Api/Endpoints/McpEndpoints.cs`.

## Files

| Role | File |
|------|------|
| API endpoint | `src/CustomLLMStudio.Api/Endpoints/McpEndpoints.cs` |

## Entry points

| File | Route or method |
|------|-----------------|
| `src/CustomLLMStudio.Api/Endpoints/McpEndpoints.cs` | `Post /mcp` |

## Key methods

| Class | Method |
|-------|--------|
| `McpEndpoints` | `MapMcpEndpoints()` |

## Workflow

1. The API endpoint receives the request. Middleware applies rate limiting and authorization.
2. The result goes back to the caller.

```mermaid
flowchart LR
  C[Caller] --> API[API endpoint]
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
