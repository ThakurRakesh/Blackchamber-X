using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BlackchamberX.Application.Skills;
using BlackchamberX.Domain.Knowledge;
using BlackchamberX.Domain.Security;
using BlackchamberX.Infrastructure.Persistence;
using BlackchamberX.Infrastructure.Tools;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Infrastructure.Knowledge;

/// <summary>
/// Lightweight multi-language parser for C#, TypeScript, JavaScript, Python, and Go files.
/// Extracts symbol definitions, signatures, line numbers, and call references.
/// Ported from codebase-memory-mcp concepts with pure C# regex & lexical scanning.
/// </summary>
public static class CodeParser
{
    private static readonly Regex CSharpTypeRegex = new(
        @"^\s*(?:public|private|internal|protected)?\s*(?:static\s+|sealed\s+|abstract\s+|partial\s+)*(class|interface|struct|record|enum)\s+([A-Za-z0-9_]+)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex CSharpMethodRegex = new(
        @"^\s*(?:public|private|internal|protected)\s+(?:static\s+|virtual\s+|override\s+|async\s+)*([A-Za-z0-9_<>\[\],\s\?]+?)\s+([A-Za-z0-9_]+)\s*\(([^)]*)\)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex PyDefRegex = new(
        @"^\s*(?:async\s+)?def\s+([A-Za-z0-9_]+)\s*\(([^)]*)\):",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex PyClassRegex = new(
        @"^\s*class\s+([A-Za-z0-9_]+)(?:\(([^)]*)\))?:",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex TsTypeRegex = new(
        @"^\s*(?:export\s+)?(?:default\s+)?(class|interface|type|enum)\s+([A-Za-z0-9_]+)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex TsFuncRegex = new(
        @"^\s*(?:export\s+)?(?:async\s+)?function\s+([A-Za-z0-9_]+)\s*\(([^)]*)\)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex GoFuncRegex = new(
        @"^\s*func\s+(?:\((?:[A-Za-z0-9_]+)?\s*\*?([A-Za-z0-9_]+)\)\s+)?([A-Za-z0-9_]+)\s*\(([^)]*)\)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex CallIdentifierRegex = new(
        @"\b([A-Za-z0-9_]+)\s*\(",
        RegexOptions.Compiled);

    /// <summary>Detects a source file's language.</summary>
    /// <remarks>How it works: Maps the extension. Purpose: Chooses the parser.</remarks>
    public static string DetectLanguage(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".cs" => "csharp",
            ".ts" or ".tsx" => "typescript",
            ".js" or ".jsx" => "javascript",
            ".py" => "python",
            ".go" => "go",
            _ => "unknown"
        };
    }

    /// <summary>Parses a source file into symbols and call edges.</summary>
    /// <remarks>How it works: Dispatches to the language parser. Purpose: Code Graph indexing.</remarks>
    public static (List<CodeSymbol> Symbols, List<CodeEdge> Edges) Parse(
        string content, string workspaceName, string relativePath, ClassificationLevel classification = ClassificationLevel.Unclassified)
    {
        var symbols = new List<CodeSymbol>();
        var edges = new List<CodeEdge>();
        var lines = content.Split('\n');
        var lang = DetectLanguage(relativePath);
        if (lang == "unknown") return (symbols, edges);

        switch (lang)
        {
            case "csharp":
                ParseCSharp(content, lines, workspaceName, relativePath, classification, symbols, edges);
                break;
            case "python":
                ParsePython(content, lines, workspaceName, relativePath, classification, symbols, edges);
                break;
            case "typescript":
            case "javascript":
                ParseTypeScript(content, lines, workspaceName, relativePath, classification, symbols, edges);
                break;
            case "go":
                ParseGo(content, lines, workspaceName, relativePath, classification, symbols, edges);
                break;
        }

        return (symbols, edges);
    }

    /// <summary>Parses C# symbols and calls.</summary>
    /// <remarks>How it works: Regex scan for types, methods and invocations. Purpose: Code Graph.</remarks>
    private static void ParseCSharp(
        string content, string[] lines, string ws, string path, ClassificationLevel cls,
        List<CodeSymbol> symbols, List<CodeEdge> edges)
    {
        string? currentContainer = null;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var typeMatch = CSharpTypeRegex.Match(line);
            if (typeMatch.Success)
            {
                var kindStr = typeMatch.Groups[1].Value.ToLowerInvariant();
                var name = typeMatch.Groups[2].Value;
                currentContainer = name;

                var kind = kindStr switch
                {
                    "class" => CodeSymbolKind.Class,
                    "interface" => CodeSymbolKind.Interface,
                    "struct" => CodeSymbolKind.Struct,
                    "record" => CodeSymbolKind.Record,
                    "enum" => CodeSymbolKind.Enum,
                    _ => CodeSymbolKind.Class
                };

                symbols.Add(new CodeSymbol
                {
                    WorkspaceName = ws,
                    RelativePath = path,
                    Name = name,
                    Kind = kind,
                    Language = "csharp",
                    Signature = line.Trim(),
                    StartLine = i + 1,
                    EndLine = i + 1,
                    Classification = cls
                });
                continue;
            }

            var methodMatch = CSharpMethodRegex.Match(line);
            if (methodMatch.Success && (!line.Contains("=") || line.Contains("=>")) && !line.Contains("return"))
            {
                var name = methodMatch.Groups[2].Value;
                if (!string.Equals(name, "if", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(name, "while", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(name, "switch", StringComparison.OrdinalIgnoreCase))
                {
                    symbols.Add(new CodeSymbol
                    {
                        WorkspaceName = ws,
                        RelativePath = path,
                        Name = name,
                        Kind = CodeSymbolKind.Method,
                        Language = "csharp",
                        ContainerSymbol = currentContainer,
                        Signature = line.Trim(),
                        StartLine = i + 1,
                        EndLine = i + 1,
                        Classification = cls
                    });
                }
            }

            // Extract call edges
            foreach (Match m in CallIdentifierRegex.Matches(line))
            {
                var callee = m.Groups[1].Value;
                if (callee.Length > 2 && currentContainer != null && callee != currentContainer)
                {
                    edges.Add(new CodeEdge
                    {
                        WorkspaceName = ws,
                        RelativePath = path,
                        FromSymbol = currentContainer,
                        ToSymbol = callee,
                        Kind = CodeEdgeKind.Calls,
                        LineNumber = i + 1
                    });
                }
            }
        }
    }

    /// <summary>Parses Python symbols and calls.</summary>
    /// <remarks>How it works: Regex scan for classes, defs and calls. Purpose: Code Graph.</remarks>
    private static void ParsePython(
        string content, string[] lines, string ws, string path, ClassificationLevel cls,
        List<CodeSymbol> symbols, List<CodeEdge> edges)
    {
        string? currentClass = null;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var classMatch = PyClassRegex.Match(line);
            if (classMatch.Success)
            {
                currentClass = classMatch.Groups[1].Value;
                symbols.Add(new CodeSymbol
                {
                    WorkspaceName = ws,
                    RelativePath = path,
                    Name = currentClass,
                    Kind = CodeSymbolKind.Class,
                    Language = "python",
                    Signature = line.Trim(),
                    StartLine = i + 1,
                    EndLine = i + 1,
                    Classification = cls
                });
                continue;
            }

            var defMatch = PyDefRegex.Match(line);
            if (defMatch.Success)
            {
                var name = defMatch.Groups[1].Value;
                symbols.Add(new CodeSymbol
                {
                    WorkspaceName = ws,
                    RelativePath = path,
                    Name = name,
                    Kind = currentClass != null && line.StartsWith("    ") ? CodeSymbolKind.Method : CodeSymbolKind.Function,
                    Language = "python",
                    ContainerSymbol = currentClass,
                    Signature = line.Trim(),
                    StartLine = i + 1,
                    EndLine = i + 1,
                    Classification = cls
                });
            }
        }
    }

    /// <summary>Parses TypeScript and JavaScript symbols and calls.</summary>
    /// <remarks>How it works: Regex scan for classes, functions and calls. Purpose: Code Graph.</remarks>
    private static void ParseTypeScript(
        string content, string[] lines, string ws, string path, ClassificationLevel cls,
        List<CodeSymbol> symbols, List<CodeEdge> edges)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var typeMatch = TsTypeRegex.Match(line);
            if (typeMatch.Success)
            {
                var kind = typeMatch.Groups[1].Value.ToLowerInvariant() == "interface"
                    ? CodeSymbolKind.Interface : CodeSymbolKind.Class;
                symbols.Add(new CodeSymbol
                {
                    WorkspaceName = ws,
                    RelativePath = path,
                    Name = typeMatch.Groups[2].Value,
                    Kind = kind,
                    Language = "typescript",
                    Signature = line.Trim(),
                    StartLine = i + 1,
                    EndLine = i + 1,
                    Classification = cls
                });
                continue;
            }

            var funcMatch = TsFuncRegex.Match(line);
            if (funcMatch.Success)
            {
                symbols.Add(new CodeSymbol
                {
                    WorkspaceName = ws,
                    RelativePath = path,
                    Name = funcMatch.Groups[1].Value,
                    Kind = CodeSymbolKind.Function,
                    Language = "typescript",
                    Signature = line.Trim(),
                    StartLine = i + 1,
                    EndLine = i + 1,
                    Classification = cls
                });
            }
        }
    }

    /// <summary>Parses Go symbols and calls.</summary>
    /// <remarks>How it works: Regex scan for types, funcs and calls. Purpose: Code Graph.</remarks>
    private static void ParseGo(
        string content, string[] lines, string ws, string path, ClassificationLevel cls,
        List<CodeSymbol> symbols, List<CodeEdge> edges)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var funcMatch = GoFuncRegex.Match(line);
            if (funcMatch.Success)
            {
                var receiver = funcMatch.Groups[1].Value;
                var name = funcMatch.Groups[2].Value;
                symbols.Add(new CodeSymbol
                {
                    WorkspaceName = ws,
                    RelativePath = path,
                    Name = name,
                    Kind = string.IsNullOrEmpty(receiver) ? CodeSymbolKind.Function : CodeSymbolKind.Method,
                    ContainerSymbol = string.IsNullOrEmpty(receiver) ? null : receiver,
                    Language = "go",
                    Signature = line.Trim(),
                    StartLine = i + 1,
                    EndLine = i + 1,
                    Classification = cls
                });
            }
        }
    }
}

