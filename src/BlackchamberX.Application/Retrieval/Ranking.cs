using System.Text.RegularExpressions;

namespace BlackchamberX.Application.Retrieval;

/// <summary>Okapi BM25 over an in-memory set of documents (k1 = 1.2, b = 0.75).</summary>
public sealed class Bm25
{
    private readonly List<string[]> _docs;
    private readonly Dictionary<string, int> _df = new();
    private readonly double _avgLen;
    public double K1 { get; init; } = 1.2;
    public double B { get; init; } = 0.75;

    /// <summary>Builds a BM25 index.</summary>
    /// <remarks>How it works: Tokenises documents and counts term frequencies. Purpose: Keyword ranking.</remarks>
    public Bm25(IEnumerable<string> documents)
    {
        _docs = documents.Select(Tokenize).ToList();
        foreach (var d in _docs)
            foreach (var t in d.Distinct()) _df[t] = _df.GetValueOrDefault(t) + 1;
        _avgLen = _docs.Count == 0 ? 0 : _docs.Average(d => d.Length);
    }

    /// <summary>Splits text into lower-case terms.</summary>
    /// <remarks>How it works: Regex on letters and digits (hyphens kept). Purpose: Shared by the BM25 ranker.</remarks>
    public static string[] Tokenize(string text)
        => Regex.Matches(text.ToLowerInvariant(), @"[\p{L}\p{N}][\p{L}\p{N}\-]*")
            .Select(m => Stem(m.Value)).Where(t => t.Length > 1 && !StopWords.Contains(t)).ToArray();

    /// <summary>Scores every document for a query with BM25.</summary>
    /// <remarks>How it works: Uses term frequency, document frequency and length normalisation. Purpose: Keyword half of hybrid retrieval.</remarks>
    public double[] Score(string query)
    {
        var q = Tokenize(query).Distinct().ToArray();
        var n = _docs.Count;
        var scores = new double[n];
        foreach (var term in q)
        {
            if (!_df.TryGetValue(term, out var df)) continue;
            var idf = Math.Log(1 + (n - df + 0.5) / (df + 0.5));
            for (var i = 0; i < n; i++)
            {
                var tf = _docs[i].Count(t => t == term);
                if (tf == 0) continue;
                var len = _docs[i].Length;
                scores[i] += idf * tf * (K1 + 1) / (tf + K1 * (1 - B + B * len / Math.Max(1, _avgLen)));
            }
        }
        return scores;
    }

    /// <summary>Strips common English suffixes.</summary>
    /// <remarks>How it works: Removes -ing, -ed, -s and similar endings. Purpose: Matches word forms such as test and testing.</remarks>
    private static string Stem(string w)
    {
        if (w.Length > 5 && w.EndsWith("ing")) return w[..^3];
        if (w.Length > 4 && w.EndsWith("ed")) return w[..^2];
        if (w.Length > 3 && w.EndsWith("es")) return w[..^2];
        if (w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss")) return w[..^1];
        return w;
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "the","an","and","or","of","to","in","on","for","is","are","was","were","be","it","this","that","with","as","by","at",
        "from","what","which","who","how","does","do","did","can","could","should","would","will","my","your","our","me","you","we"
    };
}

public static class Fusion
{
    /// <summary>Reciprocal-rank fusion: score = Σ 1/(k + rank). Robust to scores on different scales.</summary>
    public static Dictionary<int, double> ReciprocalRank(IEnumerable<IReadOnlyList<int>> rankings, int k = 60)
    {
        var fused = new Dictionary<int, double>();
        foreach (var ranking in rankings)
            for (var r = 0; r < ranking.Count; r++)
                fused[ranking[r]] = fused.GetValueOrDefault(ranking[r]) + 1.0 / (k + r + 1);
        return fused;
    }

    /// <summary>Min-max normalisation to [0,1].</summary>
    public static double[] Normalize(double[] scores)
    {
        if (scores.Length == 0) return scores;
        double min = scores.Min(), max = scores.Max();
        return max - min < 1e-12 ? scores.Select(s => s > 0 ? 1.0 : 0.0).ToArray() : scores.Select(s => (s - min) / (max - min)).ToArray();
    }

    /// <summary>
    /// Maximal marginal relevance: greedily pick items that are relevant AND unlike what was already
    /// picked, so near-duplicate chunks don't crowd out other evidence.
    /// </summary>
    public static List<int> Mmr(IReadOnlyList<double> relevance, Func<int, int, double> similarity, int take, double lambda)
    {
        var selected = new List<int>();
        var remaining = Enumerable.Range(0, relevance.Count).ToHashSet();
        while (selected.Count < take && remaining.Count > 0)
        {
            var best = remaining.MaxBy(i =>
                lambda * relevance[i] - (1 - lambda) * (selected.Count == 0 ? 0 : selected.Max(j => similarity(i, j))));
            selected.Add(best);
            remaining.Remove(best);
        }
        return selected;
    }
}

/// <summary>Context budgeting (leantoken: every response has an explicit token limit).</summary>
public static class TokenBudget
{
    /// <summary>Conservative estimate: ~4 characters per token for English, never less than one per word.</summary>
    public static int Estimate(string text)
        => string.IsNullOrEmpty(text) ? 0 : Math.Max((text.Length + 3) / 4, text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);

    /// <summary>Takes items in order while they fit; the first item that doesn't fit is truncated to the remainder (if useful).</summary>
    public static List<(T Item, string Text)> Pack<T>(IEnumerable<T> items, Func<T, string> text, int budgetTokens, int minUsefulTokens = 40)
    {
        var packed = new List<(T, string)>();
        var used = 0;
        foreach (var item in items)
        {
            var t = text(item);
            var cost = Estimate(t);
            if (used + cost <= budgetTokens)
            {
                packed.Add((item, t));
                used += cost;
                continue;
            }
            var left = budgetTokens - used;
            if (left >= minUsefulTokens)
                packed.Add((item, t[..Math.Min(t.Length, left * 4)] + " …"));
            break;
        }
        return packed;
    }
}
