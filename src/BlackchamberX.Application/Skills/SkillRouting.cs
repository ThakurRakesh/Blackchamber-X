using System.Text.RegularExpressions;
using BlackchamberX.Domain.Agents;
using BlackchamberX.Domain.Security;

namespace BlackchamberX.Application.Skills;

/// <summary>
/// One routing rule, in the format of reverse-skill's skills/config/routing.json
/// (github.com/zhaoxuya520/reverse-skill, MIT): a rule matches a request by keywords/regex and
/// routes it to a skill (here: a Studio tool). Rules that need authorization are only routable for
/// agents that explicitly allow that tool.
/// </summary>
public sealed class SkillRule
{
    public string Id { get; set; } = string.Empty;
    public string Skill { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int Priority { get; set; } = 100;
    public List<string> Keywords { get; set; } = new();
    public List<string> Regex { get; set; } = new();
    public bool RequiresAuthorization { get; set; }
}

public sealed class SkillRoutingTable
{
    public string Version { get; set; } = "1";
    public List<SkillRule> Rules { get; set; } = new();
}

public sealed record SkillRoute(SkillRule Rule, double Score);

/// <summary>Deterministic router: no model involvement, so a prompt can't talk its way into a tool.</summary>
public sealed class SkillRouter
{
    private readonly SkillRoutingTable _table;
    private readonly Dictionary<string, Regex[]> _compiled;

    /// <summary>Creates the skill router.</summary>
    /// <remarks>How it works: Stores its dependencies (table). Purpose: Created by dependency injection or by its owner.</remarks>
    public SkillRouter(SkillRoutingTable table)
    {
        _table = table;
        _compiled = table.Rules.ToDictionary(r => r.Id,
            r => r.Regex.Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.Compiled)).ToArray());
    }

    public IReadOnlyList<SkillRule> Rules => _table.Rules;

    /// <summary>Routes a message to at most <paramref name="max"/> skills that the agent is allowed to use.</summary>
    public IReadOnlyList<SkillRoute> Route(string message, AgentVersion agent, int max = 2)
    {
        var text = message.ToLowerInvariant();
        var routes = new List<SkillRoute>();
        foreach (var rule in _table.Rules)
        {
            if (!AgentScopePolicy.CanUseTool(agent, rule.Skill).Allowed) continue;

            double score = 0;
            foreach (var k in rule.Keywords)
                if (text.Contains(k.ToLowerInvariant())) score += 1;
            foreach (var rx in _compiled[rule.Id])
                if (rx.IsMatch(message)) score += 2;
            if (score > 0) routes.Add(new SkillRoute(rule, score + (1000 - rule.Priority) / 1000.0));
        }
        return routes.OrderByDescending(r => r.Score).Take(max).ToList();
    }
}

public sealed record ToolInvocation(
    string OrganizationId,
    string? AccountId,
    AgentVersion Agent,
    string Message,
    SecurityLabel EffectiveLabel);

public sealed record ToolResult(bool Success, string Output, string Source, SecurityLabel Label)
{
    /// <summary>Creates a failed tool result.</summary>
    /// <remarks>How it works: Sets ok=false, the reason and an Unclassified label. Purpose: Uniform error shape for tools.</remarks>
    public static ToolResult Fail(string source, string reason) => new(false, reason, source, SecurityLabel.Unclassified);
}

/// <summary>An allow-listed capability an agent may invoke. Tools never execute model-written code.</summary>
public interface ITool
{
    string Name { get; }
    string Description { get; }
    Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default);
}
