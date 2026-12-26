using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.Json;

namespace BlackchamberX.Infrastructure.Native;

/// <summary>
/// A feed-forward expert in a Mixture-of-Experts (MoE) block.
/// Re-implemented with attribution to the edge0 architecture for edge-native inference.
/// </summary>
public sealed class MoeExpert
{
    public int Index { get; }
    public Mat W1 { get; }
    public Mat B1 { get; }
    public Mat W2 { get; }
    public Mat B2 { get; }

    public IEnumerable<Mat> Params => new[] { W1, B1, W2, B2 };

    /// <summary>Creates the moe expert.</summary>
    /// <remarks>How it works: Stores its dependencies (index, c, rng, std, projStd). Purpose: Created by dependency injection or by its owner.</remarks>
    public MoeExpert(int index, int c, Random rng, float std, float projStd)
    {
        Index = index;
        W1 = Mat.Randn(c, 4 * c, rng, std);
        B1 = Mat.Filled(1, 4 * c, 0f);
        W2 = Mat.Randn(4 * c, c, rng, projStd);
        B2 = Mat.Filled(1, c, 0f);
    }

    /// <summary>Creates the moe expert.</summary>
    /// <remarks>How it works: Stores its dependencies (index, w1, b1, w2, b2). Purpose: Created by dependency injection or by its owner.</remarks>
    public MoeExpert(int index, Mat w1, Mat b1, Mat w2, Mat b2)
    {
        Index = index;
        W1 = w1;
        B1 = b1;
        W2 = w2;
        B2 = b2;
    }

    /// <summary>Runs one expert's feed-forward network.</summary>
    /// <remarks>How it works: Two matmuls with GELU in between. Purpose: Mixture-of-Experts.</remarks>
    public Mat Forward(Mat x)
    {
        var h1 = Ops.AddBias(Ops.MatMul(x, W1), B1);
        var act = Ops.Gelu(h1);
        return Ops.AddBias(Ops.MatMul(act, W2), B2);
    }
}

/// <summary>
/// Router network that computes gating logits and selects Top-K experts with softmax weights.
/// Re-implemented with attribution to edge0.
/// </summary>
public sealed class MoeRouter
{
    public Mat Wg { get; }
    public int NumExperts { get; }
    public int TopK { get; }

    public IEnumerable<Mat> Params => new[] { Wg };

    /// <summary>Creates the moe router.</summary>
    /// <remarks>How it works: Stores its dependencies (c, numExperts, topK, rng, std). Purpose: Created by dependency injection or by its owner.</remarks>
    public MoeRouter(int c, int numExperts, int topK, Random rng, float std)
    {
        NumExperts = Math.Max(1, numExperts);
        TopK = Math.Clamp(topK, 1, NumExperts);
        Wg = Mat.Randn(c, NumExperts, rng, std);
    }

    /// <summary>Creates the moe router.</summary>
    /// <remarks>How it works: Stores its dependencies (wg, topK). Purpose: Created by dependency injection or by its owner.</remarks>
    public MoeRouter(Mat wg, int topK)
    {
        Wg = wg;
        NumExperts = wg.Cols;
        TopK = Math.Clamp(topK, 1, NumExperts);
    }

    public sealed record RouteSelection(int ExpertIndex, float Weight);

    /// <summary>Chooses experts for each token.</summary>
    /// <remarks>How it works: Softmax over gate logits, keeps the top-k with weights. Purpose: Sparse routing.</remarks>
    public IReadOnlyList<RouteSelection>[] Route(Mat x)
    {
        // Gating logits: [T x NumExperts]
        var logits = Ops.MatMul(x, Wg);
        int t = logits.Rows;
        int e = logits.Cols;
        var result = new IReadOnlyList<RouteSelection>[t];

        for (var i = 0; i < t; i++)
        {
            var offset = i * e;
            // Find top-K
            var pairs = new (int idx, float val)[e];
            for (var j = 0; j < e; j++) pairs[j] = (j, logits.Data[offset + j]);
            Array.Sort(pairs, (a, b) => b.val.CompareTo(a.val));

            var top = pairs.Take(TopK).ToArray();
            var maxLogit = top[0].val;

            // Softmax over top-K
            float sumExp = 0f;
            var expVals = new float[TopK];
            for (var k = 0; k < TopK; k++)
            {
                expVals[k] = MathF.Exp(top[k].val - maxLogit);
                sumExp += expVals[k];
            }

            var selections = new List<RouteSelection>(TopK);
            for (var k = 0; k < TopK; k++)
            {
                var weight = expVals[k] / Math.Max(1e-9f, sumExp);
                selections.Add(new RouteSelection(top[k].idx, weight));
            }
            result[i] = selections;
        }

        return result;
    }
}

