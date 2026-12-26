using System.Text;
using System.Text.RegularExpressions;
using BlackchamberX.Application.Retrieval;
using BlackchamberX.Application.Skills;
using BlackchamberX.Domain.Security;

namespace BlackchamberX.Infrastructure.Tools;

public sealed class WorkspaceDefinition
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public ClassificationLevel Classification { get; set; } = ClassificationLevel.Unclassified;
    public List<string> Compartments { get; set; } = new();
    public SecurityLabel Label => SecurityLabel.Of(Classification, Compartments);
}

public sealed class WorkspaceOptions
{
    public List<WorkspaceDefinition> Workspaces { get; set; } = new();
    public int MaxFileBytes { get; set; } = 2 * 1024 * 1024;
    /// <summary>Hard token ceiling for any single tool response (leantoken-style explicit budgets).</summary>
    public int MaxResponseTokens { get; set; } = 1200;
    public List<string> DeniedNames { get; set; } = new() { ".git", ".env", "*.key", "*.pem", "*.pfx", "*.p12", "id_rsa*", "*.kdbx", "secrets.*", "appsettings.*.json" };
}

/// <summary>
/// Read-only file tools over administrator-registered workspaces, modelled on the coding-agent
/// workshop's read_file / list_files / code_search tools — minus bash and edit, which are never
/// offered. Every path is resolved and must stay inside its workspace root (no traversal, no
/// symlink escape); key/secret files are denied; each workspace carries a security label, and
/// responses are capped to a token budget.
///
/// Input format (chat or ReAct "Action Input"): "workspace:path" or just "path" for the first
/// visible workspace. files.read accepts "path#L10-L40"; files.search accepts "pattern" or
/// "pattern in workspace:dir".
/// </summary>
public abstract class WorkspaceToolBase : ITool
{
    protected readonly WorkspaceOptions Options;
    /// <summary>Creates the workspace tool base.</summary>
    /// <remarks>How it works: Stores its dependencies (options). Purpose: Created by dependency injection or by its owner.</remarks>
    protected WorkspaceToolBase(WorkspaceOptions options) => Options = options;

