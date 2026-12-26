using System.Text.RegularExpressions;

namespace BlackchamberX.Application.Retrieval;

public enum QueryIntent { Factual, HowTo, Comparison, Troubleshooting, FindDocument }

public sealed record RewrittenQuery(string Original, string Rewritten, QueryIntent Intent, IReadOnlyList<string> Removed, IReadOnlyList<string> Alternates);

/// <summary>
/// Heuristic query rewriting before retrieval, ported from rag-from-scratch's query-rewriter
/// (MIT, Patric Gutersohn): normalize (invisible chars, repeated punctuation, smart quotes),
/// classify intent, strip filler/politeness phrases, and expand acronyms on word boundaries.
/// Offline and deterministic; only used for retrieval — the model still sees the user's own words.
/// </summary>
public static class QueryRewriter
{
    private static readonly string[] Filler =
    {
        "can you please", "could you please", "would you please", "can you", "could you", "would you",
        "please", "kindly", "i want to know", "i would like to know", "i'd like to know", "tell me",
        "i need to know", "do you know", "help me understand", "quick question", "hey", "hi", "hello", "thanks", "thank you"
    };

    /// <summary>Normalises a search query.</summary>
    /// <remarks>How it works: Trims, lower-cases and collapses spaces. Purpose: Gives stable retrieval input.</remarks>
    public static string Normalize(string query)
    {
        if (string.IsNullOrEmpty(query)) return string.Empty;
        var s = Regex.Replace(query, "[​-‍﻿\u0000-\u001F\u007F-\u009F]", " ");
        s = Regex.Replace(s, @"\?+", "?");
        s = Regex.Replace(s, "!+", "!");
        s = Regex.Replace(s, @"\.{2,}", ".");
        s = Regex.Replace(s, ",+", ",");
        s = s.Replace('“', '"').Replace('”', '"').Replace('‘', '\'').Replace('’', '\'');
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    /// <summary>Guesses what a query wants.</summary>
    /// <remarks>How it works: Keyword rules for definition, how-to, comparison and lookup. Purpose: Lets retrieval tune ranking per intent.</remarks>
    public static QueryIntent ClassifyIntent(string query)
    {
        var q = query.ToLowerInvariant();
        if (Regex.IsMatch(q, @"\bvs\.?\b|\bversus\b|\bdifference between\b|\bcompare\b|\bcomparison\b")) return QueryIntent.Comparison;
        if (Regex.IsMatch(q, @"\berror\b|\bnot working\b|\bfix\b|\bdebug\b|\bissue\b|\bproblem\b|\bfault\b|\bfail")) return QueryIntent.Troubleshooting;
        if (Regex.IsMatch(q, @"\bhow (do|to|can)\b|\bsteps?\b|\bprocedure\b|\bguide\b")) return QueryIntent.HowTo;
        if (Regex.IsMatch(q, @"\bfind\b|\bsearch\b|\bwhere (is|can i)\b|\blocate\b")) return QueryIntent.FindDocument;
        return QueryIntent.Factual;
    }

    /// <summary>Removes filler words from a query.</summary>
    /// <remarks>How it works: Drops polite and filler phrases and reports what was removed. Purpose: Improves keyword retrieval.</remarks>
    public static (string Cleaned, IReadOnlyList<string> Removed) StripFiller(string query)
    {
        var removed = new List<string>();
        var cleaned = query.ToLowerInvariant();
        foreach (var phrase in Filler.OrderByDescending(p => p.Length))
        {
            var re = new Regex($@"\b{Regex.Escape(phrase)}\b[,.]?\s*", RegexOptions.IgnoreCase);
            if (!re.IsMatch(cleaned)) continue;
            removed.Add(phrase);
            cleaned = re.Replace(cleaned, " ");
        }
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
        return (cleaned.Length == 0 ? query.ToLowerInvariant() : cleaned, removed);
    }

    /// <summary>Acronym entries are "ABBR=full form"; expansion keeps the acronym too so both forms match.</summary>
    public static string ExpandAcronyms(string query, IEnumerable<string> acronyms)
    {
        var output = query;
        foreach (var entry in acronyms)
        {
            var eq = entry.IndexOf('=');
            if (eq <= 0) continue;
            var abbr = entry[..eq].Trim();
            var full = entry[(eq + 1)..].Trim();
            if (abbr.Length == 0 || full.Length == 0) continue;
            output = Regex.Replace(output, $@"\b{Regex.Escape(abbr)}\b", $"{abbr} {full}", RegexOptions.IgnoreCase);
        }
        return Regex.Replace(output, @"\s+", " ").Trim();
    }

    /// <summary>Rewrites a query for retrieval.</summary>
    /// <remarks>How it works: Normalises, strips filler, expands acronyms and classifies intent. Purpose: Better recall from the same question.</remarks>
    public static RewrittenQuery Rewrite(string query, IEnumerable<string>? acronyms = null)
    {
        var normalized = Normalize(query);
        var intent = ClassifyIntent(normalized);
        var (cleaned, removed) = StripFiller(normalized);
        var expanded = ExpandAcronyms(cleaned, acronyms ?? Array.Empty<string>());
        var alternates = new List<string>();
        if (!string.Equals(expanded, normalized, StringComparison.OrdinalIgnoreCase)) alternates.Add(normalized);
        return new RewrittenQuery(query, expanded, intent, removed, alternates);
    }
}
