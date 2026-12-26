using System.Text.Json;
using System.Text.Json.Nodes;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Application.Chat;
using BlackchamberX.Domain.Agents;
using BlackchamberX.Domain.Security;
using BlackchamberX.Infrastructure.Knowledge;
using BlackchamberX.Infrastructure.Persistence;
using BlackchamberX.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Api.Endpoints;

/// <summary>
/// Model Context Protocol (MCP) streamable HTTP endpoint at /mcp.
/// Implements standard JSON-RPC 2.0 for tools/list and tools/call.
/// Allows Claude Desktop, Claude Code, and other MCP clients to query agents,
/// search knowledge, explore code symbols, and inspect usage.
/// Every call is authenticated and governed by the caller's security clearance.
/// </summary>
public static class McpEndpoints
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    /// <summary>Maps the Model Context Protocol endpoint.</summary>
    /// <remarks>How it works: Handles JSON-RPC initialize, tools/list and tools/call on POST /mcp. Purpose: Lets Claude Desktop and Claude Code use Studio agents and tools.</remarks>
    public static void MapMcpEndpoints(this WebApplication app)
    {
        app.MapPost("/mcp", async (
            HttpContext ctx,
            AgentAdminService agents,
            ChatGateway gateway,
            IVectorStore vectors,
            CodebaseMemoryService codeService,
            StudioDbContext db,
            JsonObject body) =>
        {
            var caller = ctx.Principal();
            var id = body["id"];
            var method = (string?)body["method"] ?? "";
            var @params = body["params"] as JsonObject ?? new JsonObject();

            try
            {
                object result = method switch
                {
                    "initialize" => new
                    {
                        protocolVersion = "2024-11-05",
                        capabilities = new { tools = new { listChanged = false } },
                        serverInfo = new { name = "blackchamber-x", version = "1.0.0" }
                    },
                    "notifications/initialized" => new { },
                    "ping" => new { },
                    "tools/list" => new
                    {
                        tools = new object[]
                        {
                            new
                            {
                                name = "list_agents",
                                description = "Lists agents accessible under your security clearance.",
                                inputSchema = new { type = "object", properties = new { } }
                            },
                            new
                            {
                                name = "ask_agent",
                                description = "Queries an agent with mandatory security governance, topic gating, and evidence checking.",
                                inputSchema = new
                                {
                                    type = "object",
                                    properties = new
                                    {
                                        agent = new { type = "string", description = "Slug or name of the agent" },
                                        message = new { type = "string", description = "The question or instruction for the agent" }
                                    },
                                    required = new[] { "agent", "message" }
                                }
                            },
                            new
                            {
                                name = "search_knowledge",
                                description = "Performs hybrid BM25 + vector search over authorized knowledge collections.",
                                inputSchema = new
                                {
                                    type = "object",
                                    properties = new
                                    {
                                        collection = new { type = "string", description = "Collection name or ID" },
                                        query = new { type = "string", description = "Search query" },
                                        top_k = new { type = "integer", description = "Number of chunks (default 5)", @default = 5 }
                                    },
                                    required = new[] { "collection", "query" }
                                }
                            },
                            new
                            {
                                name = "code_search",
                                description = "Searches indexed code symbols and definitions across authorized workspaces.",
                                inputSchema = new
                                {
                                    type = "object",
                                    properties = new
                                    {
                                        query = new { type = "string", description = "Symbol or function name to search" }
                                    },
                                    required = new[] { "query" }
                                }
                            },
                            new
                            {
                                name = "code_symbols",
                                description = "Lists symbols and declarations defined in a source file.",
                                inputSchema = new
                                {
                                    type = "object",
                                    properties = new
                                    {
                                        path = new { type = "string", description = "Workspace-relative file path" }
                                    },
                                    required = new[] { "path" }
                                }
                            },
                            new
                            {
                                name = "get_usage",
                                description = "Retrieves token usage accounting and inference statistics.",
                                inputSchema = new
                                {
                                    type = "object",
                                    properties = new
                                    {
                                        agent = new { type = "string", description = "Optional agent slug filter" }
                                    }
                                }
                            }
                        }
                    },
                    "tools/call" => await ExecuteToolCallAsync(caller, @params, agents, gateway, vectors, codeService, db, ctx.RequestAborted),
                    _ => throw new InvalidOperationException($"Method '{method}' not found")
                };

                return Results.Json(new
                {
                    jsonrpc = "2.0",
                    id = id,
                    result = result
                });
            }
            catch (Exception ex)
            {
                return Results.Json(new
                {
                    jsonrpc = "2.0",
                    id = id,
                    error = new
                    {
                        code = -32603,
                        message = ex.Message
                    }
                });
            }
        });
    }

    /// <summary>Runs one MCP tool call for the caller.</summary>
    /// <remarks>How it works: Dispatches by tool name to agent chat, knowledge search and other built-in tools, with the caller's clearance. Purpose: Keeps MCP access inside the same security rules as the console.</remarks>
    private static async Task<object> ExecuteToolCallAsync(
        StudioPrincipal caller,
        JsonObject @params,
        AgentAdminService agents,
        ChatGateway gateway,
        IVectorStore vectors,
        CodebaseMemoryService codeService,
        StudioDbContext db,
        CancellationToken ct)
    {
        var name = (string?)@params["name"] ?? throw new ArgumentException("Tool name is required");
        var args = @params["arguments"] as JsonObject ?? new JsonObject();

        switch (name)
        {
            case "list_agents":
            {
                var list = await agents.ListUsableAsync(caller, ct);
                var formatted = list.Select(a => new
                {
                    name = a.Agent.Name,
                    slug = a.Agent.Slug,
                    description = a.Agent.Description,
                    ceiling = a.Version.Ceiling.Marking,
                    scope = a.Version.ScopeMode.ToString(),
                    runtime = a.Model.Runtime
                });
                return SuccessText(JsonSerializer.Serialize(formatted, JsonOpts));
            }

            case "ask_agent":
            {
                var agent = (string?)args["agent"] ?? throw new ArgumentException("agent is required");
                var message = (string?)args["message"] ?? throw new ArgumentException("message is required");
                var (res, info) = await gateway.ChatAsync(caller, agent, new[] { new ChatTurn("user", message) }, null, null, null, null, ct);

                var citations = string.Join("\n", res.Evidence.Select((e, i) => $"[{i + 1}] {e.SourceUri} ({e.Label.Marking}): {e.Text}"));
                var output = $"[{info.Agent.Name} - {res.OutputLabel.Marking}]\n{res.Text}";
                if (res.Refused) output += "\n\n(Agent refused to answer: out of approved scope or insufficient evidence)";
                if (!string.IsNullOrEmpty(citations)) output += $"\n\nCitations:\n{citations}";

                return SuccessText(output);
            }

            case "search_knowledge":
            {
                var colName = (string?)args["collection"] ?? throw new ArgumentException("collection is required");
                var query = (string?)args["query"] ?? throw new ArgumentException("query is required");
                var topK = (int?)args["top_k"] ?? 5;

                var col = await db.Collections.AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Name == colName || c.Id == colName, ct)
                    ?? throw new ArgumentException($"Collection '{colName}' not found");

                if (!MandatoryAccess.CanRead(caller.Clearance, col.Label))
                {
                    return ErrorText($"Access denied: clearance {caller.Clearance.Marking} cannot read collection {col.Label.Marking}");
                }

                var hits = await vectors.SearchAsync(new RetrievalQuery(
                    col.Id, query, Infrastructure.Runtime.HashingEmbedder.Embed(query), topK, caller.Clearance, RetrievalMode.Hybrid), ct);

                var formattedHits = hits.Select((h, i) => $"[{i + 1}] Score: {h.Score:F3} | {h.Label.Marking} | {h.SourceUri}\n{h.Text}");
                return SuccessText(string.Join("\n\n", formattedHits));
            }

            case "code_search":
            {
                var query = (string?)args["query"] ?? "";
                var syms = await codeService.SearchSymbolsAsync(query, caller.Clearance, null, ct);
                if (syms.Count == 0) return SuccessText($"No code symbols found matching '{query}'.");
                var formatted = syms.Select(s => $"- {s.Kind} {s.Name} ({s.Language}) in {s.WorkspaceName}:{s.RelativePath}#L{s.StartLine}");
                return SuccessText(string.Join("\n", formatted));
            }

            case "code_symbols":
            {
                var path = (string?)args["path"] ?? "";
                var syms = await codeService.GetFileOutlineAsync(path, caller.Clearance, null, ct);
                if (syms.Count == 0) return SuccessText($"No symbol outline found for '{path}'.");
                var formatted = syms.Select(s => $"- {s.Kind} {s.Name} (line {s.StartLine}): {s.Signature}");
                return SuccessText(string.Join("\n", formatted));
            }

            case "get_usage":
            {
                var agentFilter = (string?)args["agent"];
                var query = db.InferenceRecords.AsNoTracking();
                if (!string.IsNullOrEmpty(agentFilter)) query = query.Where(r => r.AgentId == agentFilter);
                var records = await query.OrderByDescending(r => r.CreatedUtc).Take(50).ToListAsync(ct);

                var totalPrompt = records.Sum(r => r.PromptTokens);
                var totalCompletion = records.Sum(r => r.CompletionTokens);
                var refusedCount = records.Count(r => r.Refused);

                var summary = new
                {
                    totalCalls = records.Count,
                    totalPromptTokens = totalPrompt,
                    totalCompletionTokens = totalCompletion,
                    refusals = refusedCount,
                    recent = records.Take(10).Select(r => new
                    {
                        agent = r.AgentId,
                        durationMs = r.DurationMs,
                        refused = r.Refused,
                        label = r.OutputLabel
                    })
                };
                return SuccessText(JsonSerializer.Serialize(summary, JsonOpts));
            }

            default:
                return ErrorText($"Unknown tool: {name}");
        }
    }

    /// <summary>Builds an MCP text result.</summary>
    /// <remarks>How it works: Wraps the text in the MCP content array. Purpose: Common shape for successful tool calls.</remarks>
    private static object SuccessText(string text) => new
    {
        content = new[] { new { type = "text", text } },
        isError = false
    };

    /// <summary>Builds an MCP error result.</summary>
    /// <remarks>How it works: Wraps the message and sets isError. Purpose: Common shape for failed tool calls.</remarks>
    private static object ErrorText(string message) => new
    {
        content = new[] { new { type = "text", text = message } },
        isError = true
    };
}
