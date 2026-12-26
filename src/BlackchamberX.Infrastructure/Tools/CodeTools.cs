using System.Text.RegularExpressions;
using BlackchamberX.Application.Skills;
using BlackchamberX.Domain.Security;
using BlackchamberX.Infrastructure.Knowledge;

namespace BlackchamberX.Infrastructure.Tools;

public sealed class CodeSymbolsTool(WorkspaceOptions options, CodebaseMemoryService memory) : WorkspaceToolBase(options)
{
    public override string Name => "code.symbols";
    public override string Description => "Finds code symbols (classes, functions, methods) in indexed workspaces. Input: query [in workspace]";

    /// <summary>Searches code symbols for an agent.</summary>
    /// <remarks>How it works: Queries the code graph within the agent's clearance. Purpose: Code questions answered from the index.</remarks>
    public override async Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var msg = invocation.Message.Trim();
        var wsMatch = Regex.Match(msg, @"\s+in\s+([A-Za-z0-9_\-]+)$", RegexOptions.IgnoreCase);
        string? targetWs = null;
        if (wsMatch.Success)
        {
            targetWs = wsMatch.Groups[1].Value;
            msg = msg[..wsMatch.Index].Trim();
        }

        var symbols = await memory.SearchSymbolsAsync(msg, invocation.EffectiveLabel, targetWs, ct);
        if (symbols.Count == 0)
            return new ToolResult(true, $"No code symbols found matching '{msg}'.", "code-index", invocation.EffectiveLabel);

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Found {symbols.Count} symbol(s) for '{msg}':");
        foreach (var s in symbols.Take(25))
        {
            sb.AppendLine($"- {s.Kind} {s.Name} ({s.Language}) in {s.WorkspaceName}:{s.RelativePath}#L{s.StartLine}");
            if (!string.IsNullOrEmpty(s.Signature)) sb.AppendLine($"    `{s.Signature}`");
        }
        return new ToolResult(true, sb.ToString().TrimEnd(), "code-index", invocation.EffectiveLabel);
    }
}

public sealed class CodeCallersTool(WorkspaceOptions options, CodebaseMemoryService memory) : WorkspaceToolBase(options)
{
    public override string Name => "code.callers";
    public override string Description => "Finds functions or methods that call a given symbol. Input: calleeSymbol [in workspace]";

    /// <summary>Finds callers of a symbol for an agent.</summary>
    /// <remarks>How it works: Queries call edges within clearance. Purpose: Impact questions.</remarks>
    public override async Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var msg = invocation.Message.Trim();
        var wsMatch = Regex.Match(msg, @"\s+in\s+([A-Za-z0-9_\-]+)$", RegexOptions.IgnoreCase);
        string? targetWs = null;
        if (wsMatch.Success)
        {
            targetWs = wsMatch.Groups[1].Value;
            msg = msg[..wsMatch.Index].Trim();
        }

        var callers = await memory.GetCallersAsync(msg, invocation.EffectiveLabel, targetWs, ct);
        if (callers.Count == 0)
            return new ToolResult(true, $"No callers found calling '{msg}'.", "code-graph", invocation.EffectiveLabel);

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Callers of '{msg}':");
        foreach (var c in callers.Take(25))
        {
            sb.AppendLine($"- {c.FromSymbol} calls {c.ToSymbol} in {c.WorkspaceName}:{c.RelativePath}#L{c.LineNumber}");
        }
        return new ToolResult(true, sb.ToString().TrimEnd(), "code-graph", invocation.EffectiveLabel);
    }
}

public sealed class CodeOutlineTool(WorkspaceOptions options, CodebaseMemoryService memory) : WorkspaceToolBase(options)
{
    public override string Name => "code.outline";
    public override string Description => "Extracts the structural symbol outline of a source code file. Input: path [in workspace]";

    /// <summary>Outlines a file for an agent.</summary>
    /// <remarks>How it works: Lists the file's symbols within clearance. Purpose: File overviews.</remarks>
    public override async Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var msg = invocation.Message.Trim().Trim('"', '\'', '`');
        var wsMatch = Regex.Match(msg, @"\s+in\s+([A-Za-z0-9_\-]+)$", RegexOptions.IgnoreCase);
        string? targetWs = null;
        if (wsMatch.Success)
        {
            targetWs = wsMatch.Groups[1].Value;
            msg = msg[..wsMatch.Index].Trim();
        }

        var symbols = await memory.GetFileOutlineAsync(msg, invocation.EffectiveLabel, targetWs, ct);
        if (symbols.Count == 0)
            return new ToolResult(true, $"No symbol outline found for '{msg}'.", "code-outline", invocation.EffectiveLabel);

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Symbol outline for '{msg}':");
        foreach (var s in symbols)
        {
            var prefix = s.ContainerSymbol != null ? $"  - {s.ContainerSymbol}." : "- ";
            sb.AppendLine($"{prefix}{s.Kind} {s.Name} (line {s.StartLine})");
            if (!string.IsNullOrEmpty(s.Signature)) sb.AppendLine($"      `{s.Signature}`");
        }
        return new ToolResult(true, sb.ToString().TrimEnd(), "code-outline", invocation.EffectiveLabel);
    }
}
