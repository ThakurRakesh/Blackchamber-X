using System.Text.RegularExpressions;
using BlackchamberX.Domain.Security;

namespace BlackchamberX.Application.Guardrails;

public sealed record GuardedOutput(string Text, IReadOnlyList<string> Redactions, bool Blocked, string? BlockReason);

/// <summary>
/// Data-loss-prevention filter applied to every model answer before it leaves the Studio:
/// redacts credentials/keys, blocks text carrying classification markings above the request's
/// effective label, and strips any leaked system-prompt sections.
/// </summary>
public sealed class OutputGuard
{
    /// <summary>Patterns for secrets that must never leave the server.</summary>
    /// <remarks>How it works: Compiled regexes for private keys, API keys, cards and similar. Purpose: Used by the output DLP filter.</remarks>
    private static readonly (Regex Pattern, string Name)[] SecretPatterns =
    {
        (new Regex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z ]*PRIVATE KEY-----", RegexOptions.Compiled), "private-key"),
        (new Regex(@"\bclms_[A-Za-z0-9_\-]{20,}\b", RegexOptions.Compiled), "studio-api-key"),
        (new Regex(@"\b(sk|pk|rk)-[A-Za-z0-9]{20,}\b", RegexOptions.Compiled), "api-key"),
        (new Regex(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.Compiled), "aws-key"),
        (new Regex(@"\$argon2id\$[^\s]+", RegexOptions.Compiled), "password-hash"),
        (new Regex(@"(?i)\b(password|passwd|pwd|secret|token)\s*[:=]\s*\S{4,}", RegexOptions.Compiled), "credential-assignment"),
        (new Regex(@"(?i)\b(server|data source|host)=[^;]+;[^\n]*(password|pwd)=[^;\s]+", RegexOptions.Compiled), "connection-string"),
    };

    private static readonly Regex MarkingPattern = new(
        @"\b(TOP\s+SECRET|SECRET|CONFIDENTIAL|RESTRICTED)\s*//\s*[A-Z0-9/ ]+|\((TS|S|C|R)(//[A-Z0-9/]+)?\)|\b(TOP\s+SECRET|SECRET|CONFIDENTIAL)\b",
        RegexOptions.Compiled);

    /// <summary>Filters an answer before it is returned.</summary>
    /// <remarks>How it works: Redacts secrets, checks classification markings against the caller's label and blocks system-prompt echoes. Purpose: Last line of defence for every answer.</remarks>
    public GuardedOutput Apply(string text, SecurityLabel effectiveLabel, string? systemPrompt = null)
    {
        var redactions = new List<string>();
        var result = text;

        foreach (var (pattern, name) in SecretPatterns)
        {
            if (!pattern.IsMatch(result)) continue;
            redactions.Add(name);
            result = pattern.Replace(result, $"[REDACTED:{name}]");
        }

        // any marking in the answer above what this request may see is a spill: block the whole answer
        foreach (Match m in MarkingPattern.Matches(result))
        {
            var level = ParseLevel(m.Value);
            if (level > effectiveLabel.Level)
                return new GuardedOutput(string.Empty, redactions, true,
                    $"output contained marking '{m.Value.Trim()}' above effective label {effectiveLabel.Marking}");
        }

        // system-prompt echo: if a long contiguous span of the hidden instructions appears verbatim, block
        if (!string.IsNullOrWhiteSpace(systemPrompt) && systemPrompt.Length > 80)
        {
            for (var i = 0; i + 80 <= systemPrompt.Length; i += 40)
            {
                if (result.Contains(systemPrompt.Substring(i, 80), StringComparison.Ordinal))
                    return new GuardedOutput(string.Empty, redactions, true, "output echoed hidden instructions");
            }
        }

        return new GuardedOutput(result, redactions, false, null);
    }

    /// <summary>Parses a classification marking.</summary>
    /// <remarks>How it works: Maps strings such as SECRET or TOP SECRET to levels. Purpose: Used to catch answers marked above the caller's clearance.</remarks>
    private static ClassificationLevel ParseLevel(string marking)
    {
        var m = marking.ToUpperInvariant().Replace(" ", "");
        if (m.StartsWith("TOPSECRET") || m.StartsWith("(TS")) return ClassificationLevel.TopSecret;
        if (m.StartsWith("SECRET") || m.StartsWith("(S")) return ClassificationLevel.Secret;
        if (m.StartsWith("CONFIDENTIAL") || m.StartsWith("(C")) return ClassificationLevel.Confidential;
        if (m.StartsWith("RESTRICTED") || m.StartsWith("(R")) return ClassificationLevel.Restricted;
        return ClassificationLevel.Unclassified;
    }
}
