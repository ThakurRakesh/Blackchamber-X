using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Models;

namespace BlackchamberX.Infrastructure.Runtime;

public sealed class OllamaOptions
{
    public string BaseUrl { get; set; } = "http://127.0.0.1:11434";
    public string EmbeddingModel { get; set; } = "nomic-embed-text";
    /// <summary>When the server is unreachable: hashing embeddings + a clear notice instead of an exception.</summary>
    public bool AllowOfflineFallback { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 300;
}

/// <summary>
/// Talks to a local Ollama server (/api/chat). The egress policy is checked before every call, so
/// in air-gapped mode only a loopback Ollama is reachable.
/// </summary>
public sealed class OllamaModelRuntime : IModelRuntime
{
    public const string UnavailableNotice = "[no model runtime available: start Ollama or assign a native model to this agent]";

    private readonly HttpClient _http;
    private readonly OllamaOptions _options;
    private readonly IEgressPolicy _egress;

    /// <summary>Creates the ollama model runtime.</summary>
    /// <remarks>How it works: Stores its dependencies (http, options, egress). Purpose: Created by dependency injection or by its owner.</remarks>
    public OllamaModelRuntime(HttpClient http, OllamaOptions options, IEgressPolicy egress)
    {
        _http = http;
        _options = options;
        _egress = egress;
        _http.BaseAddress ??= new Uri(_options.BaseUrl);
        _http.Timeout = TimeSpan.FromSeconds(_options.TimeoutSeconds);
    }

    public string Name => RuntimeNames.Ollama;

    /// <summary>Checks an external Ollama server is reachable.</summary>
    /// <remarks>How it works: Respects the egress policy, calls /api/tags. Purpose: Optional external runtime.</remarks>
    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        if (!_egress.IsAllowed(_http.BaseAddress!)) return false;
        try
        {
            using var resp = await _http.GetAsync("/api/tags", ct);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    /// <summary>Generates text through an external Ollama server.</summary>
    /// <remarks>How it works: Posts /api/chat and streams the message deltas. Purpose: Optional external runtime.</remarks>
    public async IAsyncEnumerable<string> GenerateAsync(
        GenerationRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!_egress.IsAllowed(_http.BaseAddress!))
        {
            yield return "[blocked by egress policy: model runtime host is not allowed]";
            yield break;
        }

        var payload = new
        {
            model = request.ModelRef,
            stream = true,
            options = new { temperature = request.Temperature, num_predict = request.MaxOutputTokens, seed = request.Seed },
            messages = request.Messages.Select(m => new { role = m.Role, content = m.Content }).ToArray()
        };

        // C# can't yield inside catch: capture the failure, then yield outside
        HttpResponseMessage? resp = null;
        Exception? failure = null;
        try
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/chat") { Content = JsonContent.Create(payload) };
            resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            failure = ex;
        }

        if (failure is not null)
        {
            resp?.Dispose();
            if (!_options.AllowOfflineFallback) throw new InvalidOperationException("Ollama call failed", failure);
            yield return UnavailableNotice;
            yield break;
        }

        using (resp)
        await using (var stream = await resp!.Content.ReadAsStreamAsync(ct))
        using (var reader = new StreamReader(stream))
        {
            string? line;
            while ((line = await reader.ReadLineAsync(ct)) is not null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var chunk = JsonSerializer.Deserialize<OllamaChatChunk>(line);
                if (chunk?.Message?.Content is { Length: > 0 } content)
                    yield return content;
                if (chunk?.Done == true) break;
            }
        }
    }

    private sealed class OllamaChatChunk
    {
        [JsonPropertyName("message")] public OllamaMessage? Message { get; set; }
        [JsonPropertyName("done")] public bool Done { get; set; }
    }

    private sealed class OllamaMessage
    {
        [JsonPropertyName("role")] public string? Role { get; set; }
        [JsonPropertyName("content")] public string? Content { get; set; }
    }
}

/// <summary>Ollama embeddings with a deterministic offline fallback (hashing embedder).</summary>
public sealed class EmbeddingProvider : IEmbeddingProvider
{
    private readonly HttpClient _http;
    private readonly OllamaOptions _options;
    private readonly IEgressPolicy _egress;
    private DateTime _retryAfter = DateTime.MinValue;

    /// <summary>Creates the embedding provider.</summary>
    /// <remarks>How it works: Stores its dependencies (http, options, egress). Purpose: Created by dependency injection or by its owner.</remarks>
    public EmbeddingProvider(HttpClient http, OllamaOptions options, IEgressPolicy egress)
    {
        _http = http;
        _options = options;
        _egress = egress;
        _http.BaseAddress ??= new Uri(_options.BaseUrl);
    }

    /// <summary>When false, always use the hashing embedder (deterministic; used by tests and fully offline installs).</summary>
    public bool UseOllama { get; set; } = true;

    public string Name => UseOllama ? $"ollama:{_options.EmbeddingModel}" : "hashing";

    /// <summary>Embeds text.</summary>
    /// <remarks>How it works: Ollama embeddings when enabled and reachable, otherwise the in-house hashing embedder. Purpose: Retrieval always works offline.</remarks>
    public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        if (UseOllama && DateTime.UtcNow >= _retryAfter && _egress.IsAllowed(_http.BaseAddress!))
        {
            try
            {
                using var resp = await _http.PostAsJsonAsync("/api/embeddings", new { model = _options.EmbeddingModel, prompt = text }, ct);
                resp.EnsureSuccessStatusCode();
                var body = await resp.Content.ReadFromJsonAsync<EmbeddingResponse>(ct);
                if (body?.Embedding is { Length: > 0 }) return body.Embedding;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
            {
                if (!_options.AllowOfflineFallback) throw;
                // don't hammer a missing server: back off for a minute
                _retryAfter = DateTime.UtcNow.AddMinutes(1);
            }
        }
        return HashingEmbedder.Embed(text);
    }

    private sealed class EmbeddingResponse
    {
        [JsonPropertyName("embedding")] public float[]? Embedding { get; set; }
    }
}

/// <summary>Picks the runtime by the model version's Runtime name.</summary>
public sealed class RuntimeRouter : IRuntimeRouter
{
    private readonly Dictionary<string, IModelRuntime> _byName;

    /// <summary>Creates the runtime router.</summary>
    /// <remarks>How it works: Stores its dependencies (runtimes). Purpose: Created by dependency injection or by its owner.</remarks>
    public RuntimeRouter(IEnumerable<IModelRuntime> runtimes)
    {
        All = runtimes.ToList();
        _byName = All.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<IModelRuntime> All { get; }

    /// <summary>Picks the runtime for a model.</summary>
    /// <remarks>How it works: By the model's runtime name. Purpose: Agents use the right engine.</remarks>
    public IModelRuntime Resolve(ModelVersion model)
        => _byName.TryGetValue(model.Runtime, out var r)
            ? r
            : throw new InvalidOperationException($"no runtime registered for '{model.Runtime}'");
}
