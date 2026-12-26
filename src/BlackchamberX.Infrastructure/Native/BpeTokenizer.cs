using System.Text;
using System.Text.RegularExpressions;

namespace BlackchamberX.Infrastructure.Native;

/// <summary>
/// Byte-level BPE tokenizer trained from scratch on the approved dataset. Ids 0-255 are raw bytes,
/// 256 is the end-of-text marker, and every id above is a learned merge. Any UTF-8 text round-trips.
/// </summary>
public sealed class BpeTokenizer
{
    public const int EndOfText = 256;
    private const int FirstMergeId = 257;

    private static readonly Regex PreTokenizer = new(@" ?[\p{L}\p{N}]+| ?[^\s\p{L}\p{N}]+|\s+(?!\S)|\s+", RegexOptions.Compiled);

    /// <summary>Ordered merges: (left, right) → new id = FirstMergeId + index.</summary>
    public List<(int Left, int Right)> Merges { get; } = new();

    private Dictionary<(int, int), int> _rank = new();
    private byte[][] _vocab = Array.Empty<byte[]>();
    private readonly Dictionary<string, int[]> _cache = new();

    public int VocabSize => FirstMergeId + Merges.Count;

    /// <summary>Trains a byte-level BPE tokenizer on a corpus.</summary>
    /// <remarks>How it works: Repeatedly merges the most frequent pair until the vocabulary size is reached. Purpose: Tokenizers that know only the approved data.</remarks>
    public static BpeTokenizer Train(string corpus, int targetVocab, int minPairCount = 2)
    {
        var tok = new BpeTokenizer();
        targetVocab = Math.Max(targetVocab, FirstMergeId);

        // word-level counts so pair statistics are computed per unique pre-token
        var words = new Dictionary<string, int>();
        foreach (Match m in PreTokenizer.Matches(corpus))
            words[m.Value] = words.GetValueOrDefault(m.Value) + 1;

        var seqs = words.Select(w => (ids: Encoding.UTF8.GetBytes(w.Key).Select(b => (int)b).ToList(), count: w.Value)).ToList();

        while (tok.VocabSize < targetVocab)
        {
            var pairs = new Dictionary<(int, int), int>();
            foreach (var (ids, count) in seqs)
                for (var i = 0; i + 1 < ids.Count; i++)
                {
                    var key = (ids[i], ids[i + 1]);
                    pairs[key] = pairs.GetValueOrDefault(key) + count;
                }
            if (pairs.Count == 0) break;

            var best = pairs.OrderByDescending(p => p.Value).ThenBy(p => p.Key.Item1).ThenBy(p => p.Key.Item2).First();
            if (best.Value < minPairCount) break;

            var newId = tok.VocabSize;
            tok.Merges.Add(best.Key);
            foreach (var (ids, _) in seqs) MergeInPlace(ids, best.Key, newId);
        }

        tok.Build();
        return tok;
    }

    /// <summary>Rebuilds a tokenizer from saved merges.</summary>
    /// <remarks>How it works: Adds the merges and builds the rank table. Purpose: Loading saved models.</remarks>
    public static BpeTokenizer FromMerges(IEnumerable<int[]> merges)
    {
        var tok = new BpeTokenizer();
        foreach (var m in merges) tok.Merges.Add((m[0], m[1]));
        tok.Build();
        return tok;
    }

    /// <summary>Builds the merge rank table.</summary>
    /// <remarks>How it works: Maps each pair to its order. Purpose: Fast encoding.</remarks>
    private void Build()
    {
        _rank = new Dictionary<(int, int), int>();
        for (var i = 0; i < Merges.Count; i++) _rank[Merges[i]] = i;

        _vocab = new byte[VocabSize][];
        for (var b = 0; b < 256; b++) _vocab[b] = new[] { (byte)b };
        _vocab[EndOfText] = Array.Empty<byte>();
        for (var i = 0; i < Merges.Count; i++)
            _vocab[FirstMergeId + i] = _vocab[Merges[i].Left].Concat(_vocab[Merges[i].Right]).ToArray();
        _cache.Clear();
    }

    /// <summary>Encodes text into token ids.</summary>
    /// <remarks>How it works: UTF-8 bytes, then the lowest-ranked merges applied repeatedly. Purpose: Model input.</remarks>
    public List<int> Encode(string text)
    {
        var result = new List<int>();
        foreach (Match m in PreTokenizer.Matches(text))
        {
            if (!_cache.TryGetValue(m.Value, out var ids))
            {
                var seq = Encoding.UTF8.GetBytes(m.Value).Select(b => (int)b).ToList();
                while (seq.Count >= 2)
                {
                    var bestRank = int.MaxValue;
                    (int, int) bestPair = default;
                    for (var i = 0; i + 1 < seq.Count; i++)
                        if (_rank.TryGetValue((seq[i], seq[i + 1]), out var r) && r < bestRank)
                        {
                            bestRank = r;
                            bestPair = (seq[i], seq[i + 1]);
                        }
                    if (bestRank == int.MaxValue) break;
                    MergeInPlace(seq, bestPair, FirstMergeId + bestRank);
                }
                ids = seq.ToArray();
                if (_cache.Count < 50_000) _cache[m.Value] = ids;
            }
            result.AddRange(ids);
        }
        return result;
    }

    /// <summary>Decodes token ids back into text.</summary>
    /// <remarks>How it works: Expands each id to its bytes and decodes UTF-8. Purpose: Model output.</remarks>
    public string Decode(IEnumerable<int> ids)
    {
        var bytes = new List<byte>();
        foreach (var id in ids)
            if (id >= 0 && id < _vocab.Length) bytes.AddRange(_vocab[id]);
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    /// <summary>Replaces every occurrence of a pair with a merged id.</summary>
    /// <remarks>How it works: One pass with a write pointer. Purpose: BPE training and encoding.</remarks>
    private static void MergeInPlace(List<int> ids, (int, int) pair, int newId)
    {
        var w = 0;
        for (var r = 0; r < ids.Count; r++)
        {
            if (r + 1 < ids.Count && ids[r] == pair.Item1 && ids[r + 1] == pair.Item2)
            {
                ids[w++] = newId;
                r++;
            }
            else ids[w++] = ids[r];
        }
        ids.RemoveRange(w, ids.Count - w);
    }
}
