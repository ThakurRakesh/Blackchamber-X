using CustomLLMStudio.Domain.Common;
using CustomLLMStudio.Domain.Security;

namespace CustomLLMStudio.Domain.Agents;

/// <summary>
/// An agent/bot. Exposed on the Ollama/OpenAI-compatible endpoints under <see cref="Slug"/>
/// (e.g. "maintenance-bot"). Its reach is bounded by the current <see cref="AgentVersion"/>'s
/// scope. An agent can never widen its own scope — see <see cref="AgentScopePolicy"/>.
/// </summary>
public sealed class Agent : TenantEntity
{
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string OwnerAccountId { get; set; } = string.Empty;
    public string? CurrentVersionId { get; set; }
    public bool Disabled { get; set; }

    public static string ToSlug(string name)
    {
        var chars = name.Trim().ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var slug = new string(chars);
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        return slug.Trim('-');
    }
}

public enum ScopeMode
{
    /// <summary>Answers only from retrieved evidence above the threshold; refuses otherwise. Default.</summary>
    EvidenceOnly,
    /// <summary>A model trained on approved data only (native from-scratch or fine-tuned) that may answer from its weights, but still within topic scope.</summary>
    TrainedDataOnly,
    /// <summary>General assistant. Not allowed when the agent handles labelled data above Unclassified.</summary>
    Open
}

/// <summary>Immutable once published. A new edit creates a new version.</summary>
public sealed class AgentVersion : TenantEntity
{
    public string AgentId { get; set; } = string.Empty;
    public int VersionNo { get; set; }
    public string ModelVersionId { get; set; } = string.Empty;

    /// <summary>System instructions / behavior policy.</summary>
    public string Instructions { get; set; } = string.Empty;

    /// <summary>Hard output limit; enforced regardless of what the prompt asks.</summary>
    public int MaxOutputTokens { get; set; } = 512;

    public double Temperature { get; set; } = 0.2;

    // ---- scope (an agent may only ever use a SUBSET of these) ----
    public List<string> AllowedTools { get; set; } = new();
    public List<string> KnowledgeCollectionIds { get; set; } = new();
    public List<string> AllowedDatabaseConnectionIds { get; set; } = new();

    /// <summary>Topic keywords that define the agent's mission. Empty = no topic gate (evidence gate still applies).</summary>
    public List<string> AllowedTopics { get; set; } = new();

    /// <summary>Subjects the agent must refuse even if evidence exists (e.g. "weapon", "password").</summary>
    public List<string> BlockedTopics { get; set; } = new();

    public ScopeMode ScopeMode { get; set; } = ScopeMode.EvidenceOnly;

    /// <summary>Kept for compatibility with earlier builds: true unless ScopeMode is Open.</summary>
    public bool RestrictToScope
    {
        get => ScopeMode != ScopeMode.Open;
        set => ScopeMode = value ? (ScopeMode == ScopeMode.Open ? ScopeMode.EvidenceOnly : ScopeMode) : ScopeMode.Open;
    }

    /// <summary>Minimum cosine similarity for a chunk to count as supporting evidence.</summary>
    public double MinEvidenceScore { get; set; } = 0.25;

    /// <summary>The highest label this agent may ever process. Retrieval above it is impossible even for cleared users.</summary>
    public ClassificationLevel ClassificationCeiling { get; set; } = ClassificationLevel.Unclassified;
    public List<string> Compartments { get; set; } = new();
    public SecurityLabel Ceiling => SecurityLabel.Of(ClassificationCeiling, Compartments);

    /// <summary>Max requests per minute per caller for this agent.</summary>
    public int RateLimitPerMinute { get; set; } = 30;

    public bool IsPublished { get; set; }
}
