using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CustomLLMStudio.Application.Abstractions;
using CustomLLMStudio.Application.Chat;
using CustomLLMStudio.Infrastructure.Services;

namespace CustomLLMStudio.Api.Endpoints;

/// <summary>
/// Drop-in endpoints so existing tools can talk to Studio agents:
/// Ollama (/api/chat, /api/generate, /api/tags, /api/show, /api/embed, /api/embeddings, /api/ps, /api/version)
/// and OpenAI / LM Studio (/v1/models, /v1/chat/completions, /v1/completions, /v1/embeddings).
/// The "model" field names an AGENT (its slug). Every call goes through the governed pipeline:
/// answers are scope-checked and DLP-filtered before any byte is streamed, then streamed in chunks.
/// </summary>
public static class CompatEndpoints
{
    public const string Version = "0.9.0-clms";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapCompatEndpoints(this WebApplication app)
    {
        // ------------------------------------------------------------------ Ollama
        app.MapGet("/api/version", () => Results.Json(new { version = Version }));

        app.MapGet("/api/tags", async (HttpContext ctx, AgentAdminService agents) =>
        {
            var list = await agents.ListUsableAsync(ctx.Principal(), ctx.RequestAborted);
            return Results.Json(new
            {
                models = list.Select(a => new
                {
                    name = a.Agent.Slug + ":latest",
                    model = a.Agent.Slug + ":latest",
                    modified_at = (a.Agent.UpdatedUtc ?? a.Agent.CreatedUtc).ToString("O"),
                    size = a.Model.FileSizeBytes,
                    digest = string.IsNullOrEmpty(a.Model.Sha512) ? a.Version.Id : a.Model.Sha512[..64].ToLowerInvariant(),
                    details = new
                    {
                        format = a.Model.Format.ToString().ToLowerInvariant(),
                        family = a.Model.Runtime,
                        parameter_size = "",
                        quantization_level = "",
                        classification = a.Version.Ceiling.Marking,
                        scope = a.Version.ScopeMode.ToString()
                    }
                })
            });
        });

        app.MapGet("/api/ps", () => Results.Json(new { models = Array.Empty<object>() }));

        app.MapPost("/api/show", async (HttpContext ctx, AgentAdminService agents, JsonObject body) =>
        {
            var name = (string?)body["model"] ?? (string?)body["name"] ?? throw StudioException.BadRequest("model is required");
            var a = await agents.ResolveForChatAsync(ctx.Principal(), name, ctx.RequestAborted);
            return Results.Json(new
            {
                modelfile = $"# Studio agent {a.Agent.Slug} v{a.Version.VersionNo}",
                parameters = $"temperature {a.Version.Temperature}\nnum_predict {a.Version.MaxOutputTokens}",
                template = "",
                details = new { format = a.Model.Format.ToString().ToLowerInvariant(), family = a.Model.Runtime },
                model_info = new
                {
                    description = a.Agent.Description,
                    scope = a.Version.ScopeMode.ToString(),
                    classification = a.Version.Ceiling.Marking,
                    tools = a.Version.AllowedTools,
                    topics = a.Version.AllowedTopics
                }
            });
        });

        app.MapPost("/api/chat", async (HttpContext ctx, ChatGateway gateway, JsonObject body) =>
        {
            var model = Required(body, "model");
            var messages = ReadMessages(body["messages"]);
            var opts = body["options"] as JsonObject;
            var stream = (bool?)body["stream"] ?? true;
            var (result, agent) = await gateway.ChatAsync(ctx.Principal(), model, messages,
                (int?)opts?["num_predict"], (double?)opts?["temperature"], (int?)opts?["seed"], SessionId(ctx, body), ctx.RequestAborted);
            Stamp(ctx, result);
            var name = agent.Agent.Slug + ":latest";

            if (!stream)
                return Results.Json(OllamaFinal(name, result, new { role = "assistant", content = result.Text }));

            ctx.Response.ContentType = "application/x-ndjson";
            foreach (var piece in Chunks(result.Text))
                await WriteLine(ctx, new { model = name, created_at = DateTime.UtcNow.ToString("O"), message = new { role = "assistant", content = piece }, done = false });
            await WriteLine(ctx, OllamaFinal(name, result, new { role = "assistant", content = "" }));
            return Results.Empty;
        });

        app.MapPost("/api/generate", async (HttpContext ctx, ChatGateway gateway, JsonObject body) =>
        {
            var model = Required(body, "model");
            var prompt = (string?)body["prompt"] ?? "";
            var opts = body["options"] as JsonObject;
            var stream = (bool?)body["stream"] ?? true;
            if (string.IsNullOrWhiteSpace(prompt))   // Ollama clients send an empty prompt to "load" a model
                return Results.Json(new { model, created_at = DateTime.UtcNow.ToString("O"), response = "", done = true, done_reason = "load" });

            var (result, agent) = await gateway.ChatAsync(ctx.Principal(), model, new[] { new ChatTurn("user", prompt) },
                (int?)opts?["num_predict"], (double?)opts?["temperature"], (int?)opts?["seed"], SessionId(ctx, body), ctx.RequestAborted);
            Stamp(ctx, result);
            var name = agent.Agent.Slug + ":latest";
            if (!stream)
            {
                var final = OllamaFinal(name, result, null);
                final["response"] = result.Text;
                return Results.Json(final);
            }
            ctx.Response.ContentType = "application/x-ndjson";
            foreach (var piece in Chunks(result.Text))
                await WriteLine(ctx, new { model = name, created_at = DateTime.UtcNow.ToString("O"), response = piece, done = false });
            var end = OllamaFinal(name, result, null);
            end["response"] = "";
            await WriteLine(ctx, end);
            return Results.Empty;
        });

        app.MapPost("/api/embed", async (HttpContext ctx, IEmbeddingProvider embedder, JsonObject body) =>
        {
            _ = ctx.Principal();
            var inputs = body["input"] is JsonArray arr ? arr.Select(x => (string?)x ?? "").ToList() : new List<string> { (string?)body["input"] ?? "" };
            var vectors = new List<float[]>();
            foreach (var i in inputs) vectors.Add(await embedder.EmbedAsync(i, ctx.RequestAborted));
            return Results.Json(new { model = (string?)body["model"] ?? embedder.Name, embeddings = vectors });
        });

        app.MapPost("/api/embeddings", async (HttpContext ctx, IEmbeddingProvider embedder, JsonObject body) =>
        {
            _ = ctx.Principal();
            return Results.Json(new { embedding = await embedder.EmbedAsync((string?)body["prompt"] ?? "", ctx.RequestAborted) });
        });

        // ------------------------------------------------------------------ OpenAI / LM Studio
        app.MapGet("/v1/models", async (HttpContext ctx, AgentAdminService agents) =>
        {
            var list = await agents.ListUsableAsync(ctx.Principal(), ctx.RequestAborted);
            return Results.Json(new
            {
                @object = "list",
                data = list.Select(a => new { id = a.Agent.Slug, @object = "model", created = new DateTimeOffset(a.Agent.CreatedUtc).ToUnixTimeSeconds(), owned_by = "customllmstudio" })
            });
        });

        app.MapPost("/v1/chat/completions", async (HttpContext ctx, ChatGateway gateway, JsonObject body) =>
        {
            var model = Required(body, "model");
            var messages = ReadMessages(body["messages"]);
            var stream = (bool?)body["stream"] ?? false;
            var maxTokens = (int?)body["max_tokens"] ?? (int?)body["max_completion_tokens"];
            var (result, agent) = await gateway.ChatAsync(ctx.Principal(), model, messages, maxTokens,
                (double?)body["temperature"], (int?)body["seed"], SessionId(ctx, body), ctx.RequestAborted);
            Stamp(ctx, result);
            var id = "chatcmpl-" + Guid.NewGuid().ToString("N")[..24];
            var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var finish = result.Refused ? "content_filter" : "stop";

            if (!stream)
                return Results.Json(new
                {
                    id, @object = "chat.completion", created, model = agent.Agent.Slug,
                    choices = new[] { new { index = 0, message = new { role = "assistant", content = result.Text }, finish_reason = finish } },
                    usage = Usage(result),
                    clms = Meta(result)
                });

            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            await Sse(ctx, new { id, @object = "chat.completion.chunk", created, model = agent.Agent.Slug, choices = new[] { new { index = 0, delta = new { role = "assistant", content = "" }, finish_reason = (string?)null } } });
            foreach (var piece in Chunks(result.Text))
                await Sse(ctx, new { id, @object = "chat.completion.chunk", created, model = agent.Agent.Slug, choices = new[] { new { index = 0, delta = new { role = (string?)null, content = piece }, finish_reason = (string?)null } } });
            await Sse(ctx, new { id, @object = "chat.completion.chunk", created, model = agent.Agent.Slug, choices = new[] { new { index = 0, delta = new { role = (string?)null, content = (string?)null }, finish_reason = (string?)finish } }, clms = Meta(result) });
            await ctx.Response.WriteAsync("data: [DONE]\n\n", ctx.RequestAborted);
            return Results.Empty;
        });

        app.MapPost("/v1/completions", async (HttpContext ctx, ChatGateway gateway, JsonObject body) =>
        {
            var model = Required(body, "model");
            var prompt = body["prompt"] is JsonArray pa ? string.Join("\n", pa.Select(x => (string?)x)) : (string?)body["prompt"] ?? "";
            var (result, agent) = await gateway.ChatAsync(ctx.Principal(), model, new[] { new ChatTurn("user", prompt) },
                (int?)body["max_tokens"], (double?)body["temperature"], (int?)body["seed"], SessionId(ctx, body), ctx.RequestAborted);
            Stamp(ctx, result);
            return Results.Json(new
            {
                id = "cmpl-" + Guid.NewGuid().ToString("N")[..24], @object = "text_completion",
                created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), model = agent.Agent.Slug,
                choices = new[] { new { index = 0, text = result.Text, finish_reason = result.Refused ? "content_filter" : "stop" } },
                usage = Usage(result), clms = Meta(result)
            });
        });

