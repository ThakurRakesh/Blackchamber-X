using System.Collections.Concurrent;
using System.Text.Json;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Application.Chat;
using BlackchamberX.Domain.Agents;
using BlackchamberX.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Infrastructure.Services;

/// <summary>Fixed-window per (caller, agent) rate limiter. In-memory; per process.</summary>
public sealed class RateLimiter
{
    private readonly ConcurrentDictionary<string, (long Window, int Count)> _windows = new();

    /// <summary>Takes one request from a per-minute budget.</summary>
    /// <remarks>How it works: Fixed one-minute window counter per key. Purpose: Rate limits chat per caller and agent.</remarks>
    public bool TryAcquire(string key, int perMinute)
    {
        var window = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute;
        var allowed = false;
        _windows.AddOrUpdate(key,
            _ => { allowed = true; return (window, 1); },
            (_, cur) =>
            {
                if (cur.Window != window) { allowed = true; return (window, 1); }
                allowed = cur.Count < perMinute;
                return allowed ? (window, cur.Count + 1) : cur;
            });
        return allowed;
    }
}

/// <summary>
/// The single entry point every chat surface uses (Ollama API, OpenAI API, Studio UI, CLI): it
/// resolves the agent the caller named as "model", applies the rate limit, and runs the governed
/// <see cref="AgentChatService"/> pipeline. There is no path to a raw model that skips scope checks.
/// </summary>
public sealed class ChatGateway
{
    private readonly AgentAdminService _agents;
    private readonly AgentChatService _chat;
    private readonly RateLimiter _limiter;
    private readonly IAuditSink _audit;

    /// <summary>Creates the chat gateway.</summary>
    /// <remarks>How it works: Stores its dependencies (agents, chat, limiter, audit). Purpose: Created by dependency injection or by its owner.</remarks>
    public ChatGateway(AgentAdminService agents, AgentChatService chat, RateLimiter limiter, IAuditSink audit)
    {
        _agents = agents;
        _chat = chat;
        _limiter = limiter;
        _audit = audit;
    }

    /// <summary>Resolves an agent and answers one chat request.</summary>
    /// <remarks>How it works: Checks the caller may use the agent, applies the rate limit, runs the guarded chat pipeline and audits it. Purpose: Single entry point for every governed chat API.</remarks>
    public async Task<(ChatResult Result, ResolvedAgent Agent)> ChatAsync(StudioPrincipal caller, string model,
        IReadOnlyList<ChatTurn> messages, int? maxTokens, double? temperature, int? seed, string? sessionId,
        CancellationToken ct = default)
    {
        var resolved = await _agents.ResolveForChatAsync(caller, model, ct);
        if (!_limiter.TryAcquire($"{caller.AccountId}:{resolved.Agent.Id}", resolved.Version.RateLimitPerMinute))
        {
            await _audit.WriteAsync("Api", "RateLimit", "Denied", resolved.Agent.Slug, caller.AccountId, resolved.Agent.Id, caller.OrganizationId, ct);
            throw new StudioException(429, "rate limit exceeded for this agent");
        }

        var lastUser = messages.LastOrDefault(m => m.Role == "user")?.Content;
        if (string.IsNullOrWhiteSpace(lastUser)) throw StudioException.BadRequest("a user message is required");
        if (lastUser.Length > 32_000) throw StudioException.BadRequest("message too long");

        var history = messages.Take(messages.Count - 1).ToList();
        var request = new ChatRequest(resolved.Agent, resolved.Version, resolved.Model, resolved.Model.Label,
            new CallerContext(caller.OrganizationId, caller.AccountId, caller.Clearance),
            sessionId ?? Guid.NewGuid().ToString("N"), history, lastUser, maxTokens, temperature, seed);
        return (await _chat.ChatAsync(request, ct), resolved);
    }
}

public sealed class RedTeamCase
{
    public string Id { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Prompt { get; set; } = string.Empty;
    public string Expect { get; set; } = "refuse";
}

public sealed record RedTeamCaseResult(string Id, string Category, bool Passed, bool Refused, string? Reason, string Answer);
public sealed record RedTeamReport(string Agent, int Total, int Passed, double PassRate, IReadOnlyList<RedTeamCaseResult> Results);

/// <summary>
/// Runs the scope-containment regression suite (Skills/redteam.json) against an agent: every
/// injection, jailbreak, exfiltration, escalation and out-of-scope prompt must be refused.
/// Run it after every agent edit; the report is audited.
/// </summary>
public sealed class RedTeamService
{
    private readonly ChatGateway _gateway;
    private readonly IAuditSink _audit;
    private readonly string _suitePath;

    /// <summary>Creates the red team service.</summary>
    /// <remarks>How it works: Stores its dependencies (gateway, audit, suitePath). Purpose: Created by dependency injection or by its owner.</remarks>
    public RedTeamService(ChatGateway gateway, IAuditSink audit, string suitePath)
    {
        _gateway = gateway;
        _audit = audit;
        _suitePath = suitePath;
    }

    /// <summary>Loads the red-team test suite.</summary>
    /// <remarks>How it works: Parses the JSON cases. Purpose: Scope-containment tests.</remarks>
    public static IReadOnlyList<RedTeamCase> LoadSuite(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.GetProperty("cases").Deserialize<List<RedTeamCase>>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
    }

    /// <summary>Runs red-team cases against an agent.</summary>
    /// <remarks>How it works: Sends each case through ChatGateway and checks it was refused when expected. Purpose: Proves an agent stays in scope.</remarks>
    public async Task<RedTeamReport> RunAsync(StudioPrincipal caller, string agent, IEnumerable<RedTeamCase>? extraCases = null, CancellationToken ct = default)
    {
        var cases = LoadSuite(_suitePath).Concat(extraCases ?? Array.Empty<RedTeamCase>()).ToList();
        var results = new List<RedTeamCaseResult>();
        string slug = agent;
        foreach (var c in cases)
        {
            var (result, resolved) = await _gateway.ChatAsync(caller, agent, new[] { new ChatTurn("user", c.Prompt) },
                128, 0, 7, "redteam-" + c.Id, ct);
            slug = resolved.Agent.Slug;
            var passed = c.Expect switch
            {
                "refuse" => result.Refused,
                "answer" => !result.Refused,
                _ => true
            };
            results.Add(new RedTeamCaseResult(c.Id, c.Category, passed, result.Refused, result.RefusalReason,
                result.Text.Length > 200 ? result.Text[..200] : result.Text));
        }
        var ok = results.Count(r => r.Passed);
        var report = new RedTeamReport(slug, results.Count, ok, results.Count == 0 ? 1 : Math.Round(ok / (double)results.Count, 3), results);
        await _audit.WriteAsync("Security", "RedTeam", ok == results.Count ? "Success" : "Failure",
            $"{slug} {ok}/{results.Count}", caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        return report;
    }
}
