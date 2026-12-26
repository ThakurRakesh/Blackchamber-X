using System.Text;
using System.Text.Json;

namespace BlackchamberX.Infrastructure.Native;

/// <summary>
/// A Low-Rank Adaptation (LoRA) weight pair: W_effective = W + (alpha / r) * (A x B).
/// Re-implemented with attribution to edge0 and PEFT.
/// </summary>
public sealed class LoraWeight
{
    public string Target { get; }
    public int InDim { get; }
    public int OutDim { get; }
    public int Rank { get; }
    public float Alpha { get; }
    public float Scaling => Alpha / Rank;

    public Mat A { get; }
    public Mat B { get; }

    public IEnumerable<Mat> Params => new[] { A, B };

    /// <summary>Creates the lora weight.</summary>
    /// <remarks>How it works: Stores its dependencies (target, inDim, outDim, rank, alpha, rng, std). Purpose: Created by dependency injection or by its owner.</remarks>
    public LoraWeight(string target, int inDim, int outDim, int rank, float alpha, Random rng, float std = 0.02f)
    {
        Target = target;
        InDim = inDim;
        OutDim = outDim;
        Rank = rank;
        Alpha = alpha;
        // A is initialized with normal distribution, B with zeros (so initial delta is zero)
        A = Mat.Randn(inDim, rank, rng, std);
        B = Mat.Filled(rank, outDim, 0f);
    }

    /// <summary>Creates the lora weight.</summary>
    /// <remarks>How it works: Stores its dependencies (target, inDim, outDim, rank, alpha, a, b). Purpose: Created by dependency injection or by its owner.</remarks>
    public LoraWeight(string target, int inDim, int outDim, int rank, float alpha, Mat a, Mat b)
    {
        Target = target;
        InDim = inDim;
        OutDim = outDim;
        Rank = rank;
        Alpha = alpha;
        A = a;
        B = b;
    }

    /// <summary>Adds the low-rank update to a layer's output.</summary>
    /// <remarks>How it works: base + (x·A)·B scaled by alpha/rank. Purpose: LoRA fine-tuning.</remarks>
    public Mat Apply(Mat input, Mat baseOutput)
    {
        // delta = (input * A) * B * scaling
        var lowRank = Ops.MatMul(input, A);
        var proj = Ops.MatMul(lowRank, B);
        var scaled = Ops.Scale(proj, Scaling);
        return Ops.Add(baseOutput, scaled);
    }
}

/// <summary>
/// Container for LoRA adapter weights that can be attached to or detached from a GptModel.
/// </summary>
public sealed class LoraAdapter
{
    private static readonly byte[] Magic = "CLMSLORA"u8.ToArray();

    public string Name { get; set; } = string.Empty;
    public string BaseModelSha384 { get; set; } = string.Empty;
    public Dictionary<string, LoraWeight> Weights { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<Mat> Params => Weights.Values.SelectMany(w => w.Params);

    /// <summary>Adds LoRA weights for a target layer.</summary>
    /// <remarks>How it works: Random A, zero B. Purpose: Set up fine-tuning.</remarks>
    public void AddWeight(string target, int inDim, int outDim, int rank, float alpha, Random? rng = null, float std = 0.02f)
    {
        rng ??= new Random();
        Weights[target] = new LoraWeight(target, inDim, outDim, rank, alpha, rng, std);
    }

    /// <summary>Applies LoRA to a layer when the adapter has it.</summary>
    /// <remarks>How it works: Looks the target up and applies it. Purpose: Optional per-layer adaptation.</remarks>
    public bool TryApply(string target, Mat input, ref Mat output)
    {
        if (Weights.TryGetValue(target, out var w))
        {
            output = w.Apply(input, output);
            return true;
        }
        return false;
    }

    private sealed class LoraHeader
    {
        public string Name { get; set; } = string.Empty;
        public string BaseModelSha384 { get; set; } = string.Empty;
        public List<LoraMeta> Layers { get; set; } = new();
    }

    private sealed class LoraMeta
    {
        public string Target { get; set; } = string.Empty;
        public int InDim { get; set; }
        public int OutDim { get; set; }
        public int Rank { get; set; }
        public float Alpha { get; set; }
    }

    /// <summary>Saves the adapter.</summary>
    /// <remarks>How it works: Writes a header and each weight pair. Purpose: Ship adapters separately.</remarks>
    public void Save(Stream stream)
    {
        var header = new LoraHeader
        {
            Name = Name,
            BaseModelSha384 = BaseModelSha384,
            Layers = Weights.Values.Select(w => new LoraMeta
            {
                Target = w.Target,
                InDim = w.InDim,
                OutDim = w.OutDim,
                Rank = w.Rank,
                Alpha = w.Alpha
            }).ToList()
        };

        var json = JsonSerializer.SerializeToUtf8Bytes(header);
        using var bw = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        bw.Write(Magic);
        bw.Write(json.Length);
        bw.Write(json);

        foreach (var w in Weights.Values)
        {
            foreach (var f in w.A.Data) bw.Write(f);
            foreach (var f in w.B.Data) bw.Write(f);
        }
    }

    /// <summary>Loads an adapter.</summary>
    /// <remarks>How it works: Reads the header and weights. Purpose: Attach saved adapters.</remarks>
    public static LoraAdapter Load(Stream stream)
    {
        using var br = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var magic = br.ReadBytes(Magic.Length);
        if (!magic.SequenceEqual(Magic)) throw new InvalidDataException("Invalid LoRA adapter file magic header.");

        int headerLen = br.ReadInt32();
        var headerBytes = br.ReadBytes(headerLen);
        var header = JsonSerializer.Deserialize<LoraHeader>(headerBytes) ?? throw new InvalidDataException("Corrupt LoRA header.");

        var adapter = new LoraAdapter
        {
            Name = header.Name,
            BaseModelSha384 = header.BaseModelSha384
        };

        foreach (var meta in header.Layers)
        {
            var a = new Mat(meta.InDim, meta.Rank);
            for (var i = 0; i < a.Data.Length; i++) a.Data[i] = br.ReadSingle();

            var b = new Mat(meta.Rank, meta.OutDim);
            for (var i = 0; i < b.Data.Length; i++) b.Data[i] = br.ReadSingle();

            adapter.Weights[meta.Target] = new LoraWeight(meta.Target, meta.InDim, meta.OutDim, meta.Rank, meta.Alpha, a, b);
        }

        return adapter;
    }
}