/// <summary>
/// Memory-mapped file store for offloading expert weights to disk, paging them on demand
/// for ultra-low memory footprints on resource-constrained devices (edge0 pattern).
/// </summary>
public sealed class MemoryMappedExpertStore : IDisposable
{
    private readonly string _filePath;
    private MemoryMappedFile? _mmf;
    private readonly object _lock = new();

    /// <summary>Creates the memory mapped expert store.</summary>
    /// <remarks>How it works: Stores its dependencies (filePath). Purpose: Created by dependency injection or by its owner.</remarks>
    public MemoryMappedExpertStore(string filePath)
    {
        _filePath = filePath;
    }

    /// <summary>Writes experts to a memory-mapped file.</summary>
    /// <remarks>How it works: Serialises every expert's weights at fixed offsets. Purpose: Run large MoE models with little RAM.</remarks>
    public static MemoryMappedExpertStore Create(string filePath, IReadOnlyList<MoeExpert> experts)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using (var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var bw = new BinaryWriter(fs, Encoding.UTF8))
        {
            bw.Write(experts.Count);
            foreach (var exp in experts)
            {
                bw.Write(exp.Index);
                bw.Write(exp.W1.Rows);
                bw.Write(exp.W1.Cols);
                foreach (var f in exp.W1.Data) bw.Write(f);

                bw.Write(exp.B1.Rows);
                bw.Write(exp.B1.Cols);
                foreach (var f in exp.B1.Data) bw.Write(f);

                bw.Write(exp.W2.Rows);
                bw.Write(exp.W2.Cols);
                foreach (var f in exp.W2.Data) bw.Write(f);

                bw.Write(exp.B2.Rows);
                bw.Write(exp.B2.Cols);
                foreach (var f in exp.B2.Data) bw.Write(f);
            }
        }

        return new MemoryMappedExpertStore(filePath);
    }

    /// <summary>Loads one expert from the mapped file.</summary>
    /// <remarks>How it works: Reads its weights on demand, with caching. Purpose: Streaming experts.</remarks>
    public MoeExpert LoadExpert(int targetIndex)
    {
        lock (_lock)
        {
            _mmf ??= MemoryMappedFile.CreateFromFile(_filePath, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);

            using var stream = _mmf.CreateViewStream(0, 0, MemoryMappedFileAccess.Read);
            using var br = new BinaryReader(stream, Encoding.UTF8);

            int count = br.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                int idx = br.ReadInt32();
                int w1r = br.ReadInt32(), w1c = br.ReadInt32();
                var w1 = new Mat(w1r, w1c);
                for (var k = 0; k < w1.Data.Length; k++) w1.Data[k] = br.ReadSingle();

                int b1r = br.ReadInt32(), b1c = br.ReadInt32();
                var b1 = new Mat(b1r, b1c);
                for (var k = 0; k < b1.Data.Length; k++) b1.Data[k] = br.ReadSingle();

                int w2r = br.ReadInt32(), w2c = br.ReadInt32();
                var w2 = new Mat(w2r, w2c);
                for (var k = 0; k < w2.Data.Length; k++) w2.Data[k] = br.ReadSingle();

                int b2r = br.ReadInt32(), b2c = br.ReadInt32();
                var b2 = new Mat(b2r, b2c);
                for (var k = 0; k < b2.Data.Length; k++) b2.Data[k] = br.ReadSingle();

                if (idx == targetIndex)
                {
                    return new MoeExpert(idx, w1, b1, w2, b2);
                }
            }

            throw new InvalidOperationException($"Expert index {targetIndex} not found in memory-mapped store.");
        }
    }

    /// <summary>Closes the mapped file.</summary>
    /// <remarks>How it works: Disposes the view and map. Purpose: Clean shutdown.</remarks>
    public void Dispose()
    {
        lock (_lock)
        {
            _mmf?.Dispose();
            _mmf = null;
        }
    }
}

