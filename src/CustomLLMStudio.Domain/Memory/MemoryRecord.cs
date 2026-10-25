using CustomLLMStudio.Domain.Common;
using CustomLLMStudio.Domain.Security;

namespace CustomLLMStudio.Domain.Memory;

public enum MemoryKind { Conversation, Fact, Summary, TrainingExample }

/// <summary>
/// A persistent memory item for an agent (mem0-style): durable facts, conversation summaries and
/// curated training examples, each embedded for recall. Scoped per agent AND per account, and
/// labelled with the highest classification of the material it was derived from (no write-down).
/// </summary>
public sealed class MemoryRecord : TenantEntity
{
    public string AgentId { get; set; } = string.Empty;
    public string? AccountId { get; set; }
    public string? SessionId { get; set; }
    public MemoryKind Kind { get; set; } = MemoryKind.Conversation;
    public string Content { get; set; } = string.Empty;
    public string ContentSha256 { get; set; } = string.Empty;
    public float[] Embedding { get; set; } = Array.Empty<float>();
    public double Importance { get; set; } = 0.5;
    public int Revision { get; set; } = 1;
    public bool Deleted { get; set; }

    public ClassificationLevel Classification { get; set; } = ClassificationLevel.Unclassified;
    public List<string> Compartments { get; set; } = new();
    public SecurityLabel Label => SecurityLabel.Of(Classification, Compartments);
}

public sealed record RecalledMemory(string Id, string Content, MemoryKind Kind, double Score);

/// <summary>mem0's memory-update decisions.</summary>
public enum MemoryOperation { Add, Update, Delete, None }