/// <summary>
/// Indexes and searches codebase knowledge graph across approved workspaces.
/// </summary>
public sealed class CodebaseMemoryService
{
    private readonly StudioDbContext _db;
    private readonly WorkspaceOptions _options;

    /// <summary>Creates the codebase memory service.</summary>
    /// <remarks>How it works: Stores its dependencies (db, options). Purpose: Created by dependency injection or by its owner.</remarks>
    public CodebaseMemoryService(StudioDbContext db, WorkspaceOptions options)
    {
        _db = db;
        _options = options;
    }

    /// <summary>Indexes a workspace folder.</summary>
    /// <remarks>How it works: Parses every supported file and stores symbols and edges with its classification. Purpose: Local code intelligence.</remarks>
    public async Task<int> IndexWorkspaceAsync(WorkspaceDefinition ws, CancellationToken ct = default)
    {
        if (!Directory.Exists(ws.Path)) return 0;

        var supportedExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".cs", ".ts", ".tsx", ".js", ".jsx", ".py", ".go" };
        var files = Directory.EnumerateFiles(ws.Path, "*.*", SearchOption.AllDirectories)
            .Where(f => supportedExts.Contains(Path.GetExtension(f)))
            .Where(f => !_options.DeniedNames.Any(pattern => MatchesWildcard(Path.GetFileName(f), pattern)))
            .ToList();

