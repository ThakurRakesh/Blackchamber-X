using CustomLLMStudio.Domain.Common;
using CustomLLMStudio.Domain.Security;

namespace CustomLLMStudio.Domain.Models;

public enum ModelFormat { Gguf, Onnx, SafeTensors, NativeGpt, OllamaTag, Unknown }

public enum ValidationStatus { Pending, Valid, Invalid }

public static class RuntimeNames
{
    /// <summary>Studio's built-in C# transformer runtime (models trained from scratch here).</summary>
    public const string Native = "native";
    /// <summary>A local Ollama server (GGUF models, including Soup-exported fine-tunes).</summary>
    public const string Ollama = "ollama";
}

/// <summary>A registered model (base or trained). Weights live on disk, referenced by path + hash.</summary>
public sealed class ModelArtifact : TenantEntity
{
    public string Name { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string? BaseModelId { get; set; }     // set when this was trained from another model
    public bool IsTrained { get; set; }
}

/// <summary>Immutable once validated.</summary>
public sealed class ModelVersion : TenantEntity
{
    public string ModelArtifactId { get; set; } = string.Empty;
    public int VersionNo { get; set; }
    public ModelFormat Format { get; set; } = ModelFormat.Unknown;

    /// <summary>For native/GGUF: file path. For Ollama: the Ollama model tag (e.g. "llama3.2:3b").</summary>
    public string FilePath { get; set; } = string.Empty;
    public string Sha512 { get; set; } = string.Empty;
    public string Runtime { get; set; } = RuntimeNames.Ollama;
    public int ContextLength { get; set; } = 4096;
    public long FileSizeBytes { get; set; }
    public long EstimatedRamBytes { get; set; }
    public ValidationStatus ValidationStatus { get; set; } = ValidationStatus.Pending;
    public string? ValidationError { get; set; }

    /// <summary>Only promoted versions may be assigned to published agents.</summary>
    public bool Promoted { get; set; }

    /// <summary>
    /// A trained model inherits the label of its training data: weights can leak what they were
    /// trained on, so a model trained on SECRET data is itself SECRET.
    /// </summary>
    public ClassificationLevel Classification { get; set; } = ClassificationLevel.Unclassified;
    public List<string> Compartments { get; set; } = new();
    public SecurityLabel Label => SecurityLabel.Of(Classification, Compartments);
}