        app.MapPost("/v1/embeddings", async (HttpContext ctx, IEmbeddingProvider embedder, JsonObject body) =>
        {
            _ = ctx.Principal();
            var inputs = body["input"] is JsonArray arr ? arr.Select(x => (string?)x ?? "").ToList() : new List<string> { (string?)body["input"] ?? "" };
            var data = new List<object>();
            for (var i = 0; i < inputs.Count; i++)
                data.Add(new { @object = "embedding", index = i, embedding = await embedder.EmbedAsync(inputs[i], ctx.RequestAborted) });
            return Results.Json(new { @object = "list", data, model = embedder.Name, usage = new { prompt_tokens = 0, total_tokens = 0 } });
        });

        // ------------------------------------------------------------------ Anthropic Messages API
        app.MapPost("/v1/messages", async (HttpContext ctx, ChatGateway gateway, JsonObject body) =>
        {
            var model = Required(body, "model");
            var messages = ReadMessages(body["messages"]);
            var maxTokens = (int?)body["max_tokens"];
            var temperature = (double?)body["temperature"];
            var stream = (bool?)body["stream"] ?? false;

            var (result, agent) = await gateway.ChatAsync(ctx.Principal(), model, messages,
                maxTokens, temperature, null, SessionId(ctx, body), ctx.RequestAborted);
            Stamp(ctx, result);

            var msgId = "msg_" + Guid.NewGuid().ToString("N")[..24];
            if (!stream)
            {
                return Results.Json(new
                {
                    id = msgId,
                    type = "message",
                    role = "assistant",
                    model = agent.Agent.Slug,
                    content = new[] { new { type = "text", text = result.Text } },
                    stop_reason = result.Refused ? "max_tokens" : "end_turn",
                    stop_sequence = (string?)null,
                    usage = new
                    {
                        input_tokens = result.PromptChars / 4,
                        output_tokens = result.Text.Length / 4
                    },
                    clms = Meta(result)
                });
            }

            ctx.Response.ContentType = "text/event-stream";
            await ctx.Response.WriteAsync($"event: message_start\ndata: {JsonSerializer.Serialize(new { type = "message_start", message = new { id = msgId, type = "message", role = "assistant", model = agent.Agent.Slug, content = Array.Empty<object>(), stop_reason = (string?)null, stop_sequence = (string?)null, usage = new { input_tokens = result.PromptChars / 4, output_tokens = 0 } } }, Json)}\n\n", ctx.RequestAborted);
            await ctx.Response.WriteAsync($"event: content_block_start\ndata: {JsonSerializer.Serialize(new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } }, Json)}\n\n", ctx.RequestAborted);

            foreach (var piece in Chunks(result.Text))
            {
                await ctx.Response.WriteAsync($"event: content_block_delta\ndata: {JsonSerializer.Serialize(new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = piece } }, Json)}\n\n", ctx.RequestAborted);
                await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
            }

            await ctx.Response.WriteAsync($"event: content_block_stop\ndata: {JsonSerializer.Serialize(new { type = "content_block_stop", index = 0 }, Json)}\n\n", ctx.RequestAborted);
            await ctx.Response.WriteAsync($"event: message_delta\ndata: {JsonSerializer.Serialize(new { type = "message_delta", delta = new { stop_reason = result.Refused ? "max_tokens" : "end_turn", stop_sequence = (string?)null }, usage = new { output_tokens = result.Text.Length / 4 } }, Json)}\n\n", ctx.RequestAborted);
            await ctx.Response.WriteAsync("event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n", ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
            return Results.Empty;
        });
    }

