using System.Security.Cryptography;
using System.Text;

namespace BlackchamberX.Infrastructure.Runtime;

/// <summary>
/// Deterministic offline embedder: hashed bag of word unigrams + bigrams + character trigrams into a
/// fixed 512-d vector. It is lexical, not semantic, but stable across processes and machines (it uses
/// a fixed hash, not string.GetHashCode, which is randomized per process), so stored vectors stay valid.
/// </summary>
public static class HashingEmbedder
{
    public const int Dimensions = 512;

    /// <summary>Embeds text without a model.</summary>
    /// <remarks>How it works: Hashes words and word pairs into a fixed vector and normalises it. Purpose: Offline semantic search.</remarks>
    public static float[] Embed(string text)
    {
        var v = new float[Dimensions];
        if (string.IsNullOrWhiteSpace(text)) return v;

        var words = text.ToLowerInvariant()
            .Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(Stem)
            .Where(w => w.Length > 1)
            .ToArray();

        foreach (var w in words) Add(v, "w:" + w, 1.0f);
        for (var i = 0; i + 1 < words.Length; i++) Add(v, "b:" + words[i] + " " + words[i + 1], 0.5f);
        foreach (var w in words)
        {
            var padded = $"#{w}#";
            for (var i = 0; i + 3 <= padded.Length; i++) Add(v, "c:" + padded.Substring(i, 3), 0.25f);
        }

        var norm = (float)Math.Sqrt(v.Sum(x => x * x));
        if (norm > 0) for (var i = 0; i < v.Length; i++) v[i] /= norm;
        return v;
    }

    /// <summary>Adds one hashed feature.</summary>
    /// <remarks>How it works: SHA-256 picks the slot and sign. Purpose: Feature hashing.</remarks>
    private static void Add(float[] v, string feature, float weight)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(feature), hash);
        var idx = (int)(BitConverter.ToUInt32(hash) % Dimensions);
        var sign = (hash[4] & 1) == 0 ? 1f : -1f;
        v[idx] += sign * weight;
    }

    /// <summary>Strips common English suffixes.</summary>
    /// <remarks>How it works: Removes -ing, -ed, -s. Purpose: Word forms match.</remarks>
    private static string Stem(string w)
    {
        if (w.Length > 5 && w.EndsWith("ing")) return w[..^3];
        if (w.Length > 4 && w.EndsWith("ed")) return w[..^2];
        if (w.Length > 3 && w.EndsWith("es")) return w[..^2];
        if (w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss")) return w[..^1];
        return w;
    }

    private static readonly char[] Separators =
        { ' ', '\n', '\r', '\t', '.', ',', ';', ':', '!', '?', '(', ')', '[', ']', '"', '\'', '/', '\\', '-', '_', '*', '#', '<', '>', '=' };
}
