using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Infrastructure.Security;

namespace BlackchamberX.Infrastructure.Runtime;

public sealed class AnthropicOptions
{
    public string BaseUrl { get; set; } = "https://api.anthropic.com";
    /// <summary>Should be an enc: value (AES-256-GCM) or raw key in environment.</summary>
    public string ApiKey { get; set; } = string.Empty;
    public string DefaultModel { get; set; } = "claude-3-5-sonnet-20241022";
    public string Version { get; set; } = "2023-06-01";
}

/// <summary>
/// Optional remote Claude model runtime for Unclassified agents.
/// Gated strictly by IEgressPolicy: disabled in air-gapped mode, and only permitted
/// if api.anthropic.com is explicitly allow-listed by the administrator.
/// Classified agents are forbidden from using this remote runtime.
/// </summary>
public sealed class AnthropicModelRuntime : IModelRuntime
{
    public const string RuntimeName = "anthropic";
    private readonly AnthropicOptions _options;
    private readonly IEgressPolicy _egress;
    private readonly ISecretProtector _protector;
    private readonly HttpClient _http;

    /// <summary>Creates the anthropic model runtime.</summary>
    /// <remarks>How it works: Stores its dependencies (options, egress, protector, http). Purpose: Created by dependency injection or by its owner.</remarks>
    public AnthropicModelRuntime(AnthropicOptions options, IEgressPolicy egress, ISecretProtector protector, HttpClient? http = null)
    {
        _options = options;
        _egress = egress;
        _protector = protector;
        _http = http ?? new HttpClient();
    }

    public string Name => RuntimeName;

    /// <summary>Checks the Anthropic runtime may be used.</summary>
    /// <remarks>How it works: Needs an API key and an allowed egress host. Purpose: Optional cloud runtime.</remarks>
    public Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        var targetUri = new Uri(_options.BaseUrl);
        if (!_egress.IsAllowed(targetUri)) return Task.FromResult(false);
        var key = ResolveApiKey();
        return Task.FromResult(!string.IsNullOrWhiteSpace(key));
    }

    /// <summary>Generates text with the Anthropic Messages API.</summary>
    /// <remarks>How it works: Builds the request and streams text deltas. Purpose: Optional cloud runtime.</remarks>
    public async IAsyncEnumerable<string> GenerateAsync(GenerationRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var targetUri = new Uri(_options.BaseUrl);
        if (!_egress.IsAllowed(targetUri))
        {
            throw new InvalidOperationException(
                "Remote Claude runtime is blocked by egress policy (air-gapped mode active or api.anthropic.com not allow-listed).");
        }

        var apiKey = ResolveApiKey();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Anthropic API key is not configured or could not be decrypted.");
        }

        var messagesPayload = new JsonArray();
        string? systemPrompt = null;

        foreach (var msg in request.Messages)
        {
            if (msg.Role.Equals("system", StringComparison.OrdinalIgnoreCase))
            {
                systemPrompt = msg.Content;
            }
            else
            {
                messagesPayload.Add(new JsonObject
                {
                    ["role"] = msg.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user",
                    ["content"] = msg.Content
                });
            }
        }

        var payload = new JsonObject
        {
            ["model"] = !string.IsNullOrWhiteSpace(request.ModelRef) && !request.ModelRef.Equals(RuntimeName, StringComparison.OrdinalIgnoreCase)
                ? request.ModelRef
                : _options.DefaultModel,
            ["messages"] = messagesPayload,
            ["max_tokens"] = request.MaxOutputTokens > 0 ? request.MaxOutputTokens : 512,
            ["temperature"] = request.Temperature,
            ["stream"] = false
        };

        if (!string.IsNullOrWhiteSpace(systemPrompt))
        {
            payload["system"] = systemPrompt;
        }

        var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl.TrimEnd('/')}/v1/messages")
        {
            Content = new StringContent(payload.ToJsonString(), System.Text.Encoding.UTF8, "application/json")
        };
        httpRequest.Headers.Add("x-api-key", apiKey);
        httpRequest.Headers.Add("anthropic-version", _options.Version);

        using var response = await _http.SendAsync(httpRequest, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Anthropic API call failed ({(int)response.StatusCode}): {body}");
        }

        var doc = JsonNode.Parse(body);
        if (doc?["content"] is JsonArray contentArr)
        {
            foreach (var item in contentArr)
            {
                if ((string?)item?["type"] == "text")
                {
                    var text = (string?)item?["text"] ?? "";
                    if (!string.IsNullOrEmpty(text))
                    {
                        yield return text;
                    }
                }
            }
        }
    }

    /// <summary>Reads the API key.</summary>
    /// <remarks>How it works: Decrypts enc: values. Purpose: Secrets stay encrypted in config.</remarks>
    private string ResolveApiKey()
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey)) return string.Empty;
        return _options.ApiKey.StartsWith("enc:", StringComparison.Ordinal)
            ? _protector.Unprotect(_options.ApiKey)
            : _options.ApiKey;
    }
}
