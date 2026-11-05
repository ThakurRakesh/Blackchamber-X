using CustomLLMStudio.Domain.Common;
using CustomLLMStudio.Domain.Security;

namespace CustomLLMStudio.Domain.Knowledge;

public enum CodeSymbolKind
{
    Class,
    Interface,
    Struct,
    Record,
    Enum,
    Method,
    Function,
    Property,
    Field,
    Module
}

public enum CodeEdgeKind
{
    Calls,
    References,
    Implements,
    Extends
}

/// <summary>
/// A code symbol (class, function, method, struct) indexed for agent code intelligence (codebase-memory-mcp).
/// </summary>
public sealed class CodeSymbol : TenantEntity
{
    public string WorkspaceName { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public CodeSymbolKind Kind { get; set; }
    public string Language { get; set; } = string.Empty; // csharp, typescript, javascript, python, go
    public string? ContainerSymbol { get; set; }
    public string Signature { get; set; } = string.Empty;
    public string? DocComment { get; set; }
    public int StartLine { get; set; }
    public int EndLine { get; set; }
    public ClassificationLevel Classification { get; set; } = ClassificationLevel.Unclassified;
    public string CompartmentsCsv { get; set; } = string.Empty;

    public SecurityLabel Label => SecurityLabel.Of(Classification,
        string.IsNullOrWhiteSpace(CompartmentsCsv) ? Array.Empty<string>() : CompartmentsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>
/// A relationship or call edge between symbols (e.g. Method A calls Method B).
/// </summary>
public sealed class CodeEdge : TenantEntity
{
    public string WorkspaceName { get; set; } = string.Empty;
    public string FromSymbol { get; set; } = string.Empty;
    public string ToSymbol { get; set; } = string.Empty;
    public CodeEdgeKind Kind { get; set; }
    public string RelativePath { get; set; } = string.Empty;
    public int LineNumber { get; set; }
}

/// <summary>
/// Tracks indexed source files for incremental updates.
/// </summary>
public sealed class CodeIndexedFile : TenantEntity
{
    public string WorkspaceName { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public DateTime LastModifiedUtc { get; set; }
    public int SymbolCount { get; set; }
}
