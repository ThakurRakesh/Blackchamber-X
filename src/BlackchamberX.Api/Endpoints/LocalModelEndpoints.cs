using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlackchamberX.Infrastructure.Browser;
using BlackchamberX.Infrastructure.LocalModels;
using BlackchamberX.Infrastructure.Services;

namespace BlackchamberX.Api.Endpoints;

public sealed record LocalLoadDto(int? Context, int? Threads, double? KeepAliveMinutes);
public sealed record LocalPullDto(string Source, string? Name);
public sealed record LocalCopyDto(string To);
public sealed record LocalQuantizeDto(string Target, string? To);
public sealed record LocalCreateDto(string Name, string Modelfile);
public sealed record CompressDto(string? Query, string Context, int? Budget);
public sealed record ReadableSearchDto(string Query, List<SearchDocument> Documents, int? K, int? SnippetChars);
public sealed record BrowserRunDto(string Suite, string? Name, string? Model);
public sealed record PlaygroundDto(string Model, List<LocalChatMessage> Messages, JsonObject? Options, bool? SaveTokens, int? TokenBudget, double? KeepAliveMinutes);

/// <summary>
/// Local GGUF models on the in-house C++ engine (Ollama + LM Studio feature set), the Magnitude-style
/// browser agent, the token saver and readable search.
/// </summary>
public static class LocalModelEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Maps the local-model, playground, token-saver, search, browser-agent, LM Studio v0 and Ollama management endpoints.</summary>
    /// <remarks>How it works: Registers minimal-API routes that call LocalModelLibrary, LocalModelHost, TokenSaver and BrowserAgentService. Purpose: Exposes the in-house C++ engine features over HTTP.</remarks>
    public static void MapLocalModelEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/studio");

        g.MapGet("/native/status", (HttpContext ctx, LocalModelHost host, BrowserAgentService browser) =>
        {
            _ = ctx.Principal();
            return Results.Json(new
            {
                available = BcxNative.IsAvailable, version = BcxNative.Version, threads = BcxNative.HardwareThreads,
                library = BcxNative.LoadedFrom, error = BcxNative.LoadError,
                browser = browser.BrowserPath, browserEnabled = browser.Options.Enabled, rawModelAccess = host.Library.Options.RawModelAccess,
                encryptAtRest = host.Library.Options.EncryptAtRest
            });
        });

        // ------------------------------------------------------------ model library
        g.MapGet("/local-models", (HttpContext ctx, LocalModelHost host) =>
        {
            _ = ctx.Principal();
            var running = host.Running().ToDictionary(r => r.Name);
            return Results.Json(host.Library.List().Select(m => new
            {
                m.Name, m.Family, m.ParameterSize, m.Parameters, m.Quantization, m.SizeBytes, m.ContextTrain, m.Encrypted, m.Source,
                m.CreatedUtc, m.ModifiedUtc, preset = m.Preset, loaded = running.ContainsKey(m.Name), running = running.GetValueOrDefault(m.Name)
            }));
        });
        g.MapGet("/local-models/running", (HttpContext ctx, LocalModelHost host) => { _ = ctx.Principal(); return Results.Json(host.Running()); });
        g.MapGet("/local-models/jobs", (HttpContext ctx, LocalModelHost host) => { _ = ctx.Principal(); return Results.Json(host.Library.Jobs()); });

        g.MapGet("/local-models/{name}/info", async (HttpContext ctx, string name, LocalModelHost host) =>
        {
            var p = ctx.Principal();
            var m = host.Library.Get(name);
            var (plain, temp) = await host.Library.OpenPlainAsync(m, ctx.RequestAborted);
            try
            {
                var info = BcxNative.IsAvailable ? JsonNode.Parse(BcxNative.GgufInfoJson(plain)) : null;
                return Results.Json(new { manifest = m, modelfile = LocalModelLibrary.ToModelfile(m), gguf = info, canChat = host.CanUse(p) });
            }
            finally { if (temp) LocalModelLibrary.ReleasePlain(plain); }
        });

        g.MapPost("/local-models/import", async (HttpContext ctx, LocalModelHost host) =>
        {
            var p = ctx.Principal();
            if (!p.IsPrivileged) throw StudioException.Forbidden("only an administrator can import models");
            // model files are large: lift the request limits for this admin-only endpoint
            if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } lim) lim.MaxRequestBodySize = null;
            if (ctx.Request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) != true)
            {
                var rawName = ctx.Request.Query["name"].FirstOrDefault() ?? throw StudioException.BadRequest("add ?name= for a raw upload");
                return Results.Json(await host.Library.ImportAsync(p, rawName, ctx.Request.Body, rawName + ".gguf", ctx.RequestAborted));
            }
            ctx.Features.Set<Microsoft.AspNetCore.Http.Features.IFormFeature>(new Microsoft.AspNetCore.Http.Features.FormFeature(ctx.Request,
                new Microsoft.AspNetCore.Http.Features.FormOptions { MultipartBodyLengthLimit = 64L << 30, BufferBodyLengthLimit = 64L << 30 }));
            var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var file = form.Files.GetFile("file") ?? throw StudioException.BadRequest("attach the .gguf file as 'file'");
            var name = form["name"].FirstOrDefault() is { Length: > 0 } n ? n : Path.GetFileNameWithoutExtension(file.FileName);
            await using var s = file.OpenReadStream();
            return Results.Json(await host.Library.ImportAsync(p, name, s, file.FileName, ctx.RequestAborted));
        }).DisableAntiforgery();

        g.MapPost("/local-models/pull", (HttpContext ctx, LocalPullDto dto, LocalModelHost host) =>
        {
            var p = ctx.Principal();
            // runs in the background; follow progress at /studio/local-models/jobs
            _ = Task.Run(async () => { try { await host.Library.PullAsync(p, dto.Source, dto.Name); } catch (Exception) { /* status is in the job list */ } });
            return Results.Accepted("/studio/local-models/jobs", new { started = true, dto.Source });
        });

        g.MapPost("/local-models/demo", async (HttpContext ctx, LocalModelHost host) =>
            Results.Json(await host.Library.InstallDemoAsync(ctx.Principal(), ctx.RequestAborted)));
        g.MapPost("/local-models/create", async (HttpContext ctx, LocalCreateDto dto, LocalModelHost host) =>
            Results.Json(await host.Library.CreateAsync(ctx.Principal(), dto.Name, dto.Modelfile, ctx.RequestAborted)));
        g.MapPost("/local-models/{name}/copy", async (HttpContext ctx, string name, LocalCopyDto dto, LocalModelHost host) =>
            Results.Json(await host.Library.CopyAsync(ctx.Principal(), name, dto.To, ctx.RequestAborted)));
        g.MapPost("/local-models/{name}/quantize", async (HttpContext ctx, string name, LocalQuantizeDto dto, LocalModelHost host) =>
            Results.Json(await host.Library.QuantizeAsync(ctx.Principal(), name, dto.Target, dto.To, ctx.RequestAborted)));
        g.MapPut("/local-models/{name}/preset", async (HttpContext ctx, string name, ModelPreset preset, LocalModelHost host) =>
            Results.Json(await host.Library.SetPresetAsync(ctx.Principal(), name, preset, ctx.RequestAborted)));
        g.MapDelete("/local-models/{name}", async (HttpContext ctx, string name, LocalModelHost host) =>
        {
            var p = ctx.Principal();
            if (host.IsLoaded(name)) await host.UnloadAsync(p, name);
            await host.Library.DeleteAsync(p, name, ctx.RequestAborted);
            return Results.NoContent();
        });
        g.MapPost("/local-models/{name}/load", async (HttpContext ctx, string name, LocalLoadDto? dto, LocalModelHost host) =>
            Results.Json(await host.LoadAsync(ctx.Principal(), name, dto?.Context, dto?.Threads, dto?.KeepAliveMinutes, ctx.RequestAborted)));
        g.MapPost("/local-models/{name}/unload", async (HttpContext ctx, string name, LocalModelHost host) =>
            Results.Json(new { unloaded = await host.UnloadAsync(ctx.Principal(), name) }));

        // ------------------------------------------------------------ chat playground (SSE)
        g.MapPost("/playground/chat", async (HttpContext ctx, PlaygroundDto dto, LocalModelHost host) =>
        {
            var p = ctx.Principal();
            var messages = dto.Messages ?? new();
            CompressionResult? saving = null;
            if (dto.SaveTokens == true)
            {
                (messages, saving) = TokenSaver.CompressHistory(messages, Math.Clamp(dto.TokenBudget ?? 1500, 128, 100_000));
            }
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            try
            {
                var r = await host.GenerateAsync(p, dto.Model, messages, null, dto.Options,
                    piece => Sse(ctx, new { type = "token", text = piece }), dto.KeepAliveMinutes, ctx.RequestAborted);
                await Sse(ctx, new
                {
                    type = "done", r.DoneReason, r.PromptTokens, r.CachedTokens, r.EvalTokens,
                    tokensPerSecond = Math.Round(r.TokensPerSecond, 2), timeToFirstTokenMs = Math.Round(r.FirstTokenMs), loadMs = Math.Round(r.LoadMs),
                    promptMs = Math.Round(r.PromptMs), evalMs = Math.Round(r.EvalMs),
                    tokenSaver = saving is null ? null : new { saving.TokensBefore, saving.TokensAfter, saving.TokensSaved, saving.PercentSaved }
                });
            }
            catch (StudioException e) { await Sse(ctx, new { type = "error", message = e.Message }); }
            return Results.Empty;
        });

        // ------------------------------------------------------------ magnitude: token saver + readable search
        g.MapPost("/tokens/compress", (HttpContext ctx, CompressDto dto) =>
        {
            _ = ctx.Principal();
            var r = TokenSaver.Compress(dto.Query, dto.Context ?? "", dto.Budget ?? 512);
            return Results.Json(new { r.Text, r.TokensBefore, r.TokensAfter, r.TokensSaved, r.PercentSaved, r.Native });
        });
        g.MapPost("/search/readable", (HttpContext ctx, ReadableSearchDto dto) =>
        {
            _ = ctx.Principal();
            if (dto.Documents is null || dto.Documents.Count > 5000) throw StudioException.BadRequest("send 1-5000 documents");
            return Results.Json(TokenSaver.Search(dto.Documents, dto.Query ?? "", dto.K ?? 10, dto.SnippetChars ?? 220));
        });

        // ------------------------------------------------------------ browser agent
        g.MapGet("/browser/runs", (HttpContext ctx, BrowserAgentService b) =>
        {
            _ = ctx.Principal();
            return Results.Json(b.Runs().Select(r => new { r.Id, r.Suite, r.StartedBy, r.StartedUtc, r.Ms, r.Passed, r.TokensUsed, r.TokensSavedEstimate, steps = r.Steps.Count, r.FinalUrl }));
        });
        g.MapGet("/browser/runs/{id}", (HttpContext ctx, string id, BrowserAgentService b) =>
        {
            _ = ctx.Principal();
            return b.Run(id) is { } r ? Results.Json(r) : Results.NotFound();
        });
        g.MapPost("/browser/parse", (HttpContext ctx, BrowserRunDto dto) =>
        {
            _ = ctx.Principal();
            return Results.Json(BrowserAgentService.Parse(dto.Suite, dto.Name));
        });
        g.MapPost("/browser/run", async (HttpContext ctx, BrowserRunDto dto, BrowserAgentService b) =>
        {
            var p = ctx.Principal();
            var suite = BrowserAgentService.Parse(dto.Suite, dto.Name);
            if (ctx.Request.Headers.Accept.ToString().Contains("text/event-stream"))
            {
                ctx.Response.ContentType = "text/event-stream";
                ctx.Response.Headers.CacheControl = "no-cache";
                try
                {
                    var run = await b.RunAsync(p, suite, dto.Model, step => Sse(ctx, new { type = "step", step }), ctx.RequestAborted);
                    await Sse(ctx, new { type = "done", run });
                }
                catch (StudioException e) { await Sse(ctx, new { type = "error", message = e.Message }); }
                return Results.Empty;
            }
            return Results.Json(await b.RunAsync(p, suite, dto.Model, null, ctx.RequestAborted));
        });

        // ------------------------------------------------------------ LM Studio REST (v0)
        app.MapGet("/api/v0/models", (HttpContext ctx, LocalModelHost host) =>
        {
            _ = ctx.Principal();
            return Results.Json(new { @object = "list", data = host.Library.List().Select(m => LmStudioModel(m, host)) });
        });
        app.MapGet("/api/v0/models/{*id}", (HttpContext ctx, string id, LocalModelHost host) =>
        {
            _ = ctx.Principal();
            return Results.Json(LmStudioModel(host.Library.Get(id), host));
        });
        app.MapPost("/api/v0/chat/completions", (HttpContext ctx, JsonObject body, LocalModelHost host) => OpenAiChatAsync(ctx, body, host, chat: true));
        app.MapPost("/api/v0/completions", (HttpContext ctx, JsonObject body, LocalModelHost host) => OpenAiChatAsync(ctx, body, host, chat: false));

        // ------------------------------------------------------------ Ollama model management
        app.MapPost("/api/pull", async (HttpContext ctx, JsonObject body, LocalModelHost host) =>
        {
            var p = ctx.Principal();
            var source = (string?)body["model"] ?? (string?)body["name"] ?? throw StudioException.BadRequest("model is required");
            var stream = (bool?)body["stream"] ?? true;
            if (!stream)
            {
                await host.Library.PullAsync(p, source, null, null, ctx.RequestAborted);
                return Results.Json(new { status = "success" });
            }
            ctx.Response.ContentType = "application/x-ndjson";
            var gate = new SemaphoreSlim(1, 1);
            var progress = new Progress<PullProgress>(async pr =>
            {
                await gate.WaitAsync();
                try { await NdJson(ctx, pr.Total > 0 ? new { status = pr.Status, digest = "", total = pr.Total, completed = pr.Completed } : (object)new { status = pr.Status }); }
                catch (Exception) { /* client went away */ }
                finally { gate.Release(); }
            });
            try { await host.Library.PullAsync(p, source, null, progress, ctx.RequestAborted); }
            catch (StudioException e) { await NdJson(ctx, new { error = e.Message }); }
            await Task.Delay(50);
            return Results.Empty;
        });
        app.MapPost("/api/create", async (HttpContext ctx, JsonObject body, LocalModelHost host) =>
        {
            var p = ctx.Principal();
            var name = (string?)body["model"] ?? (string?)body["name"] ?? throw StudioException.BadRequest("model is required");
            var modelfile = (string?)body["modelfile"];
            if (modelfile is null)
            {
                // newer Ollama API: from / system / parameters / template fields
                var sb = new System.Text.StringBuilder($"FROM {(string?)body["from"]}\n");
                if ((string?)body["system"] is { } sys) sb.Append($"SYSTEM \"\"\"{sys}\"\"\"\n");
                if (body["parameters"] is JsonObject ps) foreach (var kv in ps) sb.Append($"PARAMETER {kv.Key} {kv.Value}\n");
                modelfile = sb.ToString();
            }
            await host.Library.CreateAsync(p, name, modelfile, ctx.RequestAborted);
            return Results.Json(new { status = "success" });
        });
        app.MapPost("/api/copy", async (HttpContext ctx, JsonObject body, LocalModelHost host) =>
        {
            await host.Library.CopyAsync(ctx.Principal(), (string?)body["source"] ?? "", (string?)body["destination"] ?? "", ctx.RequestAborted);
            return Results.Ok();
        });
        app.MapDelete("/api/delete", async (HttpContext ctx, LocalModelHost host) =>
        {
            var body = await JsonSerializer.DeserializeAsync<JsonObject>(ctx.Request.Body, Json, ctx.RequestAborted) ?? new JsonObject();
            var p = ctx.Principal();
            var name = (string?)body["model"] ?? (string?)body["name"] ?? throw StudioException.BadRequest("model is required");
            if (host.IsLoaded(name)) await host.UnloadAsync(p, name);
            await host.Library.DeleteAsync(p, name, ctx.RequestAborted);
            return Results.Ok();
        });
    }

    /// <summary>Shapes a local model the way LM Studio's /api/v0/models does.</summary>
    /// <remarks>How it works: Maps manifest fields and the loaded state to LM Studio's field names. Purpose: Keeps LM Studio clients working against Blackchamber-X.</remarks>
    private static object LmStudioModel(LocalModelManifest m, LocalModelHost host) => new
    {
        id = m.Name, @object = "model", type = "llm", publisher = "local", arch = m.Family, compatibility_type = "gguf",
        quantization = m.Quantization, state = host.IsLoaded(m.Name) ? "loaded" : "not-loaded", max_context_length = m.ContextTrain
    };

    // ------------------------------------------------------------------ shared: routing from the compat API
    /// <summary>
    /// True when <paramref name="model"/> names a local GGUF model. "local/" forces it; otherwise an agent with
    /// the same slug wins so a raw model can never shadow a governed agent.
    /// </summary>
    public static async Task<bool> IsLocalAsync(HttpContext ctx, string model, LocalModelHost host, AgentAdminService agents)
    {
        if (model.StartsWith("local/", StringComparison.OrdinalIgnoreCase)) return true;
        if (host.Library.Find(model) is null) return false;
        var slug = model.Split(':')[0];
        var usable = await agents.ListUsableAsync(ctx.Principal(), ctx.RequestAborted);
        return !usable.Any(a => a.Agent.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Parses an Ollama keep_alive value into minutes.</summary>
    /// <remarks>How it works: Accepts seconds as a number or strings such as 30s, 10m, 1h, -1 (forever) and 0 (unload). Purpose: Lets clients control how long a model stays in memory.</remarks>
    public static double? KeepAlive(JsonNode? node)
    {
        if (node is null) return null;
        if (node is JsonValue v && v.TryGetValue<double>(out var secs)) return secs < 0 ? -1 : secs / 60.0;
        var s = node.ToString().Trim().ToLowerInvariant();
        if (s.Length == 0) return null;
        if (s.StartsWith('-')) return -1;
        double Num(string x) => double.Parse(x, CultureInfo.InvariantCulture);
        if (s.EndsWith("ms")) return Num(s[..^2]) / 60000.0;
        if (s.EndsWith('s')) return Num(s[..^1]) / 60.0;
        if (s.EndsWith('m')) return Num(s[..^1]);
        if (s.EndsWith('h')) return Num(s[..^1]) * 60.0;
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d / 60.0 : null;
    }

    /// <summary>Reads chat messages for the local runner.</summary>
    /// <remarks>How it works: Reuses CompatEndpoints.ReadMessages and converts each turn to LocalChatMessage. Purpose: One parser for agents and local models.</remarks>
    private static List<LocalChatMessage> Messages(JsonNode? node)
        => CompatEndpoints.ReadMessages(node).Select(t => new LocalChatMessage(t.Role, t.Content)).ToList();

    /// <summary>Converts milliseconds to nanoseconds.</summary>
    /// <remarks>How it works: Multiplies by one million. Purpose: Ollama reports durations in nanoseconds.</remarks>
    private static long Ns(double ms) => (long)(ms * 1_000_000);

    /// <summary>Handles Ollama /api/chat and /api/generate for a local model.</summary>
    /// <remarks>How it works: Loads or unloads on empty prompts, otherwise generates (streaming NDJSON or one JSON reply) and returns Ollama timing fields. Purpose: Makes local GGUF models usable by any Ollama client.</remarks>
    public static async Task<IResult> OllamaAsync(HttpContext ctx, JsonObject body, LocalModelHost host, bool chat)
    {
        var p = ctx.Principal();
        var model = (string?)body["model"] ?? throw StudioException.BadRequest("model is required");
        var name = host.Library.Get(model).Name;
        var stream = (bool?)body["stream"] ?? true;
        var keep = KeepAlive(body["keep_alive"]);
        var messages = chat ? Messages(body["messages"]) : null;
        var prompt = chat ? null : (string?)body["prompt"] ?? "";
        if ((chat && messages!.Count == 0) || (!chat && string.IsNullOrEmpty(prompt)))
        {
            if (keep == 0) { await host.UnloadAsync(p, name); return Results.Json(new { model = name, created_at = DateTime.UtcNow.ToString("O"), done = true, done_reason = "unload" }); }
            await host.LoadAsync(p, name, null, null, keep, ctx.RequestAborted);
            return Results.Json(new { model = name, created_at = DateTime.UtcNow.ToString("O"), done = true, done_reason = "load" });
        }
        var options = body["options"] as JsonObject ?? new JsonObject();
        if (body["format"] is not null) options["temperature"] ??= 0;

        object Piece(string text) => chat
            ? new { model = name, created_at = DateTime.UtcNow.ToString("O"), message = new { role = "assistant", content = text }, done = false }
            : new { model = name, created_at = DateTime.UtcNow.ToString("O"), response = text, done = false };

        if (stream) ctx.Response.ContentType = "application/x-ndjson";
        var r = await host.GenerateAsync(p, name, messages, prompt, options, stream ? t => NdJson(ctx, Piece(t)) : null, keep, ctx.RequestAborted);
        var final = new Dictionary<string, object?>
        {
            ["model"] = name, ["created_at"] = DateTime.UtcNow.ToString("O"), ["done"] = true, ["done_reason"] = r.DoneReason,
            ["total_duration"] = Ns(r.TotalMs), ["load_duration"] = Ns(r.LoadMs), ["prompt_eval_count"] = r.PromptTokens - r.CachedTokens,
            ["prompt_eval_duration"] = Ns(r.PromptMs), ["eval_count"] = r.EvalTokens, ["eval_duration"] = Ns(r.EvalMs)
        };
        if (chat) final["message"] = new { role = "assistant", content = stream ? "" : r.Text };
        else final["response"] = stream ? "" : r.Text;
        if (!stream) return Results.Json(final);
        await NdJson(ctx, final);
        return Results.Empty;
    }

    /// <summary>Handles OpenAI and LM Studio chat or completion calls for a local model.</summary>
    /// <remarks>How it works: Maps OpenAI options to runner options, streams SSE chunks or returns one reply with usage and LM Studio stats. Purpose: Makes local GGUF models usable by OpenAI SDKs and LM Studio clients.</remarks>
    public static async Task<IResult> OpenAiChatAsync(HttpContext ctx, JsonObject body, LocalModelHost host, bool chat)
    {
        var p = ctx.Principal();
        var name = host.Library.Get((string?)body["model"] ?? throw StudioException.BadRequest("model is required")).Name;
        var stream = (bool?)body["stream"] ?? false;
        var options = new JsonObject();
        foreach (var (from, to) in new[] { ("temperature", "temperature"), ("top_p", "top_p"), ("top_k", "top_k"), ("min_p", "min_p"), ("seed", "seed"),
                     ("max_tokens", "num_predict"), ("max_completion_tokens", "num_predict"), ("repeat_penalty", "repeat_penalty"), ("stop", "stop") })
            if (body[from] is { } v) options[to] = v.DeepClone();
        if (body["frequency_penalty"] is JsonValue fp && fp.TryGetValue<double>(out var f) && f > 0) options["repeat_penalty"] = 1 + f / 2;
        var messages = chat ? Messages(body["messages"]) : null;
        var prompt = chat ? null : body["prompt"] is JsonArray pa ? string.Join("\n", pa.Select(x => (string?)x)) : (string?)body["prompt"] ?? "";
        var id = (chat ? "chatcmpl-" : "cmpl-") + Guid.NewGuid().ToString("N")[..24];
        var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        if (stream)
        {
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            if (chat) await Sse(ctx, new { id, @object = "chat.completion.chunk", created, model = name, choices = new[] { new { index = 0, delta = new { role = "assistant", content = "" }, finish_reason = (string?)null } } });
        }
        var r = await host.GenerateAsync(p, name, messages, prompt, options, !stream ? null : t => chat
            ? Sse(ctx, new { id, @object = "chat.completion.chunk", created, model = name, choices = new[] { new { index = 0, delta = new { role = (string?)null, content = t }, finish_reason = (string?)null } } })
            : Sse(ctx, new { id, @object = "text_completion", created, model = name, choices = new[] { new { index = 0, text = t, finish_reason = (string?)null } } }),
            null, ctx.RequestAborted);
        var finish = r.DoneReason == "length" ? "length" : "stop";
        var usage = new { prompt_tokens = r.PromptTokens, completion_tokens = r.EvalTokens, total_tokens = r.PromptTokens + r.EvalTokens };
        var stats = new { tokens_per_second = Math.Round(r.TokensPerSecond, 2), time_to_first_token = Math.Round(r.FirstTokenMs / 1000, 3), generation_time = Math.Round(r.EvalMs / 1000, 3), stop_reason = r.DoneReason, cached_tokens = r.CachedTokens };
        if (stream)
        {
            if (chat) await Sse(ctx, new { id, @object = "chat.completion.chunk", created, model = name, choices = new[] { new { index = 0, delta = new { role = (string?)null, content = (string?)null }, finish_reason = (string?)finish } }, usage });
            else await Sse(ctx, new { id, @object = "text_completion", created, model = name, choices = new[] { new { index = 0, text = "", finish_reason = (string?)finish } }, usage });
            await ctx.Response.WriteAsync("data: [DONE]\n\n", ctx.RequestAborted);
            return Results.Empty;
        }
        return chat
            ? Results.Json(new { id, @object = "chat.completion", created, model = name, choices = new[] { new { index = 0, message = new { role = "assistant", content = r.Text }, finish_reason = finish } }, usage, stats })
            : Results.Json(new { id, @object = "text_completion", created, model = name, choices = new[] { new { index = 0, text = r.Text, finish_reason = finish } }, usage, stats });
    }

    /// <summary>Writes one NDJSON line and flushes it.</summary>
    /// <remarks>How it works: Serialises the payload and appends a newline. Purpose: Streams Ollama replies and pull progress.</remarks>
    private static async Task NdJson(HttpContext ctx, object payload)
    {
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(payload, Json) + "\n", ctx.RequestAborted);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
    }

    /// <summary>Writes one Server-Sent Events message and flushes it.</summary>
    /// <remarks>How it works: Sends 'data: {json}' and a blank line. Purpose: Streams playground tokens, browser steps and OpenAI chunks.</remarks>
    private static async Task Sse(HttpContext ctx, object payload)
    {
        await ctx.Response.WriteAsync("data: " + JsonSerializer.Serialize(payload, Json) + "\n\n", ctx.RequestAborted);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
    }
}
