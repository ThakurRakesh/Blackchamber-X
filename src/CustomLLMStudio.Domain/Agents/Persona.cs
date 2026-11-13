using CustomLLMStudio.Domain.Common;
using CustomLLMStudio.Domain.Security;

namespace CustomLLMStudio.Domain.Agents;

/// <summary>
/// A reusable persona template imported from Agency Agents markdown definitions.
/// Can be installed into the Studio as a fully governed, scope-checked agent.
/// </summary>
public sealed class PersonaTemplate : TenantEntity
{
    public string Slug { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Author { get; set; } = "Custom LLM Studio";
    public string Version { get; set; } = "1.0.0";
    public ClassificationLevel ClassificationCeiling { get; set; } = ClassificationLevel.Unclassified;
    public ScopeMode ScopeMode { get; set; } = ScopeMode.EvidenceOnly;
    public string Instructions { get; set; } = string.Empty;
    public string RawMarkdown { get; set; } = string.Empty;
    public string AllowedToolsJson { get; set; } = "[]";
    public string AllowedTopicsJson { get; set; } = "[]";
    public string BlockedTopicsJson { get; set; } = "[]";
    public double MinEvidenceScore { get; set; } = 0.25;
    public int MaxOutputTokens { get; set; } = 512;
    public double Temperature { get; set; } = 0.2;
    public int InstallCount { get; set; }
    public string? LastInstalledAgentId { get; set; }

    public SecurityLabel CeilingLabel => SecurityLabel.Of(ClassificationCeiling);
}
