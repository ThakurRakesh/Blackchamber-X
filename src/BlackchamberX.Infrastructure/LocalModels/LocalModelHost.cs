using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Infrastructure.Services;

namespace BlackchamberX.Infrastructure.LocalModels;

public sealed record LocalChatMessage(string Role, string Content);

/// <summary>Ollama option names (num_predict, temperature, top_k, top_p, min_p, repeat_penalty, repeat_last_n, seed, num_ctx, stop).</summary>
public sealed class GenerateOptions
{
    public float Temperature { get; set; } = 0.7f;
    public int TopK { get; set; } = 40;
    public float TopP { get; set; } = 0.9f;
    public float MinP { get; set; } = 0.05f;
    public float RepeatPenalty { get; set; } = 1.1f;
    public int RepeatLastN { get; set; } = 64;
    public long? Seed { get; set; }
    public int NumPredict { get; set; } = 512;
    public int? NumCtx { get; set; }
    public List<string> Stop { get; set; } = new();

    /// <summary>Preset values first, then request values win.</summary>
    public static GenerateOptions From(ModelPreset? preset, JsonObject? request)
    {
        var o = new GenerateOptions();
        if (preset is not null)
        {
            foreach (var kv in preset.Parameters) o.Apply(kv.Key, JsonNode.Parse(kv.Value.GetRawText()));
            o.Stop.AddRange(preset.Stop);
        }
        if (request is not null) foreach (var kv in request) o.Apply(kv.Key, kv.Value);
        return o;
    }

    /// <summary>Applies one Ollama-style option.</summary>
    /// <remarks>How it works: Parses the value and clamps it to a safe range (temperature, top_k, top_p, min_p, penalties, seed, num_predict, num_ctx, stop). Purpose: Bad option values never crash generation.</remarks>
    private void Apply(string key, JsonNode? v)
    {
        if (v is null) return;
        double D() => v is JsonValue jv && jv.TryGetValue<double>(out var d) ? d : double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var e) ? e : double.NaN;
        var d = key is "stop" ? 0 : D();
        switch (key.ToLowerInvariant())
        {
            case "temperature": if (!double.IsNaN(d)) Temperature = (float)Math.Clamp(d, 0, 5); break;
            case "top_k": if (!double.IsNaN(d)) TopK = (int)Math.Clamp(d, 0, 1000); break;
            case "top_p": if (!double.IsNaN(d)) TopP = (float)Math.Clamp(d, 0, 1); break;
            case "min_p": if (!double.IsNaN(d)) MinP = (float)Math.Clamp(d, 0, 1); break;
            case "repeat_penalty": if (!double.IsNaN(d)) RepeatPenalty = (float)Math.Clamp(d, 0.5, 3); break;
            case "repeat_last_n": if (!double.IsNaN(d)) RepeatLastN = (int)Math.Clamp(d, -1, 4096); break;
            case "seed": if (!double.IsNaN(d)) Seed = (long)d; break;
            case "num_predict" or "max_tokens": if (!double.IsNaN(d)) NumPredict = d < 0 ? 4096 : (int)Math.Clamp(d, 1, 32768); break;
            case "num_ctx": if (!double.IsNaN(d)) NumCtx = (int)Math.Clamp(d, 256, 131072); break;
            case "stop":
                if (v is JsonArray arr) Stop.AddRange(arr.Select(x => (string?)x ?? "").Where(x => x.Length > 0));
                else if (v.ToString() is { Length: > 0 } s) Stop.Add(s);
                break;
        }
    }
}

public sealed record GenerationResult(
    string Model, string Text, string DoneReason, int PromptTokens, int CachedTokens, int EvalTokens,
    double LoadMs, double PromptMs, double EvalMs, double FirstTokenMs)
{
    public double TokensPerSecond => EvalMs <= 0 ? 0 : EvalTokens / (EvalMs / 1000.0);
    public double TotalMs => LoadMs + PromptMs + EvalMs;
}

public sealed record RunningModel(string Name, string Family, string Quantization, long SizeBytes, int Context, int Threads, int CachedTokens, DateTime LoadedUtc, DateTime? ExpiresUtc, string Template);