    // ------------------------------------------------------------------ helpers

    private static string Required(JsonObject body, string name)
        => (string?)body[name] is { Length: > 0 } v ? v : throw StudioException.BadRequest($"'{name}' is required");

    private static string? SessionId(HttpContext ctx, JsonObject body)
        => (string?)body["session_id"] ?? ctx.Request.Headers["X-Session-Id"].FirstOrDefault();

    internal static List<ChatTurn> ReadMessages(JsonNode? node)
    {
        if (node is not JsonArray arr || arr.Count == 0) throw StudioException.BadRequest("'messages' must be a non-empty array");
        var list = new List<ChatTurn>();
        foreach (var m in arr.OfType<JsonObject>())
        {
            var role = ((string?)m["role"] ?? "user").ToLowerInvariant();
            string content = m["content"] switch
            {
                JsonValue v => (string?)v ?? "",
                // OpenAI content parts: keep text parts only
                JsonArray parts => string.Join("\n", parts.OfType<JsonObject>().Where(p => (string?)p["type"] == "text").Select(p => (string?)p["text"])),
                _ => ""
            };
            list.Add(new ChatTurn(role, content));
        }
        return list;
    }

    /// <summary>Word-boundary chunks so streaming clients render progressively.</summary>
    internal static IEnumerable<string> Chunks(string text)
        => Regex.Matches(text, @"\S+\s*|\s+").Select(m => m.Value);

