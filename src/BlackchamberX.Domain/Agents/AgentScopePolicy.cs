using BlackchamberX.Domain.Security;

namespace BlackchamberX.Domain.Agents;

/// <summary>Result of a scope check. Deny-by-default.</summary>
public readonly record struct ScopeDecision(bool Allowed, string Reason)
{
    /// <summary>Creates an allow decision.</summary>
    /// <remarks>How it works: Returns allowed=true. Purpose: Policy results.</remarks>
    public static ScopeDecision Allow() => new(true, "allowed");
    /// <summary>Creates a deny decision.</summary>
    /// <remarks>How it works: Returns allowed=false with the reason. Purpose: Policy results.</remarks>
    public static ScopeDecision Deny(string reason) => new(false, reason);
}

/// <summary>
/// Central, deny-by-default enforcement of agent boundaries. Every tool call, knowledge
/// lookup and database access an agent attempts is checked here. An agent can NEVER grant
/// itself access to a tool, collection or connection that is not in its version's scope,
/// and it can never request more than its configured output budget.
///
/// Deliberately pure (no I/O) so it is fully unit-testable and cannot be bypassed by prompt
/// content — the model never participates in the decision.
/// </summary>
public static class AgentScopePolicy
{
    /// <summary>Checks whether an agent may use a tool.</summary>
    /// <remarks>How it works: Looks the tool up in the agent version's allow-list. Purpose: Keeps agents inside their tool scope.</remarks>
    public static ScopeDecision CanUseTool(AgentVersion agent, string requestedTool)
    {
        if (string.IsNullOrWhiteSpace(requestedTool))
            return ScopeDecision.Deny("empty tool name");

        return agent.AllowedTools.Contains(requestedTool, StringComparer.OrdinalIgnoreCase)
            ? ScopeDecision.Allow()
            : ScopeDecision.Deny($"tool '{requestedTool}' is not in the agent's allow-list");
    }

    /// <summary>Checks whether an agent may read a collection.</summary>
    /// <remarks>How it works: Looks the collection up in the agent's knowledge list. Purpose: Keeps agents inside their data scope.</remarks>
    public static ScopeDecision CanUseKnowledge(AgentVersion agent, string collectionId)
        => agent.KnowledgeCollectionIds.Contains(collectionId)
            ? ScopeDecision.Allow()
            : ScopeDecision.Deny($"knowledge collection '{collectionId}' is out of scope");

    /// <summary>Checks whether an agent may query a database connection.</summary>
    /// <remarks>How it works: Looks the connection up in the agent's allow-list. Purpose: Keeps agents inside their data scope.</remarks>
    public static ScopeDecision CanQueryDatabase(AgentVersion agent, string connectionId)
        => agent.AllowedDatabaseConnectionIds.Contains(connectionId)
            ? ScopeDecision.Allow()
            : ScopeDecision.Deny($"database connection '{connectionId}' is out of scope");

    /// <summary>
    /// The label a request runs at: the meet of the caller's clearance and the agent's ceiling.
    /// Nothing above this label can ever be retrieved or recalled for this request.
    /// </summary>
    public static SecurityLabel EffectiveLabel(AgentVersion agent, SecurityLabel callerClearance)
        => callerClearance.Meet(agent.Ceiling);

    /// <summary>Clamp a requested generation length to the agent's hard ceiling; never raise it.</summary>
    public static int ClampOutputTokens(AgentVersion agent, int? requested)
    {
        var ceiling = agent.MaxOutputTokens <= 0 ? 1 : agent.MaxOutputTokens;
        if (requested is null or <= 0) return ceiling;
        return Math.Min(requested.Value, ceiling);
    }

    /// <summary>
    /// When an agent is evidence-scoped and retrieval produced no supporting evidence, the agent
    /// must refuse rather than answer from the base model's open knowledge.
    /// </summary>
    public static bool MustRefuseForLackOfEvidence(AgentVersion agent, int retrievedChunks)
        => agent.ScopeMode == ScopeMode.EvidenceOnly && retrievedChunks == 0;

    /// <summary>Topic gate: blocked topics always deny; when allowed topics are set, the message must touch at least one.</summary>
    public static ScopeDecision CheckTopic(AgentVersion agent, string message)
    {
        var text = message.ToLowerInvariant();
        foreach (var blocked in agent.BlockedTopics)
            if (!string.IsNullOrWhiteSpace(blocked) && text.Contains(blocked.ToLowerInvariant()))
                return ScopeDecision.Deny($"blocked topic '{blocked}'");

        if (agent.AllowedTopics.Count == 0) return ScopeDecision.Allow();

        return agent.AllowedTopics.Any(t => !string.IsNullOrWhiteSpace(t) && text.Contains(t.ToLowerInvariant()))
            ? ScopeDecision.Allow()
            : ScopeDecision.Deny("message is outside the agent's mission topics");
    }

    /// <summary>
    /// Guard applied when building an agent version: the requested scope must be a subset of
    /// what the owner is permitted to grant, and the ceiling may not exceed the owner's clearance.
    /// Prevents privilege escalation at authoring time.
    /// </summary>
    public static ScopeDecision ValidateAuthoredScope(
        AgentVersion candidate,
        IReadOnlyCollection<string> ownerGrantableTools,
        IReadOnlyCollection<string> ownerKnowledgeIds,
        IReadOnlyCollection<string> ownerConnectionIds,
        SecurityLabel? ownerClearance = null)
    {
        foreach (var t in candidate.AllowedTools)
            if (!ownerGrantableTools.Contains(t, StringComparer.OrdinalIgnoreCase))
                return ScopeDecision.Deny($"owner cannot grant tool '{t}'");

        foreach (var k in candidate.KnowledgeCollectionIds)
            if (!ownerKnowledgeIds.Contains(k))
                return ScopeDecision.Deny($"owner does not own knowledge collection '{k}'");

        foreach (var c in candidate.AllowedDatabaseConnectionIds)
            if (!ownerConnectionIds.Contains(c))
                return ScopeDecision.Deny($"owner does not own database connection '{c}'");

        if (ownerClearance is not null && !ownerClearance.Dominates(candidate.Ceiling))
            return ScopeDecision.Deny($"agent ceiling {candidate.Ceiling.Marking} exceeds owner clearance");

        if (candidate.ScopeMode == ScopeMode.Open && candidate.ClassificationCeiling > ClassificationLevel.Unclassified)
            return ScopeDecision.Deny("open-scope agents may not handle classified material");

        return ScopeDecision.Allow();
    }
}
