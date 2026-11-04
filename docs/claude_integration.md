# Claude Desktop & Claude Code Integration

Custom LLM Studio integrates with Anthropic Claude Desktop and Claude Code using the **Model Context Protocol (MCP)** and the Anthropic Messages API.

---

## 1. Overview

With this integration:
- **Claude Desktop** and **Claude Code** can access your private, governed Studio agents, knowledge collections, and code graphs.
- Every tool invocation via MCP is authenticated with your Studio API key and constrained by the key's security clearance (`Unclassified`, `Confidential`, `Secret`, `TopSecret`).
- Scope enforcement guarantees Claude cannot exfiltrate unapproved knowledge or call forbidden tools.
- All MCP interactions are recorded in the studio's tamper-evident audit log.

```text
Claude Desktop / Claude Code
          │
          │ JSON-RPC 2.0 (stdio or HTTP)
          ▼
   clms CLI (mcp)  /  Studio /mcp
          │
          ▼
    [Auth Check] (API Key & Clearance)
          │
          ▼
    [Scope & DLP Enforcement]
          │
          ▼
  Studio Agents & Knowledge Store
```

---

## 2. Tools Exposed to Claude

| Tool | Parameters | Description |
| :--- | :--- | :--- |
| `list_agents` | `{}` | Lists all published agents within your clearance. |
| `ask_agent` | `agent`, `message` | Queries a scope-locked agent. Returns citations, grounding, and clearance. |
| `search_knowledge` | `collection`, `query`, `top_k` | Runs hybrid BM25 + vector search over approved knowledge collections. |
| `code_search` | `query` | Searches indexed symbols and code graphs. |
| `code_symbols` | `path` | Analyzes code structure, outline, and references. |
| `get_usage` | `agent` (optional) | Inspects token accounting and audit metrics. |

---

## 3. Claude Desktop Configuration

Edit your Claude Desktop configuration file:
- **Windows:** `%APPDATA%\Claude\claude_desktop_config.json`
- **macOS:** `~/Library/Application Support/Claude/claude_desktop_config.json`

Add the `custom-llm-studio` server entry:

```json
{
  "mcpServers": {
    "custom-llm-studio": {
      "command": "dotnet",
      "args": [
        "run",
        "--project",
        "D:\\Official\\CustomAIAgentPlateform\\src\\CustomLLMStudio.Cli",
        "--",
        "mcp",
        "--url",
        "http://127.0.0.1:5000",
        "--key",
        "clms_YOUR_API_KEY_HERE"
      ]
    }
  }
}
```

Restart Claude Desktop. You will see the hammer/tools icon indicating that `list_agents`, `ask_agent`, `search_knowledge`, `code_search`, `code_symbols`, and `get_usage` are available.

---

## 4. Claude Code Configuration

To use Custom LLM Studio tools with Claude Code in your terminal:

```bash
# Add the MCP server to Claude Code
claude mcp add custom-llm-studio dotnet -- run --project D:\Official\CustomAIAgentPlateform\src\CustomLLMStudio.Cli -- mcp --key clms_YOUR_API_KEY_HERE

# Verify connected MCP servers
claude mcp list
```

---

## 5. Using Anthropic Claude as an Agent Model Runtime

In environments where remote cloud inference is authorized (non-air-gapped), you can use Claude as the base model runtime for **Unclassified** agents:

1. Allow-list `api.anthropic.com` in `appsettings.json`:
   ```json
   {
     "Studio": {
       "Egress": {
         "AirGapped": false,
         "AllowedHosts": ["api.anthropic.com"]
       },
       "Anthropic": {
         "ApiKey": "enc:YOUR_ENCRYPTED_API_KEY",
         "DefaultModel": "claude-3-5-sonnet-20241022"
       }
     }
   }
   ```
2. When creating an agent, select the `anthropic` runtime.
3. **Defense Guardrail:** If an administrator or user attempts to assign the `anthropic` runtime to a classified agent (`Restricted`, `Confidential`, `Secret`, or `TopSecret`), the studio strictly refuses generation to prevent classified data spill into public cloud APIs.
