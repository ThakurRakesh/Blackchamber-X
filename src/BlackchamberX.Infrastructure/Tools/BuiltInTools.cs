using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Application.Skills;
using BlackchamberX.Domain.Agents;
using BlackchamberX.Domain.Security;
using BlackchamberX.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Infrastructure.Tools;

public static class ToolNames
{
    public const string DateTimeNow = "datetime.now";
    public const string Calculator = "math.calculate";
    public const string SqlTemplate = "sql.template";
    public const string FilesList = "files.list";
    public const string FilesRead = "files.read";
    public const string FilesSearch = "files.search";
    public const string CodeSymbols = "code.symbols";
    public const string CodeCallers = "code.callers";
    public const string CodeOutline = "code.outline";

    public static readonly string[] All = { DateTimeNow, Calculator, SqlTemplate, FilesList, FilesRead, FilesSearch, CodeSymbols, CodeCallers, CodeOutline };

    /// <summary>Tools only administrators may grant to agents.</summary>
    public static readonly HashSet<string> PrivilegedOnly = new(StringComparer.OrdinalIgnoreCase) { SqlTemplate, FilesList, FilesRead, FilesSearch, CodeSymbols, CodeCallers, CodeOutline };
}

public sealed class DateTimeTool : ITool
{
    public string Name => ToolNames.DateTimeNow;
    public string Description => "Current UTC date and time.";

    /// <summary>Returns the current date and time.</summary>
    /// <remarks>How it works: Formats UTC and local time. Purpose: Agents answer time questions correctly.</remarks>
    public Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
        => Task.FromResult(new ToolResult(true,
            $"Current UTC time: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z ({DateTime.UtcNow:dddd})", "system-clock", SecurityLabel.Unclassified));
}

/// <summary>Arithmetic via a recursive-descent parser. Never evaluates code; only + - * / % ^ and parentheses.</summary>
public sealed class CalculatorTool : ITool
{
    private static readonly Regex Expression = new(@"[\d.(][\d\s.+\-*/%^()]*[\d)]", RegexOptions.Compiled);

    public string Name => ToolNames.Calculator;
    public string Description => "Evaluates arithmetic expressions.";

    /// <summary>Evaluates arithmetic found in the message.</summary>
    /// <remarks>How it works: Extracts the expression and evaluates it with the safe parser. Purpose: Exact maths without code execution.</remarks>
    public Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var match = Expression.Matches(invocation.Message)
            .Select(m => m.Value.Trim())
            .Where(v => v.IndexOfAny(new[] { '+', '-', '*', '/', '%', '^' }) > 0)
            .OrderByDescending(v => v.Length)
            .FirstOrDefault();
        if (match is null) return Task.FromResult(ToolResult.Fail(Name, "no arithmetic expression found"));
        try
        {
            var value = Evaluate(match);
            return Task.FromResult(new ToolResult(true, $"{match} = {value.ToString("G12", CultureInfo.InvariantCulture)}", "calculator", SecurityLabel.Unclassified));
        }
        catch (Exception ex) when (ex is FormatException or DivideByZeroException or OverflowException)
        {
            return Task.FromResult(ToolResult.Fail(Name, ex.Message));
        }
    }

    /// <summary>Evaluates an arithmetic expression safely.</summary>
    /// <remarks>How it works: Recursive-descent parser for + - * / ^ and parentheses. Purpose: No eval, no code injection.</remarks>
    public static double Evaluate(string expression)
    {
        var p = new Parser(expression.Replace(" ", ""));
        var v = p.ParseExpression();
        if (p.Pos != p.Text.Length) throw new FormatException($"unexpected '{p.Text[p.Pos]}'");
        if (double.IsInfinity(v) || double.IsNaN(v)) throw new OverflowException("result is not finite");
        return v;
    }

    private sealed class Parser(string text)
    {
        public readonly string Text = text;
        public int Pos;
        private int _depth;

        /// <summary>Parses addition and subtraction.</summary>
        /// <remarks>How it works: Left-associative terms with a depth limit. Purpose: Calculator parser.</remarks>
        public double ParseExpression()
        {
            if (++_depth > 64) throw new FormatException("expression too deeply nested");
            var v = ParseTerm();
            while (Pos < Text.Length && Text[Pos] is '+' or '-')
                v = Text[Pos++] == '+' ? v + ParseTerm() : v - ParseTerm();
            _depth--;
            return v;
        }

        /// <summary>Parses multiplication and division.</summary>
        /// <remarks>How it works: Left-associative powers. Purpose: Calculator parser.</remarks>
        private double ParseTerm()
        {
            var v = ParsePower();
            while (Pos < Text.Length && Text[Pos] is '*' or '/' or '%')
            {
                var op = Text[Pos++];
                var r = ParsePower();
                if (op != '*' && r == 0) throw new DivideByZeroException("division by zero");
                v = op switch { '*' => v * r, '/' => v / r, _ => v % r };
            }
            return v;
        }

        /// <summary>Parses powers.</summary>
        /// <remarks>How it works: Right-associative ^. Purpose: Calculator parser.</remarks>
        private double ParsePower()
        {
            var b = ParseUnary();
            if (Pos < Text.Length && Text[Pos] == '^') { Pos++; return Math.Pow(b, ParsePower()); }
            return b;
        }

        /// <summary>Parses unary minus.</summary>
        /// <remarks>How it works: Negates the next value. Purpose: Calculator parser.</remarks>
        private double ParseUnary()
        {
            if (Pos < Text.Length && Text[Pos] == '-') { Pos++; return -ParseUnary(); }
            if (Pos < Text.Length && Text[Pos] == '+') { Pos++; return ParseUnary(); }
            return ParsePrimary();
        }

        /// <summary>Parses numbers and parentheses.</summary>
        /// <remarks>How it works: Reads a number or a bracketed expression. Purpose: Calculator parser.</remarks>
        private double ParsePrimary()
        {
            if (Pos < Text.Length && Text[Pos] == '(')
            {
                Pos++;
                var v = ParseExpression();
                if (Pos >= Text.Length || Text[Pos] != ')') throw new FormatException("missing ')'");
                Pos++;
                return v;
            }
            var start = Pos;
            while (Pos < Text.Length && (char.IsDigit(Text[Pos]) || Text[Pos] == '.')) Pos++;
            if (start == Pos) throw new FormatException("number expected");
            return double.Parse(Text[start..Pos], CultureInfo.InvariantCulture);
        }
    }
}