    public abstract string Name { get; }
    public abstract string Description { get; }
    /// <summary>Runs the workspace tool.</summary>
    /// <remarks>How it works: Implemented by each tool. Purpose: Common tool contract.</remarks>
    public abstract Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default);

    /// <summary>Lists workspaces the agent may read.</summary>
    /// <remarks>How it works: Label check and folder exists. Purpose: Clearance-aware file access.</remarks>
    protected IReadOnlyList<WorkspaceDefinition> Visible(SecurityLabel effective)
        => Options.Workspaces.Where(w => MandatoryAccess.CanRead(effective, w.Label) && Directory.Exists(w.Path)).ToList();

    /// <summary>Resolves "ws:rel/path" safely. Returns null when the path escapes the root or is denied.</summary>
    protected (WorkspaceDefinition Ws, string Full)? Resolve(string spec, SecurityLabel effective)
    {
        var visible = Visible(effective);
        if (visible.Count == 0) return null;
        spec = spec.Trim().Trim('"', '\'', '`');
        var ws = visible[0];
        var colon = spec.IndexOf(':');
        if (colon > 0 && !(colon == 1 && OperatingSystem.IsWindows()))
        {
            var named = visible.FirstOrDefault(w => w.Name.Equals(spec[..colon], StringComparison.OrdinalIgnoreCase));
            if (named is not null) { ws = named; spec = spec[(colon + 1)..]; }
        }
        if (Path.IsPathRooted(spec)) return null;
        var root = Path.GetFullPath(ws.Path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, spec));
        if (!(full + Path.DirectorySeparatorChar).StartsWith(root, StringComparison.Ordinal) && full + Path.DirectorySeparatorChar != root) return null;

        // symlink / junction escape check on every existing segment
        var probe = full;
        while (probe.Length >= root.Length - 1)
        {
            var info = new FileInfo(probe);
            if (info.LinkTarget is not null) return null;
            var parent = Path.GetDirectoryName(probe);
            if (parent is null || parent == probe) break;
            probe = parent;
        }
        if (Denied(full)) return null;
        return (ws, full);
    }

    /// <summary>Checks a path is on the deny list.</summary>
    /// <remarks>How it works: Matches each segment against deny patterns such as .git and secrets. Purpose: Sensitive files stay hidden.</remarks>
    protected bool Denied(string path)
    {
        foreach (var segment in path.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            foreach (var pattern in Options.DeniedNames)
                if (Glob(segment, pattern)) return true;
        return false;
    }

    /// <summary>Matches a name against a glob.</summary>
    /// <remarks>How it works: Converts * and ? to a regex. Purpose: Deny patterns.</remarks>
    private static bool Glob(string name, string pattern)
        => Regex.IsMatch(name, "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase);

    /// <summary>Limits tool output to the token budget.</summary>
    /// <remarks>How it works: Packs the text into the allowed size. Purpose: Answers stay small.</remarks>
    protected string Cap(string text)
    {
        var packed = TokenBudget.Pack(new[] { text }, t => t, Options.MaxResponseTokens, 1);
        return packed.Count == 0 ? string.Empty : packed[0].Text;
    }

    /// <summary>Formats a workspace-relative path.</summary>
    /// <remarks>How it works: workspace:relative/path. Purpose: Readable tool output.</remarks>
    protected static string Rel(WorkspaceDefinition ws, string full) => $"{ws.Name}:{Path.GetRelativePath(ws.Path, full)}";

    /// <summary>Strips the request words so "please read file docs/a.md" → "docs/a.md".</summary>
    protected static string ArgumentFrom(string message)
    {
        var quoted = Regex.Match(message, "[\"'`]([^\"'`]+)[\"'`]");
        if (quoted.Success) return quoted.Groups[1].Value;
        var pathLike = Regex.Matches(message, @"[\w.\-]+:[\w./\\#\-]+|[\w.\-]*[/\\][\w./\\#\-]+|[\w\-]+\.[A-Za-z0-9]{1,6}(#L\d+(-L?\d+)?)?")
            .Select(m => m.Value).FirstOrDefault();
        return pathLike ?? message.Trim();
    }

    /// <summary>Detects binary content.</summary>
    /// <remarks>How it works: Looks for zero bytes in the first 8 KB. Purpose: Binary files are not read as text.</remarks>
    protected static bool LooksBinary(byte[] head) => head.Take(8000).Any(b => b == 0);
}

public sealed class FilesListTool(WorkspaceOptions options) : WorkspaceToolBase(options)
{
    public override string Name => ToolNames.FilesList;
    public override string Description => "Lists files and folders in an approved read-only workspace. Input: workspace:dir";

    /// <summary>Lists files in a workspace folder.</summary>
    /// <remarks>How it works: Validates the path, applies deny rules and returns a capped list. Purpose: Agents browse allowed folders.</remarks>
    public override Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var arg = ArgumentFrom(invocation.Message);
        if (arg.Contains(' ') || arg.Length == 0) arg = ".";
        var resolved = Resolve(arg, invocation.EffectiveLabel);
        if (resolved is null || !Directory.Exists(resolved.Value.Full))
            return Task.FromResult(ToolResult.Fail(Name, "directory not found in any workspace you may read"));
        var (ws, dir) = resolved.Value;
        var sb = new StringBuilder();
        foreach (var d in Directory.EnumerateDirectories(dir).Where(p => !Denied(p)).OrderBy(p => p).Take(200))
            sb.AppendLine(Rel(ws, d) + "/");
        foreach (var f in Directory.EnumerateFiles(dir).Where(p => !Denied(p)).OrderBy(p => p).Take(500))
            sb.AppendLine($"{Rel(ws, f)} ({new FileInfo(f).Length} bytes)");
        return Task.FromResult(new ToolResult(true, Cap(sb.Length == 0 ? "(empty)" : sb.ToString()), $"workspace:{ws.Name}", ws.Label));
    }
}

public sealed class FilesReadTool(WorkspaceOptions options) : WorkspaceToolBase(options)
{
    public override string Name => ToolNames.FilesRead;
    public override string Description => "Reads a text file (optionally a line range path#L10-L40) from an approved read-only workspace.";

