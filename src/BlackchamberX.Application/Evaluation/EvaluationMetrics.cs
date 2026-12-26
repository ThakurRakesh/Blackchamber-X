using System.Text.RegularExpressions;

namespace BlackchamberX.Application.Evaluation;

/// <summary>
/// NLP and QA evaluation metrics for agent and model assessment (Soup-style eval benchmarks).
/// Calculates ExactMatch, ContainsMatch, and Token-F1 (token harmonic mean of precision and recall).
/// </summary>
public static class EvaluationMetrics
{
    private static readonly Regex TokenRegex = new(@"\w+", RegexOptions.Compiled);

    /// <summary>Normalises text for comparison.</summary>
    /// <remarks>How it works: Lower-cases, strips punctuation and collapses spaces. Purpose: Makes evaluation scores robust to formatting.</remarks>
    public static string Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var words = TokenRegex.Matches(text.ToLowerInvariant()).Select(m => m.Value);
        return string.Join(" ", words);
    }

    /// <summary>Splits text into normalised words.</summary>
    /// <remarks>How it works: Normalises then splits on spaces. Purpose: Used by overlap metrics.</remarks>
    public static string[] Tokenize(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
        return TokenRegex.Matches(text.ToLowerInvariant()).Select(m => m.Value).ToArray();
    }

    /// <summary>Checks whether a prediction equals the reference.</summary>
    /// <remarks>How it works: Compares normalised strings, ignoring case. Purpose: Strict accuracy metric.</remarks>
    public static bool ExactMatch(string prediction, string reference)
        => string.Equals(Normalize(prediction), Normalize(reference), StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks whether a prediction contains the reference.</summary>
    /// <remarks>How it works: Compares normalised strings. Purpose: Lenient accuracy metric.</remarks>
    public static bool ContainsMatch(string prediction, string reference)
    {
        var normPred = Normalize(prediction);
        var normRef = Normalize(reference);
        if (string.IsNullOrEmpty(normRef)) return false;
        return normPred.Contains(normRef, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Computes token-level F1 score between prediction and ground truth reference.
    /// Precision = |pred ∩ ref| / |pred|
    /// Recall = |pred ∩ ref| / |ref|
    /// F1 = 2 * Precision * Recall / (Precision + Recall)
    /// </summary>
    public static double TokenF1(string prediction, string reference)
    {
        var predTokens = Tokenize(prediction);
        var refTokens = Tokenize(reference);

        if (predTokens.Length == 0 && refTokens.Length == 0) return 1.0;
        if (predTokens.Length == 0 || refTokens.Length == 0) return 0.0;

        // Build multiset counts for reference tokens
        var refCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in refTokens)
        {
            refCounts[t] = refCounts.GetValueOrDefault(t) + 1;
        }

        var common = 0;
        var predCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in predTokens)
        {
            var cur = predCounts.GetValueOrDefault(t);
            if (cur < refCounts.GetValueOrDefault(t))
            {
                common++;
                predCounts[t] = cur + 1;
            }
        }

        if (common == 0) return 0.0;

        var precision = common / (double)predTokens.Length;
        var recall = common / (double)refTokens.Length;
        return (2.0 * precision * recall) / (precision + recall);
    }
}