    private static async Task WriteLine(HttpContext ctx, object payload)
    {
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(payload, Json) + "\n", ctx.RequestAborted);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
    }

    private static async Task Sse(HttpContext ctx, object payload)
    {
        await ctx.Response.WriteAsync("data: " + JsonSerializer.Serialize(payload, Json) + "\n\n", ctx.RequestAborted);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
    }

    private static Dictionary<string, object?> OllamaFinal(string model, ChatResult r, object? message)
    {
        var d = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["created_at"] = DateTime.UtcNow.ToString("O"),
            ["done"] = true,
            ["done_reason"] = r.Refused ? "refused" : "stop",
            ["total_duration"] = (long)(r.Duration.TotalMilliseconds * 1_000_000),
            ["prompt_eval_count"] = r.PromptChars / 4,
            ["eval_count"] = r.Text.Length / 4,
            ["clms"] = Meta(r)
        };
        if (message is not null) d["message"] = message;
        return d;
    }

    private static object Usage(ChatResult r)
        => new { prompt_tokens = r.PromptChars / 4, completion_tokens = r.Text.Length / 4, total_tokens = (r.PromptChars + r.Text.Length) / 4 };

    /// <summary>Studio extension block: refusal state, classification and citations.</summary>
    internal static object Meta(ChatResult r) => new
    {
        refused = r.Refused,
        refusal_reason = r.Refused ? "outside approved scope" : null,   // detailed reason is in the audit log, not leaked to callers
        classification = r.OutputLabel.Marking,
        grounding = r.Grounding,
        citations = r.Evidence.Select((e, i) => new { n = i + 1, source = e.SourceUri, score = Math.Round(e.Score, 3), label = e.Label.Marking }),
        tools = r.ToolCalls.Select(t => new { t.Tool, t.Success })
    };

    private static void Stamp(HttpContext ctx, ChatResult r)
    {
        ctx.Response.Headers["X-Classification"] = r.OutputLabel.Marking;
        ctx.Response.Headers["X-Clms-Refused"] = r.Refused ? "true" : "false";
    }
}
