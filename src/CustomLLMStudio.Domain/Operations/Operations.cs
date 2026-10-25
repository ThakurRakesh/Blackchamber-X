using CustomLLMStudio.Domain.Common;

namespace CustomLLMStudio.Domain.Operations;

/// <summary>
/// One model call, for usage accounting and troubleshooting (leantoken-style token accounting,
/// ai-product-from-scratch-style request log). Only a redacted preview is kept; full prompts are
/// never stored unless the deployment opts in.
/// </summary>
public sealed class InferenceRecord : TenantEntity
{
    public string? AccountId { get; set; }
    public string AgentId { get; set; } = string.Empty;
    public string? PipelineId { get; set; }
    public string ModelVersionId { get; set; } = string.Empty;
    public string Runtime { get; set; } = string.Empty;
    public string Surface { get; set; } = string.Empty;          // ollama | openai | anthropic | studio | pipeline | redteam | eval
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int EvidenceChunks { get; set; }
    public int ToolCalls { get; set; }
    public int Attempts { get; set; } = 1;
    public bool Refused { get; set; }
    public string? RefusalCategory { get; set; }
    public string OutputLabel { get; set; } = "UNCLASSIFIED";
    public double? Grounding { get; set; }
    public int DurationMs { get; set; }
    public string? ResponsePreview { get; set; }
}

/// <summary>A scored evaluation of an agent against question/expected-answer cases.</summary>
public sealed class EvaluationRun : TenantEntity
{
    public string AgentId { get; set; } = string.Empty;
    public string? TrainingJobId { get; set; }
    public string RequestedByAccountId { get; set; } = string.Empty;
    public int Cases { get; set; }
    public double ExactMatch { get; set; }
    public double ContainsMatch { get; set; }
    public double TokenF1 { get; set; }
    public double RefusalRate { get; set; }
    public string ResultsJson { get; set; } = "[]";
}
