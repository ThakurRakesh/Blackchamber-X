using System.Net;
using System.Text;

namespace BlackchamberX.Infrastructure.LocalModels;

public sealed record CompressionResult(string Text, int TokensBefore, int TokensAfter, bool Native)
{
    public int TokensSaved => Math.Max(0, TokensBefore - TokensAfter);
    public double PercentSaved => TokensBefore == 0 ? 0 : Math.Round(100.0 * TokensSaved / TokensBefore, 1);
}

public sealed record SearchDocument(string Id, string Title, string Text);
public sealed record ReadableHit(string Id, string Title, double Score, string SnippetHtml, string SnippetText);

/// <summary>
/// "Magnitude" token saver and readable search, backed by the C++ engine:
/// query-aware context compression (keeps the sentences that answer the question, drops near-duplicates,
/// stays inside a token budget), BM25 ranking with stemming, and highlighted snippets.
/// Managed fallbacks keep everything working when the native engine is missing.
/// </summary>
public static class TokenSaver
{
    /// <summary>Estimates the tokens in a text.</summary>
    /// <remarks>How it works: C++ estimate (about four bytes per token, never fewer than words), managed fallback otherwise. Purpose: Budgets and savings figures.</remarks>
    public static int EstimateTokens(string text)
        => BcxNative.IsAvailable ? BcxNative.bcx_estimate_tokens(BcxNative.Utf8(text)) : ManagedEstimate(text);

    /// <summary>Managed token estimate.</summary>
    /// <remarks>How it works: max(words, bytes / 4). Purpose: Fallback without the engine.</remarks>
    private static int ManagedEstimate(string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return Math.Max(words, (Encoding.UTF8.GetByteCount(text) + 3) / 4);
    }

    /// <summary>Keeps only the parts of a context that answer a question.</summary>
    /// <remarks>How it works: C++ BM25 sentence scoring, near-duplicate removal and a token budget; falls back to a simple cut. Purpose: Fewer tokens, better answers.</remarks>
    public static CompressionResult Compress(string? query, string context, int budgetTokens)
    {
        context ??= "";
        budgetTokens = Math.Clamp(budgetTokens, 16, 1_000_000);
        var before = EstimateTokens(context);
        if (BcxNative.IsAvailable)
        {
            var q = BcxNative.Utf8(query);
            var c = BcxNative.Utf8(context);
            var text = BcxNative.ReadString((b, cap) => BcxNative.bcx_compress(q, c, budgetTokens, b, cap), Math.Max(4096, context.Length / 2));
            return new CompressionResult(text, before, EstimateTokens(text), true);
        }
        // fallback: keep the start within the budget
        var limit = budgetTokens * 4;
        var cut = context.Length <= limit ? context : context[..limit] + "…";
        return new CompressionResult(cut, before, ManagedEstimate(cut), false);
    }

    /// <summary>Shrinks older chat turns so the conversation fits the budget; the newest turns stay verbatim.</summary>
    public static (List<LocalChatMessage> messages, CompressionResult? stats) CompressHistory(IReadOnlyList<LocalChatMessage> messages, int budgetTokens, int keepRecent = 4)
    {
        var total = messages.Sum(m => EstimateTokens(m.Content));
        if (total <= budgetTokens || messages.Count <= keepRecent + 1) return (messages.ToList(), null);
        var system = messages.Where(m => m.Role == "system").ToList();
        var turns = messages.Where(m => m.Role != "system").ToList();
        var recent = turns.Skip(Math.Max(0, turns.Count - keepRecent)).ToList();
        var older = turns.Take(turns.Count - recent.Count).ToList();
        var query = recent.LastOrDefault(m => m.Role == "user")?.Content ?? "";
        var olderText = string.Join("\n\n", older.Select(m => $"{m.Role}: {m.Content}"));
        var room = Math.Max(64, budgetTokens - recent.Sum(m => EstimateTokens(m.Content)) - system.Sum(m => EstimateTokens(m.Content)));
        var c = Compress(query, olderText, room);
        var result = new List<LocalChatMessage>(system) { new("system", "Earlier conversation (condensed):\n" + c.Text) };
        result.AddRange(recent);
        return (result, c with { TokensBefore = total, TokensAfter = result.Sum(m => EstimateTokens(m.Content)) });
    }