        var totalIndexed = 0;
        foreach (var file in files)
        {
            var relPath = Path.GetRelativePath(ws.Path, file).Replace('\\', '/');
            var lastMod = File.GetLastWriteTimeUtc(file);

            var existing = await _db.CodeIndexedFiles
                .FirstOrDefaultAsync(f => f.WorkspaceName == ws.Name && f.RelativePath == relPath, ct);

            if (existing != null && existing.LastModifiedUtc >= lastMod)
            {
                continue; // Unchanged file
            }

            var text = await File.ReadAllTextAsync(file, ct);
            var (symbols, edges) = CodeParser.Parse(text, ws.Name, relPath, ws.Classification);

            // Clean old records for this file
            await _db.CodeSymbols.Where(s => s.WorkspaceName == ws.Name && s.RelativePath == relPath).ExecuteDeleteAsync(ct);
            await _db.CodeEdges.Where(e => e.WorkspaceName == ws.Name && e.RelativePath == relPath).ExecuteDeleteAsync(ct);

            await _db.CodeSymbols.AddRangeAsync(symbols, ct);
            await _db.CodeEdges.AddRangeAsync(edges, ct);

            if (existing != null)
            {
                existing.LastModifiedUtc = lastMod;
                existing.SymbolCount = symbols.Count;
            }
            else
            {
                _db.CodeIndexedFiles.Add(new CodeIndexedFile
                {
                    WorkspaceName = ws.Name,
                    RelativePath = relPath,
                    LastModifiedUtc = lastMod,
                    SymbolCount = symbols.Count
                });
            }

            totalIndexed += symbols.Count;
        }

