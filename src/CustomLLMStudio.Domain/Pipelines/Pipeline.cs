using CustomLLMStudio.Domain.Common;

namespace CustomLLMStudio.Domain.Pipelines;

/// <summary>Multi-agent orchestration kinds, after AgentScope's pipelines.</summary>
public enum PipelineKind
{
    /// <summary>A leader routes each request to the member agent whose mission fits it (TeamPipeline).</summary>
    Team,
    /// <summary>A standard operating procedure: fixed steps, each the output of the previous (SOP).</summary>
    Sequential,
    /// <summary>An executor agent works until a verifier agent's structured verdict says the goal is met (GoalPipeline).</summary>
    Goal
}

/// <summary>
/// A named multi-agent pipeline. Members are existing agents and each one still enforces its own
/// scope and ceiling; the pipeline cannot grant a member anything it doesn't already have.
/// </summary>
public sealed class Pipeline : TenantEntity
{
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string OwnerAccountId { get; set; } = string.Empty;
    public PipelineKind Kind { get; set; } = PipelineKind.Team;

    /// <summary>Member agent ids, in order (Sequential: step order; Goal: [executor, verifier]).</summary>
    public List<string> AgentIds { get; set; } = new();

    /// <summary>Sequential: per-step instruction templates; "{input}" is replaced by the previous output.</summary>
    public List<string> StepPrompts { get; set; } = new();

    public int MaxIterations { get; set; } = 3;
}