/// <summary>
/// Runs GGUF models in-process through the C++ engine — Ollama's "serve" and LM Studio's local server:
/// load/unload, keep-alive, a max-loaded limit, per-model locking, chat templates, prompt (KV) cache reuse,
/// streaming with stop sequences, and timing stats.
/// </summary>
public sealed class LocalModelHost : IDisposable
{
    private sealed class Loaded
    {
        public required LocalModelManifest Manifest { get; init; }
        public required IntPtr Handle { get; set; }
        public required string PlainPath { get; init; }
        public required bool Temporary { get; init; }
        public required JsonObject Info { get; init; }
        public required string Template { get; init; }
        public MiniJinja? Jinja { get; init; }
        public string StopFamily { get; init; } = "plain";
        public string BosText { get; init; } = "";
        public string EosText { get; init; } = "";
        public bool AddBos { get; init; }
        public int Context { get; init; }
        public int Threads { get; init; }
        public double LoadMs { get; init; }
        public DateTime LoadedUtc { get; } = DateTime.UtcNow;
        public DateTime? ExpiresUtc { get; set; }
        public TimeSpan KeepAlive { get; set; }
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public List<int> Cached { get; } = new();
    }

    private readonly LocalModelLibrary _library;
    private readonly IAuditSink _audit;
    private readonly ConcurrentDictionary<string, Loaded> _loaded = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly Timer _reaper;

