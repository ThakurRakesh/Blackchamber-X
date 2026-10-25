using CustomLLMStudio.Domain.Common;
using CustomLLMStudio.Domain.Security;

namespace CustomLLMStudio.Domain.Knowledge;

public sealed class KnowledgeCollection : TenantEntity
{
    public string Name { get; set; } = string.Empty;
    public string OwnerAccountId { get; set; } = string.Empty;
    public int ActiveVersion { get; set; }

    /// <summary>Highest label of any document this collection may hold.</summary>
    public ClassificationLevel Classification { get; set; } = ClassificationLevel.Unclassified;
    public List<string> Compartments { get; set; } = new();

    public SecurityLabel Label => SecurityLabel.Of(Classification, Compartments);
}

public enum DocumentStatus { Pending, Processed, Failed, Quarantined }

public sealed class Document : TenantEntity
{
    public string CollectionId { get; set; } = string.Empty;
    public string SourceUri { get; set; } = string.Empty;
    public string ContentSha384 { get; set; } = string.Empty;
    public DocumentStatus Status { get; set; } = DocumentStatus.Pending;
    public string? StatusReason { get; set; }
    public int ChunkCount { get; set; }
    public int KnowledgeVersion { get; set; }

    public ClassificationLevel Classification { get; set; } = ClassificationLevel.Unclassified;
    public List<string> Compartments { get; set; } = new();
    public SecurityLabel Label => SecurityLabel.Of(Classification, Compartments);
}

/// <summary>One retrievable chunk with its embedding, provenance and security label.</summary>
public sealed class KnowledgeChunk : TenantEntity
{
    public string CollectionId { get; set; } = string.Empty;
    public string DocumentId { get; set; } = string.Empty;
    public string SourceUri { get; set; } = string.Empty;
    public int Ordinal { get; set; }
    public string Text { get; set; } = string.Empty;
    public float[] Embedding { get; set; } = Array.Empty<float>();
    public int KnowledgeVersion { get; set; }

    public ClassificationLevel Classification { get; set; } = ClassificationLevel.Unclassified;
    public List<string> Compartments { get; set; } = new();
    public SecurityLabel Label => SecurityLabel.Of(Classification, Compartments);
}

/// <summary>A retrieved chunk plus its similarity score and label, returned to the agent as cited evidence.</summary>
public sealed record RetrievedChunk(string DocumentId, string SourceUri, string Text, double Score, SecurityLabel Label, float[]? Embedding = null);