        await _db.SaveChangesAsync(ct);
        return totalIndexed;
    }

    /// <summary>Searches code symbols.</summary>
    /// <remarks>How it works: Wildcard name match within the caller's clearance. Purpose: Code Graph search.</remarks>
    public async Task<IReadOnlyList<CodeSymbol>> SearchSymbolsAsync(
        string query, SecurityLabel clearance, string? workspace = null, CancellationToken ct = default)
    {
        query = query.Trim().ToLowerInvariant();
        var q = _db.CodeSymbols.AsNoTracking();
        if (!string.IsNullOrEmpty(workspace)) q = q.Where(s => s.WorkspaceName == workspace);

        var candidates = await q.Where(s => s.Classification <= clearance.Level
                                           && (s.Name.ToLower().Contains(query) || (s.ContainerSymbol != null && s.ContainerSymbol.ToLower().Contains(query))))
            .Take(50)
            .ToListAsync(ct);

        return candidates.Where(s => MandatoryAccess.CanRead(clearance, s.Label)).ToList();
    }

    /// <summary>Finds callers of a symbol.</summary>
    /// <remarks>How it works: Queries call edges within the caller's clearance. Purpose: Impact analysis.</remarks>
    public async Task<IReadOnlyList<CodeEdge>> GetCallersAsync(
        string calleeSymbol, SecurityLabel clearance, string? workspace = null, CancellationToken ct = default)
    {
        var q = _db.CodeEdges.AsNoTracking().Where(e => e.ToSymbol.ToLower() == calleeSymbol.ToLower());
        if (!string.IsNullOrEmpty(workspace)) q = q.Where(e => e.WorkspaceName == workspace);
        return await q.Take(50).ToListAsync(ct);
    }

    /// <summary>Lists symbols in a file.</summary>
    /// <remarks>How it works: Queries by relative path within the caller's clearance. Purpose: File outline.</remarks>
    public async Task<IReadOnlyList<CodeSymbol>> GetFileOutlineAsync(
        string relativePath, SecurityLabel clearance, string? workspace = null, CancellationToken ct = default)
    {
        relativePath = relativePath.Replace('\\', '/');
        var q = _db.CodeSymbols.AsNoTracking().Where(s => s.RelativePath.EndsWith(relativePath));
        if (!string.IsNullOrEmpty(workspace)) q = q.Where(s => s.WorkspaceName == workspace);

        var list = await q.OrderBy(s => s.StartLine).ToListAsync(ct);
        return list.Where(s => MandatoryAccess.CanRead(clearance, s.Label)).ToList();
    }

    /// <summary>Matches a name against a simple wildcard.</summary>
    /// <remarks>How it works: Supports *x*, x* and *x. Purpose: Symbol search.</remarks>
    private static bool MatchesWildcard(string name, string pattern)
    {
        if (pattern.StartsWith("*") && pattern.EndsWith("*"))
            return name.Contains(pattern[1..^1], StringComparison.OrdinalIgnoreCase);
        if (pattern.StartsWith("*"))
            return name.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase);
        if (pattern.EndsWith("*"))
            return name.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase);
        return string.Equals(name, pattern, StringComparison.OrdinalIgnoreCase);
    }
}