    /// <summary>Creates the local model host.</summary>
    /// <remarks>How it works: Stores its dependencies (library, audit). Purpose: Created by dependency injection or by its owner.</remarks>
    public LocalModelHost(LocalModelLibrary library, IAuditSink audit)
    {
        _library = library;
        _audit = audit;
        _reaper = new Timer(_ => Reap(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    public LocalModelLibrary Library => _library;

    /// <summary>Checks whether a caller may chat with raw local models.</summary>
    /// <remarks>How it works: Administrators always; everyone when RawModelAccess is Everyone. Purpose: Raw models skip agent guardrails, so access is limited.</remarks>
    public bool CanUse(StudioPrincipal p)
        => p.IsPrivileged || _library.Options.RawModelAccess.Equals("Everyone", StringComparison.OrdinalIgnoreCase);

    /// <summary>Throws 403 unless the caller may use raw models.</summary>
    /// <remarks>How it works: Calls CanUse. Purpose: Guards every raw-model operation.</remarks>
    public void RequireUse(StudioPrincipal p)
    {
        if (!CanUse(p)) throw StudioException.Forbidden("raw local models are limited to administrators (Studio:LocalModels:RawModelAccess)");
    }

    /// <summary>Checks whether a model is in memory.</summary>
    /// <remarks>How it works: Looks up the normalised name. Purpose: Status displays and unload-before-delete.</remarks>
    public bool IsLoaded(string name) => _loaded.ContainsKey(SafeName(name));

    /// <summary>Normalises a model name without throwing.</summary>
    /// <remarks>How it works: Calls NormalizeName and returns the input on error. Purpose: Lookups with user input.</remarks>
    private static string SafeName(string name) { try { return LocalModelLibrary.NormalizeName(name); } catch (StudioException) { return name; } }

    /// <summary>Lists the loaded models (like 'ollama ps').</summary>
    /// <remarks>How it works: Projects each loaded model's details. Purpose: Running models view.</remarks>
    public IReadOnlyList<RunningModel> Running()
        => _loaded.Values.Select(l => new RunningModel(l.Manifest.Name, l.Manifest.Family, l.Manifest.Quantization, l.Manifest.SizeBytes,
            l.Context, l.Threads, l.Cached.Count, l.LoadedUtc, l.ExpiresUtc, l.Template)).OrderBy(r => r.Name).ToList();

    /// <summary>Turns keep-alive minutes into a time span.</summary>
    /// <remarks>How it works: null = default, negative = forever, 0 = unload after use. Purpose: Ollama keep_alive semantics.</remarks>
    private static TimeSpan KeepAlive(double? minutes, int fallback)
        => minutes is null ? TimeSpan.FromMinutes(fallback) : minutes < 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromMinutes(minutes.Value);

    /// <summary>Loads (or returns) a model. keepAliveMinutes: null = default, negative = forever, 0 = unload after use.</summary>
    public async Task<RunningModel> LoadAsync(StudioPrincipal p, string name, int? context = null, int? threads = null, double? keepAliveMinutes = null, CancellationToken ct = default)
    {
        RequireUse(p);
        var l = await EnsureLoadedAsync(name, context, threads, keepAliveMinutes, ct);
        return Running().First(r => r.Name == l.Manifest.Name);
    }

    /// <summary>Loads a model or returns it if already loaded.</summary>
    /// <remarks>How it works: Evicts the least recently used model when at the limit, decrypts the blob to a private file, loads it in C++, picks the chat template. Purpose: One safe path to a ready model.</remarks>
    private async Task<Loaded> EnsureLoadedAsync(string name, int? context, int? threads, double? keepAliveMinutes, CancellationToken ct)
    {
        BcxNative.EnsureAvailable();
        var m = _library.Get(name);
        if (_loaded.TryGetValue(m.Name, out var hit) && (context is null || context == hit.Context))
        {
            Touch(hit, keepAliveMinutes);
            return hit;
        }
        await _loadGate.WaitAsync(ct);
        try
        {
            if (_loaded.TryGetValue(m.Name, out hit))
            {
                if (context is null || context == hit.Context) { Touch(hit, keepAliveMinutes); return hit; }
                await UnloadInternalAsync(m.Name);
            }
            // LRU eviction to respect MaxLoadedModels
            while (_loaded.Count >= Math.Max(1, _library.Options.MaxLoadedModels))
            {
                var oldest = _loaded.Values.OrderBy(x => x.ExpiresUtc ?? DateTime.MaxValue).First();
                await UnloadInternalAsync(oldest.Manifest.Name);
            }
            var sw = Stopwatch.StartNew();
            var (plain, temp) = await _library.OpenPlainAsync(m, ct);
            var ctx = context ?? (m.Preset.Parameters.TryGetValue("num_ctx", out var nc) && nc.TryGetDouble(out var ncv) ? (int)ncv : _library.Options.DefaultContext);
            var th = threads ?? _library.Options.Threads;
            var err = new byte[1024];
            var h = await Task.Run(() => BcxNative.bcx_llm_load(BcxNative.Utf8(plain), ctx, th, err, err.Length), ct);
            if (h == IntPtr.Zero)
            {
                if (temp) LocalModelLibrary.ReleasePlain(plain);
                throw StudioException.BadRequest("cannot load model: " + BcxNative.Error(err));
            }
            var info = JsonNode.Parse(BcxNative.ReadString((b, c) => BcxNative.bcx_llm_info_json(h, b, c))) as JsonObject ?? new JsonObject();
            var ggufTemplate = (string?)info["chatTemplate"];
            var named = ChatTemplates.Resolve(m.Preset.Template is "jinja" ? "auto" : m.Preset.Template, ggufTemplate, s => Tokenize(h, s, false, true).Length == 1);
            var jinja = m.Preset.Template is "auto" or "jinja" ? ChatTemplates.TryCompile(ggufTemplate, (string?)info["bosText"] ?? "", (string?)info["eosText"] ?? "") : null;
            var loaded = new Loaded
            {
                Manifest = m, Handle = h, PlainPath = plain, Temporary = temp, Info = info,
                Template = jinja is null ? named : "jinja", Jinja = jinja, StopFamily = named,
                BosText = (string?)info["bosText"] ?? "", EosText = (string?)info["eosText"] ?? "", AddBos = (bool?)info["addBos"] ?? false,
                Context = BcxNative.bcx_llm_n_ctx(h), Threads = (int?)info["threads"] ?? 1, LoadMs = sw.Elapsed.TotalMilliseconds
            };
            Touch(loaded, keepAliveMinutes);
            _loaded[m.Name] = loaded;
            await _audit.WriteAsync("LocalModels", "Loaded", "Success", $"model={m.Name} ctx={loaded.Context} threads={loaded.Threads} ms={loaded.LoadMs:0}", ct: CancellationToken.None);
            return loaded;
        }
        finally { _loadGate.Release(); }
    }

    /// <summary>Extends a model's keep-alive.</summary>
    /// <remarks>How it works: Updates the keep-alive and the expiry time. Purpose: Models stay loaded while in use.</remarks>
    private void Touch(Loaded l, double? keepAliveMinutes)
    {
        if (keepAliveMinutes is not null || l.KeepAlive == default) l.KeepAlive = KeepAlive(keepAliveMinutes, _library.Options.KeepAliveMinutes);
        l.ExpiresUtc = l.KeepAlive == Timeout.InfiniteTimeSpan ? null : DateTime.UtcNow + l.KeepAlive;
    }

    /// <summary>Unloads a model on request.</summary>
    /// <remarks>How it works: Takes the load lock and frees the model. Purpose: Free memory on demand.</remarks>
    public async Task<bool> UnloadAsync(StudioPrincipal p, string name)
    {
        RequireUse(p);
        await _loadGate.WaitAsync();
        try { return await UnloadInternalAsync(SafeName(name)); }
        finally { _loadGate.Release(); }
    }

    /// <summary>Frees a loaded model.</summary>
    /// <remarks>How it works: Waits for any running generation, frees the C++ handle and shreds the plain copy. Purpose: No plain weights left on disk.</remarks>
    private async Task<bool> UnloadInternalAsync(string name)
    {
        if (!_loaded.TryRemove(name, out var l)) return false;
        await l.Gate.WaitAsync();   // wait for a running generation
        try
        {
            BcxNative.bcx_llm_free(l.Handle);
            l.Handle = IntPtr.Zero;
            if (l.Temporary) LocalModelLibrary.ReleasePlain(l.PlainPath);
        }
        finally { l.Gate.Release(); }
        return true;
    }

    /// <summary>Unloads models whose keep-alive has expired.</summary>
    /// <remarks>How it works: Runs on a timer and skips busy models. Purpose: Automatic memory clean-up like Ollama.</remarks>
    private void Reap()
    {
        foreach (var l in _loaded.Values.Where(x => x.ExpiresUtc is { } e && e < DateTime.UtcNow && x.Gate.CurrentCount == 1).ToList())
        {
            if (!_loadGate.Wait(0)) return;
            try { UnloadInternalAsync(l.Manifest.Name).GetAwaiter().GetResult(); }
            finally { _loadGate.Release(); }
        }
    }

    /// <summary>Tokenizes text with a loaded model.</summary>
    /// <remarks>How it works: Calls bcx_llm_tokenize and grows the buffer when needed. Purpose: Prompts and token counts.</remarks>
    private static int[] Tokenize(IntPtr h, string text, bool addBos, bool special)
    {
        var bytes = BcxNative.Utf8(text);
        var buf = new int[Math.Max(64, text.Length + 8)];
        var n = BcxNative.bcx_llm_tokenize(h, bytes, addBos ? 1 : 0, special ? 1 : 0, buf, buf.Length);
        if (n > buf.Length) { buf = new int[n]; n = BcxNative.bcx_llm_tokenize(h, bytes, addBos ? 1 : 0, special ? 1 : 0, buf, buf.Length); }
        return buf.AsSpan(0, n).ToArray();
    }

    /// <summary>Counts tokens for a model.</summary>
    /// <remarks>How it works: Real tokens when loaded, otherwise about four characters per token. Purpose: Budget checks.</remarks>
    public int CountTokens(string name, string text)
        => _loaded.TryGetValue(SafeName(name), out var l) ? Tokenize(l.Handle, text, false, true).Length : (int)Math.Ceiling(text.Length / 4.0);

    /// <summary>Chat (messages) or raw completion (prompt). Streams text through <paramref name="onText"/>.</summary>
    public async Task<GenerationResult> GenerateAsync(StudioPrincipal p, string name, IReadOnlyList<LocalChatMessage>? messages, string? rawPrompt,
        JsonObject? requestOptions, Func<string, Task>? onText, double? keepAliveMinutes = null, CancellationToken ct = default)
    {
        RequireUse(p);
        var m = _library.Get(name);
        var opts = GenerateOptions.From(m.Preset, requestOptions);
        var sw = Stopwatch.StartNew();
        var wasLoaded = _loaded.ContainsKey(m.Name);
        var l = await EnsureLoadedAsync(m.Name, opts.NumCtx, null, keepAliveMinutes, ct);
        var loadMs = wasLoaded ? 0 : l.LoadMs;
        await l.Gate.WaitAsync(ct);
        try
        {
            if (l.Handle == IntPtr.Zero) throw StudioException.BadRequest("model was unloaded, retry");
            var stops = opts.Stop.Concat(ChatTemplates.DefaultStops(l.StopFamily)).Distinct().ToList();
            var budget = Math.Max(16, l.Context - Math.Min(opts.NumPredict, l.Context / 2));
            var tokens = BuildPrompt(l, m, messages, rawPrompt, budget);

            // prompt cache: keep the shared prefix already in the KV cache (LM Studio / llama.cpp style)
            var common = 0;
            while (common < l.Cached.Count && common < tokens.Length - 1 && l.Cached[common] == tokens[common]) common++;
            BcxNative.bcx_llm_truncate(l.Handle, common);
            l.Cached.RemoveRange(common, l.Cached.Count - common);
            var promptSw = Stopwatch.StartNew();
            for (var i = common; i < tokens.Length; i += 64)
            {
                ct.ThrowIfCancellationRequested();
                var chunk = tokens.AsSpan(i, Math.Min(64, tokens.Length - i)).ToArray();
                var rc = await Task.Run(() => BcxNative.bcx_llm_eval(l.Handle, chunk, chunk.Length), ct);
                if (rc != 0) throw StudioException.BadRequest("prompt does not fit the context window");
                l.Cached.AddRange(chunk);
            }
            var promptMs = promptSw.Elapsed.TotalMilliseconds;

            if (opts.Seed is { } seed) BcxNative.bcx_llm_seed(l.Handle, (ulong)seed);
            else BcxNative.bcx_llm_seed(l.Handle, (ulong)Random.Shared.NextInt64());

            var decoder = Encoding.UTF8.GetDecoder();
            var text = new StringBuilder();
            var emitted = 0;
            var maxStop = stops.Count == 0 ? 0 : stops.Max(s => s.Length);
            var evalSw = Stopwatch.StartNew();
            double firstMs = 0;
            var count = 0;
            var reason = "length";
            var tokBuf = new byte[64];
            var chars = new char[128];
            while (count < opts.NumPredict)
            {
                if (ct.IsCancellationRequested) { reason = "cancelled"; break; }
                var t = BcxNative.bcx_llm_sample(l.Handle, opts.Temperature, opts.TopK, opts.TopP, opts.MinP, opts.RepeatPenalty, opts.RepeatLastN);
                if (BcxNative.bcx_llm_is_eog(l.Handle, t) != 0) { reason = "stop"; break; }
                count++;
                if (count == 1) firstMs = sw.Elapsed.TotalMilliseconds;
                var n = BcxNative.bcx_llm_token_bytes(l.Handle, t, tokBuf, tokBuf.Length);
                var bytes = n > tokBuf.Length ? BcxNative.ReadBytes((b, c) => BcxNative.bcx_llm_token_bytes(l.Handle, t, b, c), n) : tokBuf.AsSpan(0, n).ToArray();
                var nc = decoder.GetChars(bytes, 0, bytes.Length, chars, 0, false);
                text.Append(chars, 0, nc);

                var full = text.ToString();
                var hit = stops.Select(s => (s, i: full.IndexOf(s, Math.Max(0, emitted - s.Length), StringComparison.Ordinal))).Where(x => x.i >= 0).OrderBy(x => x.i).FirstOrDefault();
                if (hit.s is not null)
                {
                    text.Length = hit.i;
                    reason = "stop";
                    break;
                }
                var safe = Math.Max(emitted, text.Length - Math.Max(0, maxStop - 1));
                if (safe > emitted && onText is not null) await onText(full[emitted..safe]);
                emitted = Math.Max(emitted, safe);

                if (l.Cached.Count >= l.Context) { reason = "length"; break; }
                if (await Task.Run(() => BcxNative.bcx_llm_eval(l.Handle, new[] { t }, 1), CancellationToken.None) != 0) { reason = "length"; break; }
                l.Cached.Add(t);
            }
            if (onText is not null && text.Length > emitted) await onText(text.ToString(emitted, text.Length - emitted));
            var result = new GenerationResult(m.Name, text.ToString(), reason, tokens.Length, common, count, loadMs, promptMs, evalSw.Elapsed.TotalMilliseconds, firstMs);
            return result;
        }
        finally
        {
            l.Gate.Release();
            Touch(l, null);
            if (l.KeepAlive == TimeSpan.Zero) _ = UnloadAsync(p, m.Name);
        }
    }

    /// <summary>Builds the prompt tokens for a request.</summary>
    /// <remarks>How it works: Applies the chat template and preset system prompt, then drops the oldest turns (or trims) to fit the context. Purpose: Long chats never overflow the context window.</remarks>
    private static int[] BuildPrompt(Loaded l, LocalModelManifest m, IReadOnlyList<LocalChatMessage>? messages, string? rawPrompt, int budget)
    {
        if (messages is null)
        {
            var raw = rawPrompt ?? "";
            if (!string.IsNullOrWhiteSpace(m.Preset.System) && l.Template != "plain")
                return FitTail(Tokenize(l.Handle, RenderChat(l, new[] { new LocalChatMessage("system", m.Preset.System!), new LocalChatMessage("user", raw) }), true, true), budget);
            return FitTail(Tokenize(l.Handle, raw, true, false), budget);
        }
        var list = messages.ToList();
        if (!string.IsNullOrWhiteSpace(m.Preset.System) && !list.Any(x => x.Role == "system")) list.Insert(0, new LocalChatMessage("system", m.Preset.System!));
        while (true)
        {
            var tokens = Tokenize(l.Handle, RenderChat(l, list), true, true);
            if (tokens.Length <= budget) return tokens;
            // drop the oldest non-system turn; keep the newest message at least
            var idx = list.FindIndex(x => x.Role != "system");
            if (idx < 0 || list.Count(x => x.Role != "system") <= 1) return FitTail(tokens, budget);
            list.RemoveAt(idx);
        }
    }

    /// <summary>Renders messages with the model's chat format.</summary>
    /// <remarks>How it works: Uses the model's own Jinja template when it compiled (dropping a duplicate BOS), otherwise the built-in format. Purpose: Correct prompts for every model family.</remarks>
    private static string RenderChat(Loaded l, IReadOnlyList<LocalChatMessage> messages)
    {
        if (l.Jinja is not null)
        {
            try
            {
                var text = ChatTemplates.RenderJinja(l.Jinja, messages, l.BosText, l.EosText);
                // the tokenizer adds BOS itself, so drop a BOS the template printed
                return l.AddBos && l.BosText.Length > 0 && text.StartsWith(l.BosText, StringComparison.Ordinal) ? text[l.BosText.Length..] : text;
            }
            catch (MiniJinja.TemplateException) { /* this conversation shape is not supported by the subset: use the built-in format */ }
        }
        return ChatTemplates.Render(l.StopFamily, messages);
    }

    /// <summary>Keeps the start token and the newest tokens.</summary>
    /// <remarks>How it works: Cuts from the front when over budget. Purpose: Fit oversized raw prompts.</remarks>
    private static int[] FitTail(int[] tokens, int budget)
        => tokens.Length <= budget ? tokens : new[] { tokens[0] }.Concat(tokens.Skip(tokens.Length - budget + 1)).ToArray();

    /// <summary>One-shot run of a plain GGUF file (CLI "gguf run"); streams text and returns tokens/second.</summary>
    public static double RunFile(string path, string prompt, int maxTokens, Action<string> onText, int context = 2048, int threads = 0)
    {
        BcxNative.EnsureAvailable();
        var err = new byte[1024];
        var h = BcxNative.bcx_llm_load(BcxNative.Utf8(path), context, threads, err, err.Length);
        if (h == IntPtr.Zero) throw new InvalidDataException(BcxNative.Error(err));
        try
        {
            var info = JsonNode.Parse(BcxNative.ReadString((b, c) => BcxNative.bcx_llm_info_json(h, b, c)));
            var template = ChatTemplates.Resolve("auto", (string?)info?["chatTemplate"], s => Tokenize(h, s, false, true).Length == 1);
            var tokens = Tokenize(h, ChatTemplates.Render(template, new[] { new LocalChatMessage("user", prompt) }), true, true);
            if (BcxNative.bcx_llm_eval(h, tokens, tokens.Length) != 0) throw new InvalidDataException("prompt is longer than the context");
            var dec = Encoding.UTF8.GetDecoder();
            var chars = new char[256];
            var sw = Stopwatch.StartNew();
            var n = 0;
            for (; n < maxTokens; n++)
            {
                var t = BcxNative.bcx_llm_sample(h, 0.7f, 40, 0.9f, 0.05f, 1.1f, 64);
                if (BcxNative.bcx_llm_is_eog(h, t) != 0) break;
                var bytes = BcxNative.ReadBytes((b, c) => BcxNative.bcx_llm_token_bytes(h, t, b, c));
                var k = dec.GetChars(bytes, 0, bytes.Length, chars, 0, false);
                onText(new string(chars, 0, k));
                if (BcxNative.bcx_llm_eval(h, new[] { t }, 1) != 0) break;
            }
            return n / Math.Max(1e-6, sw.Elapsed.TotalSeconds);
        }
        finally { BcxNative.bcx_llm_free(h); }
    }

    /// <summary>Unloads every model when the app stops.</summary>
    /// <remarks>How it works: Stops the timer and frees each model. Purpose: No plain weights left after shutdown.</remarks>
    public void Dispose()
    {
        _reaper.Dispose();
        foreach (var name in _loaded.Keys.ToList()) UnloadInternalAsync(name).GetAwaiter().GetResult();
    }
}

/// <summary>Built-in chat formats. "auto" reads the GGUF's tokenizer.chat_template and picks the matching one.</summary>
public static class ChatTemplates
{
    /// <summary>Chooses a built-in chat format.</summary>
    /// <remarks>How it works: Uses the preset, else detects it from the GGUF template or special tokens. Purpose: Fallback when Jinja cannot be used.</remarks>
    public static string Resolve(string preset, string? ggufTemplate, Func<string, bool> isSingleToken)
    {
        if (!string.IsNullOrWhiteSpace(preset) && preset != "auto") return preset;
        var t = ggufTemplate ?? "";
        if (t.Contains("<|im_start|>")) return "chatml";
        if (t.Contains("<|start_header_id|>")) return "llama3";
        if (t.Contains("<start_of_turn>")) return "gemma";
        if (t.Contains("<|assistant|>") && t.Contains("<|end|>")) return "phi3";
        if (t.Contains("[INST]")) return "mistral";
        if (isSingleToken("<|im_start|>")) return "chatml";
        if (isSingleToken("<|start_header_id|>")) return "llama3";
        return "plain";
    }

    /// <summary>Compiles the model's own Jinja chat template and checks it renders a simple chat.</summary>
    public static MiniJinja? TryCompile(string? template, string bos, string eos)
    {
        if (string.IsNullOrWhiteSpace(template)) return null;
        try
        {
            var j = new MiniJinja(template);
            var text = RenderJinja(j, new[] { new LocalChatMessage("system", "S"), new LocalChatMessage("user", "Hi"), new LocalChatMessage("assistant", "Hello"), new LocalChatMessage("user", "Bye") }, bos, eos);
            return text.Contains("Bye", StringComparison.Ordinal) ? j : null;
        }
        catch (MiniJinja.TemplateException) { return null; }
        catch (Exception e) when (e is InvalidCastException or ArgumentException or FormatException or IndexOutOfRangeException or NullReferenceException) { return null; }
    }

    /// <summary>Renders a chat with a compiled Jinja template.</summary>
    /// <remarks>How it works: Passes messages, BOS/EOS tokens and add_generation_prompt; maps runtime errors to TemplateException. Purpose: Exactly the prompt format the model was trained on.</remarks>
    public static string RenderJinja(MiniJinja j, IReadOnlyList<LocalChatMessage> messages, string bos, string eos)
    {
        try
        {
            return j.Render(new Dictionary<string, object?>
            {
                ["messages"] = messages.Select(m => (object?)new Dictionary<string, object?> { ["role"] = m.Role, ["content"] = m.Content }).ToList(),
                ["bos_token"] = bos, ["eos_token"] = eos, ["add_generation_prompt"] = true, ["tools"] = null, ["enable_thinking"] = true
            });
        }
        catch (Exception e) when (e is InvalidCastException or ArgumentException or FormatException or IndexOutOfRangeException or NullReferenceException or InvalidOperationException)
        {
            throw new MiniJinja.TemplateException(e.Message);
        }
    }

    /// <summary>Stop sequences for a chat format.</summary>
    /// <remarks>How it works: End-of-turn markers per format. Purpose: Generation stops at the end of the reply.</remarks>
    public static IEnumerable<string> DefaultStops(string template) => template switch
    {
        "chatml" => new[] { "<|im_end|>", "<|im_start|>" },
        "llama3" => new[] { "<|eot_id|>", "<|start_header_id|>" },
        "gemma" => new[] { "<end_of_turn>" },
        "phi3" => new[] { "<|end|>", "<|user|>" },
        "mistral" => new[] { "[INST]" },
        _ => new[] { "\n### User:" }
    };

    /// <summary>Renders a chat in a built-in format.</summary>
    /// <remarks>How it works: Writes ChatML, Llama 3, Gemma, Phi-3, Mistral or a plain format by hand. Purpose: Works without a Jinja template.</remarks>
    public static string Render(string template, IReadOnlyList<LocalChatMessage> messages)
    {
        var sb = new StringBuilder();
        switch (template)
        {
            case "chatml":
                foreach (var m in messages) sb.Append("<|im_start|>").Append(m.Role).Append('\n').Append(m.Content).Append("<|im_end|>\n");
                sb.Append("<|im_start|>assistant\n");
                break;
            case "llama3":
                foreach (var m in messages) sb.Append("<|start_header_id|>").Append(m.Role).Append("<|end_header_id|>\n\n").Append(m.Content.Trim()).Append("<|eot_id|>");
                sb.Append("<|start_header_id|>assistant<|end_header_id|>\n\n");
                break;
            case "gemma":
                foreach (var m in messages.Where(x => x.Role != "system"))
                {
                    var content = m.Content;
                    if (m == messages.First(x => x.Role != "system") && messages.FirstOrDefault(x => x.Role == "system") is { } sys) content = sys.Content + "\n\n" + content;
                    sb.Append("<start_of_turn>").Append(m.Role == "assistant" ? "model" : "user").Append('\n').Append(content).Append("<end_of_turn>\n");
                }
                sb.Append("<start_of_turn>model\n");
                break;
            case "phi3":
                foreach (var m in messages) sb.Append("<|").Append(m.Role).Append("|>\n").Append(m.Content).Append("<|end|>\n");
                sb.Append("<|assistant|>\n");
                break;
            case "mistral":
            {
                var system = messages.FirstOrDefault(x => x.Role == "system")?.Content;
                var first = true;
                foreach (var m in messages.Where(x => x.Role != "system"))
                {
                    if (m.Role == "user")
                    {
                        sb.Append("[INST] ");
                        if (first && system is not null) sb.Append(system).Append("\n\n");
                        sb.Append(m.Content).Append(" [/INST]");
                        first = false;
                    }
                    else sb.Append(m.Content).Append("</s>");
                }
                break;
            }
            default:
                foreach (var m in messages)
                    sb.Append(m.Role switch { "system" => "### System:\n", "assistant" => "### Assistant:\n", _ => "### User:\n" }).Append(m.Content).Append("\n\n");
                sb.Append("### Assistant:\n");
                break;
        }
        return sb.ToString();
    }
}