    /// <summary>Reads a text file from a workspace.</summary>
    /// <remarks>How it works: Validates the path, skips binaries and denied files, returns capped text. Purpose: Agents read allowed files.</remarks>
    public override async Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var arg = ArgumentFrom(invocation.Message);
        int? from = null, to = null;
        var range = Regex.Match(arg, @"#L(\d+)(?:-L?(\d+))?$");
        if (range.Success)
        {
            from = int.Parse(range.Groups[1].Value);
            to = range.Groups[2].Success ? int.Parse(range.Groups[2].Value) : from;
            arg = arg[..range.Index];
        }
        var resolved = Resolve(arg, invocation.EffectiveLabel);
        if (resolved is null || !File.Exists(resolved.Value.Full))
            return ToolResult.Fail(Name, "file not found in any workspace you may read");
        var (ws, file) = resolved.Value;
        var info = new FileInfo(file);
        if (info.Length > Options.MaxFileBytes) return ToolResult.Fail(Name, "file too large; read a line range instead");

        var bytes = await File.ReadAllBytesAsync(file, ct);
        if (LooksBinary(bytes)) return ToolResult.Fail(Name, "binary file; not readable as text");
        var lines = Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n").Split('\n');
        var start = Math.Clamp(from ?? 1, 1, Math.Max(1, lines.Length));
        var end = Math.Clamp(to ?? lines.Length, start, lines.Length);
        var sb = new StringBuilder();
        for (var i = start; i <= end; i++) sb.Append(i).Append(": ").AppendLine(lines[i - 1]);
        return new ToolResult(true, Cap($"{Rel(ws, file)} lines {start}-{end} of {lines.Length}\n{sb}"), Rel(ws, file), ws.Label);
    }
}

public sealed class FilesSearchTool(WorkspaceOptions options) : WorkspaceToolBase(options)
{
    public override string Name => ToolNames.FilesSearch;
    public override string Description => "Searches text files in approved read-only workspaces for a literal phrase. Input: phrase [in workspace:dir]";

    /// <summary>Searches text across workspace files.</summary>
    /// <remarks>How it works: Scans allowed text files for the query and returns matching lines. Purpose: Agents find code and docs.</remarks>
    public override async Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var msg = invocation.Message;
        var scope = ".";
        var inMatch = Regex.Match(msg, @"\s+in\s+([\w.\-]+:[\w./\\\-]*|[\w./\\\-]+/)\s*$", RegexOptions.IgnoreCase);
        if (inMatch.Success) { scope = inMatch.Groups[1].Value; msg = msg[..inMatch.Index]; }
        var quoted = Regex.Match(msg, "[\"'`]([^\"'`]{2,200})[\"'`]");
        var phrase = quoted.Success ? quoted.Groups[1].Value : Regex.Replace(msg, @"^\s*(search|find|grep|look)( for)?\s+", "", RegexOptions.IgnoreCase).Trim();
        if (phrase.Length < 2) return ToolResult.Fail(Name, "give a phrase to search for");

        var hits = new StringBuilder();
        var count = 0;
        var labels = SecurityLabel.Unclassified;
        foreach (var ws in Visible(invocation.EffectiveLabel))
        {
            var resolved = Resolve(scope.Contains(':') ? scope : $"{ws.Name}:{scope}", invocation.EffectiveLabel);
            if (resolved is null || resolved.Value.Ws != ws || !Directory.Exists(resolved.Value.Full)) continue;
            foreach (var file in Directory.EnumerateFiles(resolved.Value.Full, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                ct.ThrowIfCancellationRequested();
                if (Denied(file) || new FileInfo(file).Length > Options.MaxFileBytes) continue;
                var bytes = await File.ReadAllBytesAsync(file, ct);
                if (LooksBinary(bytes)) continue;
                var lines = Encoding.UTF8.GetString(bytes).Split('\n');
                for (var i = 0; i < lines.Length && count < 100; i++)
                {
                    if (!lines[i].Contains(phrase, StringComparison.OrdinalIgnoreCase)) continue;
                    hits.AppendLine($"{Rel(ws, file)}#L{i + 1}: {lines[i].Trim()}");
                    count++;
                    labels = labels.Join(ws.Label);
                }
                if (count >= 100) break;
            }
        }
        return count == 0
            ? ToolResult.Fail(Name, $"no matches for '{phrase}'")
            : new ToolResult(true, Cap($"{count} match(es) for '{phrase}':\n{hits}"), "workspace-search", labels);
    }
}