/// <summary>
/// Mixture of Experts layer with Top-K routing and optional memory-mapped offloading.
/// </summary>
public sealed class MoeLayer : IDisposable
{
    public MoeRouter Router { get; }
    public IReadOnlyList<MoeExpert> Experts { get; }
    public MemoryMappedExpertStore? OffloadStore { get; set; }
    public bool OffloadEnabled => OffloadStore != null;

    public IEnumerable<Mat> Params =>
        Router.Params.Concat(Experts.SelectMany(e => e.Params));

    /// <summary>Creates the moe layer.</summary>
    /// <remarks>How it works: Stores its dependencies (c, numExperts, topK, rng, std, projStd). Purpose: Created by dependency injection or by its owner.</remarks>
    public MoeLayer(int c, int numExperts, int topK, Random rng, float std, float projStd)
    {
        Router = new MoeRouter(c, numExperts, topK, rng, std);
        var expList = new List<MoeExpert>(numExperts);
        for (var i = 0; i < numExperts; i++)
        {
            expList.Add(new MoeExpert(i, c, rng, std, projStd));
        }
        Experts = expList;
    }

    /// <summary>Creates the moe layer.</summary>
    /// <remarks>How it works: Stores its dependencies (router, experts). Purpose: Created by dependency injection or by its owner.</remarks>
    public MoeLayer(MoeRouter router, IReadOnlyList<MoeExpert> experts)
    {
        Router = router;
        Experts = experts;
    }

    /// <summary>Runs the MoE layer.</summary>
    /// <remarks>How it works: Routes each token, runs the chosen experts and mixes their outputs by weight. Purpose: Mixture-of-Experts forward pass.</remarks>
    public Mat Forward(Mat x)
    {
        int t = x.Rows;
        int c = x.Cols;
        var routes = Router.Route(x);

        // Group token indices by activated expert
        var expertTokenMap = new Dictionary<int, List<(int TokenRow, float Weight)>>();
        for (var i = 0; i < t; i++)
        {
            foreach (var sel in routes[i])
            {
                if (!expertTokenMap.TryGetValue(sel.ExpertIndex, out var list))
                {
                    list = new List<(int, float)>();
                    expertTokenMap[sel.ExpertIndex] = list;
                }
                list.Add((i, sel.Weight));
            }
        }

        // Output matrix accumulator
        var output = new Mat(t, c);

        foreach (var kvp in expertTokenMap)
        {
            int expertIdx = kvp.Key;
            var tokens = kvp.Value;
            if (tokens.Count == 0) continue;

            // Load expert (either resident or from memory mapped store)
            MoeExpert expert = (OffloadEnabled && OffloadStore != null)
                ? OffloadStore.LoadExpert(expertIdx)
                : Experts[expertIdx];

            // Pack input sub-matrix for this expert
            var subInput = new Mat(tokens.Count, c);
            for (var row = 0; row < tokens.Count; row++)
            {
                int srcToken = tokens[row].TokenRow;
                Array.Copy(x.Data, srcToken * c, subInput.Data, row * c, c);
            }

            // Run expert forward
            var expertOut = expert.Forward(subInput);

            // Accumulate weighted output into target tokens
            for (var row = 0; row < tokens.Count; row++)
            {
                int dstToken = tokens[row].TokenRow;
                float weight = tokens[row].Weight;
                var srcOff = row * c;
                var dstOff = dstToken * c;
                for (var col = 0; col < c; col++)
                {
                    output.Data[dstOff + col] += expertOut.Data[srcOff + col] * weight;
                }
            }
        }

        return output;
    }

    /// <summary>Releases the expert store.</summary>
    /// <remarks>How it works: Disposes the offload store. Purpose: Clean shutdown.</remarks>
    public void Dispose()
    {
        OffloadStore?.Dispose();
    }
}