    /// <summary>Snippet with the query words wrapped in &lt;mark&gt; (HTML-safe) plus a plain version.</summary>
    public static (string html, string text) Snippet(string text, string query, int maxChars = 220)
    {
        string raw;
        if (BcxNative.IsAvailable)
        {
            var t = BcxNative.Utf8(text);
            var q = BcxNative.Utf8(query);
            raw = BcxNative.ReadString((b, c) => BcxNative.bcx_snippet(t, q, maxChars, b, c), maxChars * 2 + 64);
        }
        else raw = text.Length <= maxChars ? text : text[..maxChars] + " …";
        var html = WebUtility.HtmlEncode(raw).Replace("\u0002", "<mark>").Replace("\u0003", "</mark>");
        return (html, raw.Replace("\u0002", "").Replace("\u0003", ""));
    }

    /// <summary>BM25 search over the given documents with readable, highlighted snippets.</summary>
    public static IReadOnlyList<ReadableHit> Search(IReadOnlyList<SearchDocument> docs, string query, int k = 10, int snippetChars = 220)
    {
        k = Math.Clamp(k, 1, 100);
        var ranked = new List<(int index, double score)>();
        if (BcxNative.IsAvailable)
        {
            var h = BcxNative.bcx_bm25_create();
            try
            {
                for (var i = 0; i < docs.Count; i++) BcxNative.bcx_bm25_add(h, i, BcxNative.Utf8(docs[i].Title + "\n" + docs[i].Text));
                var ids = new long[k];
                var scores = new float[k];
                var n = BcxNative.bcx_bm25_search(h, BcxNative.Utf8(query), k, ids, scores);
                for (var i = 0; i < n; i++) ranked.Add(((int)ids[i], scores[i]));
            }
            finally { BcxNative.bcx_bm25_free(h); }
        }
        else
        {
            var terms = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            ranked = docs.Select((d, i) => (i, (double)terms.Count(t => (d.Title + " " + d.Text).Contains(t, StringComparison.OrdinalIgnoreCase))))
                .Where(x => x.Item2 > 0).OrderByDescending(x => x.Item2).Take(k).ToList();
        }
        return ranked.Select(r =>
        {
            var d = docs[r.index];
            var (html, text) = Snippet(d.Text, query, snippetChars);
            return new ReadableHit(d.Id, d.Title, Math.Round(r.score, 4), html, text);
        }).ToList();
    }
}

/// <summary>Vector magnitude and similarity, native when available.</summary>
public static class NativeVectors
{
    /// <summary>Length (L2 magnitude) of a vector.</summary>
    /// <remarks>How it works: C++ kernel or a managed loop. Purpose: Vector maths.</remarks>
    public static float Magnitude(float[] v)
    {
        if (v.Length == 0) return 0;
        if (BcxNative.IsAvailable) return BcxNative.bcx_l2norm(v, v.Length);
        double s = 0;
        foreach (var x in v) s += x * x;
        return (float)Math.Sqrt(s);
    }

    /// <summary>Cosine similarity of two vectors.</summary>
    /// <remarks>How it works: C++ kernel or a managed loop. Purpose: Semantic search.</remarks>
    public static double Cosine(float[] a, float[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) return 0;
        if (BcxNative.IsAvailable) return BcxNative.bcx_cosine(a, b, a.Length);
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        return na == 0 || nb == 0 ? 0 : dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }

    /// <summary>Top-k rows of <paramref name="rows"/> by cosine to <paramref name="query"/>.</summary>
    public static IReadOnlyList<(int index, double score)> TopK(IReadOnlyList<float[]> rows, float[] query, int k)
    {
        if (rows.Count == 0 || k <= 0) return Array.Empty<(int, double)>();
        var dim = query.Length;
        if (BcxNative.IsAvailable && rows.All(r => r.Length == dim))
        {
            var m = new float[rows.Count * dim];
            for (var i = 0; i < rows.Count; i++) Array.Copy(rows[i], 0, m, i * dim, dim);
            k = Math.Min(k, rows.Count);
            var idx = new int[k];
            var sc = new float[k];
            var n = BcxNative.bcx_topk_cosine(m, rows.Count, dim, query, k, idx, sc, 0);
            return Enumerable.Range(0, n).Select(i => (idx[i], (double)sc[i])).ToList();
        }
        return rows.Select((r, i) => (i, Cosine(r, query))).OrderByDescending(x => x.Item2).Take(k).ToList();
    }
}