/// <summary>
/// Runs an approved, parameterized SELECT template against a read-only connection that is in the
/// agent's scope. The model never writes SQL: the message only selects a template by name and
/// supplies parameter values, which are bound (never concatenated). Connections open in SQLite
/// read-only mode, the statement must be a single SELECT, and rows are capped.
/// Usage in chat: "run template monthly_failures with system=radar"
/// </summary>
public sealed class SqlTemplateTool : ITool
{
    private static readonly Regex Forbidden = new(@"\b(insert|update|delete|drop|alter|create|replace|attach|detach|pragma|vacuum|reindex|trigger)\b|;\s*\S",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Param = new(@"\b([A-Za-z_][A-Za-z0-9_]*)\s*[=:]\s*(""[^""]*""|'[^']*'|[^\s,;]+)", RegexOptions.Compiled);

    private readonly StudioDbContext _db;
    private readonly ISecretProtector _secrets;

    /// <summary>Creates the sql template tool.</summary>
    /// <remarks>How it works: Stores its dependencies (db, secrets). Purpose: Created by dependency injection or by its owner.</remarks>
    public SqlTemplateTool(StudioDbContext db, ISecretProtector secrets)
    {
        _db = db;
        _secrets = secrets;
    }

    public string Name => ToolNames.SqlTemplate;
    public string Description => "Runs approved read-only query templates on in-scope databases.";

    /// <summary>Checks SQL is a single read-only SELECT.</summary>
    /// <remarks>How it works: SELECT only, no semicolons or write keywords. Purpose: Agents cannot change data.</remarks>
    public static bool IsSafeSelect(string sql)
        => sql.TrimStart().StartsWith("select", StringComparison.OrdinalIgnoreCase)
           || sql.TrimStart().StartsWith("with", StringComparison.OrdinalIgnoreCase)
           ? !Forbidden.IsMatch(sql.TrimEnd().TrimEnd(';'))
           : false;

    /// <summary>Runs an approved query template.</summary>
    /// <remarks>How it works: Finds an allowed template, binds parameters, runs it read-only with a row limit and labels the result. Purpose: Governed database answers.</remarks>
    public async Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var connectionIds = invocation.Agent.AllowedDatabaseConnectionIds;
        if (connectionIds.Count == 0) return ToolResult.Fail(Name, "agent has no database connections in scope");

        var templates = await _db.QueryTemplates.AsNoTracking()
            .Where(t => connectionIds.Contains(t.ConnectionId) && t.OrganizationId == invocation.OrganizationId)
            .ToListAsync(ct);
        var msg = invocation.Message.ToLowerInvariant();
        var template = templates.OrderByDescending(t => t.Name.Length)
            .FirstOrDefault(t => msg.Contains(t.Name.ToLowerInvariant()) || msg.Contains(t.Name.Replace('_', ' ').ToLowerInvariant()));
        if (template is null)
            return ToolResult.Fail(Name, "no approved template named in the request; available: " + string.Join(", ", templates.Select(t => t.Name)));

        var decision = AgentScopePolicy.CanQueryDatabase(invocation.Agent, template.ConnectionId);
        if (!decision.Allowed) return ToolResult.Fail(Name, decision.Reason);

        var connection = await _db.DatabaseConnections.AsNoTracking().FirstAsync(c => c.Id == template.ConnectionId, ct);
        if (!MandatoryAccess.CanRead(invocation.EffectiveLabel, connection.Label))
            return ToolResult.Fail(Name, "database label exceeds the request's effective label");
        if (!IsSafeSelect(template.Sql)) return ToolResult.Fail(Name, "template is not a single read-only SELECT");

        var supplied = Param.Matches(invocation.Message)
            .ToDictionary(m => m.Groups[1].Value.ToLowerInvariant(), m => m.Groups[2].Value.Trim('"', '\''));
        var missing = template.Parameters.Where(p => !supplied.ContainsKey(p.ToLowerInvariant())).ToList();
        if (missing.Count > 0) return ToolResult.Fail(Name, $"missing parameters: {string.Join(", ", missing)}");

        var csb = new SqliteConnectionStringBuilder(_secrets.Unprotect(connection.ProtectedConnectionString))
        {
            Mode = SqliteOpenMode.ReadOnly
        };
        await using var conn = new SqliteConnection(csb.ToString());
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = template.Sql;
        cmd.CommandTimeout = 10;
        foreach (var p in template.Parameters)
            cmd.Parameters.AddWithValue("$" + p, supplied[p.ToLowerInvariant()]);

        var sb = new StringBuilder();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var cols = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        sb.AppendLine(string.Join(" | ", cols));
        var rows = 0;
        while (await reader.ReadAsync(ct) && rows < Math.Clamp(template.MaxRows, 1, 1000))
        {
            sb.AppendLine(string.Join(" | ", Enumerable.Range(0, cols.Length).Select(i => reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture))));
            rows++;
        }
        return new ToolResult(true, $"Template '{template.Name}' ({rows} rows):\n{sb}", $"db:{connection.Name}/{template.Name}", connection.Label);
    }
}
