using CustomLLMStudio.Domain.Common;
using CustomLLMStudio.Domain.Security;

namespace CustomLLMStudio.Domain.Training;

/// <summary>
/// Training methods. <see cref="Scratch"/> trains a new model from random weights with the
/// Studio's built-in C# trainer; the others are post-training methods run by the Soup sidecar
/// (github.com/MakazhanAlpamys/Soup), whose task names they mirror.
/// </summary>
public enum TrainingMethod { Scratch, Sft, Lora, Dpo, Orpo, Simpo, Kto, Grpo, Ppo, Ipo, Pretrain }

public enum TrainingStatus { Pending, Running, Succeeded, Failed, Cancelled, AwaitingApproval, Promoted, Rejected }

public sealed class TrainingDataset : TenantEntity
{
    public string Name { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;   // .txt for scratch, .jsonl for Soup
    public string Format { get; set; } = "text";            // text | alpaca | sharegpt | chatml | dpo | kto
    public int RecordCount { get; set; }
    public string ContentSha384 { get; set; } = string.Empty;

    /// <summary>A dataset may not be used for training until a reviewer marks it privacy/approval reviewed.</summary>
    public bool PrivacyReviewed { get; set; }
    public string? ReviewedByAccountId { get; set; }

    public ClassificationLevel Classification { get; set; } = ClassificationLevel.Unclassified;
    public List<string> Compartments { get; set; } = new();
    public SecurityLabel Label => SecurityLabel.Of(Classification, Compartments);
}

/// <summary>
/// A training/fine-tuning run. The Studio owns the job record, versioning, two-person approval
/// gate and evaluation; weights are produced by the native trainer or the Soup sidecar.
/// </summary>
public sealed class TrainingJob : TenantEntity
{
    public string? BaseModelVersionId { get; set; }          // null for Scratch
    public string DatasetId { get; set; } = string.Empty;
    public string OutputModelName { get; set; } = string.Empty;
    public TrainingMethod Method { get; set; } = TrainingMethod.Scratch;
    public string RequestedByAccountId { get; set; } = string.Empty;

    // ---- Soup knobs (layer streaming bounds VRAM to one decoder layer) ----
    public bool LayerStreaming { get; set; } = true;
    public string Quantization { get; set; } = "4bit";
    public double LearningRate { get; set; } = 2e-4;
    public int Epochs { get; set; } = 1;
    public int LoraRank { get; set; } = 16;

    // ---- native scratch knobs ----
    public int Layers { get; set; } = 2;
    public int EmbeddingDim { get; set; } = 64;
    public int Heads { get; set; } = 4;
    public int ContextLength { get; set; } = 64;
    public int VocabSize { get; set; } = 512;
    public int Steps { get; set; } = 300;
    public int Seed { get; set; } = 1337;

    public TrainingStatus Status { get; set; } = TrainingStatus.Pending;
    public string? OutputModelPath { get; set; }
    public string? OutputModelVersionId { get; set; }
    public string? Log { get; set; }
    public double? FinalLoss { get; set; }
    public double? EvalScore { get; set; }
    public DateTime? StartedUtc { get; set; }
    public DateTime? FinishedUtc { get; set; }

    /// <summary>A trained artifact is only promoted after approval by a DIFFERENT privileged account (two-person integrity).</summary>
    public string? ApprovedByAccountId { get; set; }
}
