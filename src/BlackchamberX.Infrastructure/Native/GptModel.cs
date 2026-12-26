using System.Text;
using System.Text.Json;
using BlackchamberX.Application.Abstractions;

namespace BlackchamberX.Infrastructure.Native;

public sealed record GptConfig(int VocabSize, int ContextLength, int EmbeddingDim, int Heads, int Layers, int NumExperts = 1, int TopKExperts = 1);

public sealed class NativeModelMetadata
{
    public string Name { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string DatasetSha384 { get; set; } = string.Empty;
    public string Classification { get; set; } = "Unclassified";
    public List<string> Compartments { get; set; } = new();
    public int Steps { get; set; }
    public double FinalLoss { get; set; }
    public long Parameters { get; set; }
}

/// <summary>
/// A decoder-only transformer (GPT-2 style: pre-LayerNorm blocks, GELU MLP or MoE, learned positions)
/// built on <see cref="Ops"/>. Small by design: CPU-trainable from scratch in minutes.
/// Extended with Mixture-of-Experts and LoRA adapters (re-implemented with attribution to edge0).
/// </summary>
public sealed class GptModel
{
    /// <summary>The prompt format both training and inference use for question/answer bots.</summary>
    public const string QuestionTag = "### Question:\n";
    public const string AnswerTag = "\n### Answer:\n";

    public GptConfig Config { get; }
    public BpeTokenizer Tokenizer { get; }
    public NativeModelMetadata Metadata { get; }
    public LoraAdapter? ActiveAdapter { get; private set; }

    /// <summary>Attaches a LoRA adapter.</summary>
    /// <remarks>How it works: Sets ActiveAdapter. Purpose: Fine-tuned behaviour without changing base weights.</remarks>
    public void AttachAdapter(LoraAdapter adapter) => ActiveAdapter = adapter;
    /// <summary>Removes the LoRA adapter.</summary>
    /// <remarks>How it works: Clears ActiveAdapter. Purpose: Back to the base model.</remarks>
    public void DetachAdapter() => ActiveAdapter = null;

    private readonly Mat _tokEmb, _posEmb, _lnfG, _lnfB, _head;
    private readonly Block[] _blocks;

    public IReadOnlyList<MoeLayer> MoeLayers => _blocks.Where(b => b.Moe != null).Select(b => b.Moe!).ToList();

    private sealed class Block
    {
        public Mat Ln1G { get; }
        public Mat Ln1B { get; }
        public Mat Wqkv { get; }
        public Mat Bqkv { get; }
        public Mat Wo { get; }
        public Mat Bo { get; }
        public Mat Ln2G { get; }
        public Mat Ln2B { get; }
        public Mat? W1 { get; }
        public Mat? B1 { get; }
        public Mat? W2 { get; }
        public Mat? B2 { get; }
        public MoeLayer? Moe { get; }

        /// <summary>Creates the block.</summary>
        /// <remarks>How it works: Stores its dependencies (ln1G, ln1B, wqkv, bqkv, wo, bo, ln2G, ln2B, w1, b1, w2, b2). Purpose: Created by dependency injection or by its owner.</remarks>
        public Block(Mat ln1G, Mat ln1B, Mat wqkv, Mat bqkv, Mat wo, Mat bo, Mat ln2G, Mat ln2B, Mat w1, Mat b1, Mat w2, Mat b2)
        {
            Ln1G = ln1G; Ln1B = ln1B; Wqkv = wqkv; Bqkv = bqkv; Wo = wo; Bo = bo;
            Ln2G = ln2G; Ln2B = ln2B; W1 = w1; B1 = b1; W2 = w2; B2 = b2;
        }

        /// <summary>Creates the block.</summary>
        /// <remarks>How it works: Stores its dependencies (ln1G, ln1B, wqkv, bqkv, wo, bo, ln2G, ln2B, moe). Purpose: Created by dependency injection or by its owner.</remarks>
        public Block(Mat ln1G, Mat ln1B, Mat wqkv, Mat bqkv, Mat wo, Mat bo, Mat ln2G, Mat ln2B, MoeLayer moe)
        {
            Ln1G = ln1G; Ln1B = ln1B; Wqkv = wqkv; Bqkv = bqkv; Wo = wo; Bo = bo;
            Ln2G = ln2G; Ln2B = ln2B; Moe = moe;
        }

        public IEnumerable<Mat> Params =>
            Moe != null
                ? new[] { Ln1G, Ln1B, Wqkv, Bqkv, Wo, Bo, Ln2G, Ln2B }.Concat(Moe.Params)
                : new[] { Ln1G, Ln1B, Wqkv, Bqkv, Wo, Bo, Ln2G, Ln2B, W1!, B1!, W2!, B2! };
    }

    /// <summary>Creates a GPT model with random weights.</summary>
    /// <remarks>How it works: Builds embeddings, blocks and the head from the config. Purpose: Training from scratch.</remarks>
    public GptModel(GptConfig config, BpeTokenizer tokenizer, NativeModelMetadata? metadata = null, int seed = 1337)
    {
        if (config.EmbeddingDim % config.Heads != 0) throw new ArgumentException("EmbeddingDim must be divisible by Heads.");
        Config = config;
        Tokenizer = tokenizer;
        Metadata = metadata ?? new NativeModelMetadata();
        var rng = new Random(seed);
        int c = config.EmbeddingDim, v = config.VocabSize;
        const float std = 0.02f;
        var projStd = std / MathF.Sqrt(2f * config.Layers);

        _tokEmb = Mat.Randn(v, c, rng, std);
        _posEmb = Mat.Randn(config.ContextLength, c, rng, std);
        _blocks = Enumerable.Range(0, config.Layers).Select(_ =>
        {
            var ln1g = Mat.Filled(1, c, 1f);
            var ln1b = Mat.Filled(1, c, 0f);
            var wqkv = Mat.Randn(c, 3 * c, rng, std);
            var bqkv = Mat.Filled(1, 3 * c, 0f);
            var wo = Mat.Randn(c, c, rng, projStd);
            var bo = Mat.Filled(1, c, 0f);
            var ln2g = Mat.Filled(1, c, 1f);
            var ln2b = Mat.Filled(1, c, 0f);

            if (config.NumExperts > 1)
            {
                var moe = new MoeLayer(c, config.NumExperts, config.TopKExperts, rng, std, projStd);
                return new Block(ln1g, ln1b, wqkv, bqkv, wo, bo, ln2g, ln2b, moe);
            }
            else
            {
                var w1 = Mat.Randn(c, 4 * c, rng, std);
                var b1 = Mat.Filled(1, 4 * c, 0f);
                var w2 = Mat.Randn(4 * c, c, rng, projStd);
                var b2 = Mat.Filled(1, c, 0f);
                return new Block(ln1g, ln1b, wqkv, bqkv, wo, bo, ln2g, ln2b, w1, b1, w2, b2);
            }
        }).ToArray();
        _lnfG = Mat.Filled(1, c, 1f);
        _lnfB = Mat.Filled(1, c, 0f);
        _head = Mat.Randn(c, v, rng, std);
    }

    public IReadOnlyList<Mat> Parameters =>
        new[] { _tokEmb, _posEmb }
            .Concat(_blocks.SelectMany(b => b.Params))
            .Concat(new[] { _lnfG, _lnfB, _head })
            .ToList();

    public long ParameterCount => Parameters.Sum(p => (long)p.Data.Length);

    /// <summary>Logits (T x V) for a token window of length ≤ ContextLength.</summary>
    public Mat Forward(int[] ids)
    {
        if (ids.Length == 0 || ids.Length > Config.ContextLength)
            throw new ArgumentException($"sequence length must be 1..{Config.ContextLength}");

        var pos = SliceRows(_posEmb, ids.Length);
        var x = Ops.Embed(_tokEmb, ids, pos);
        for (var i = 0; i < _blocks.Length; i++)
        {
            var b = _blocks[i];
            var h = Ops.LayerNorm(x, b.Ln1G, b.Ln1B);
            var qkv = Ops.AddBias(Ops.MatMul(h, b.Wqkv), b.Bqkv);
            ActiveAdapter?.TryApply($"block.{i}.wqkv", h, ref qkv);

            var attScore = Ops.CausalSelfAttention(qkv, Config.Heads);
            var att = Ops.AddBias(Ops.MatMul(attScore, b.Wo), b.Bo);
            ActiveAdapter?.TryApply($"block.{i}.wo", attScore, ref att);

            x = Ops.Add(x, att);
            var h2 = Ops.LayerNorm(x, b.Ln2G, b.Ln2B);

            Mat mlp;
            if (b.Moe != null)
            {
                mlp = b.Moe.Forward(h2);
            }
            else
            {
                var ffn1 = Ops.AddBias(Ops.MatMul(h2, b.W1!), b.B1!);
                ActiveAdapter?.TryApply($"block.{i}.w1", h2, ref ffn1);
                var gelu = Ops.Gelu(ffn1);
                mlp = Ops.AddBias(Ops.MatMul(gelu, b.W2!), b.B2!);
                ActiveAdapter?.TryApply($"block.{i}.w2", gelu, ref mlp);
            }
            x = Ops.Add(x, mlp);
        }
        x = Ops.LayerNorm(x, _lnfG, _lnfB);
        var logits = Ops.MatMul(x, _head);
        ActiveAdapter?.TryApply("head", x, ref logits);
        return logits;
    }

    /// <summary>
    /// Positional rows 0..t-1 as a view that routes gradients back into the full table.
    /// </summary>
    private static Mat SliceRows(Mat table, int rows)
    {
        if (rows == table.Rows) return table;
        // copy-forward, scatter-back slice
        var slice = new SliceView(table, rows);
        return slice.Result;
    }

    private sealed class SliceView
    {
        public Mat Result { get; }

        /// <summary>Creates the slice view.</summary>
        /// <remarks>How it works: Loads the XAML and starts loading its data. Purpose: Desktop screen.</remarks>
        public SliceView(Mat table, int rows)
        {
            var cols = table.Cols;
            var m = new Mat(rows, cols);
            Array.Copy(table.Data, m.Data, rows * cols);
            if (!Ops.NoGrad)
            {
                m.Parents = new[] { table };
                m.BackwardFn = () =>
                {
                    var g = m.G;
                    var dT = table.G;
                    for (var i = 0; i < rows * cols; i++) dT[i] += g[i];
                };
            }
            Result = m;
        }
    }

    /// <summary>Formats a question the way QA training records were formatted.</summary>
    public static string FormatPrompt(string question) => QuestionTag + question.Trim() + AnswerTag;

    /// <summary>Formats a question-and-answer training record.</summary>
    /// <remarks>How it works: Prompt tags plus the trimmed answer. Purpose: Training and inference use the same format.</remarks>
    public static string FormatRecord(string question, string answer) => FormatPrompt(question) + answer.Trim();

    /// <summary>Autoregressive sampling with temperature and top-k. Stops at end-of-text, a new question tag, or the budget.</summary>
    public IEnumerable<string> Generate(string prompt, int maxNewTokens, double temperature, int topK = 40, int? seed = null,
        CancellationToken ct = default)
    {
        var rng = seed is null ? new Random() : new Random(seed.Value);
        var ids = Tokenizer.Encode(prompt);
        if (ids.Count == 0) ids.Add(BpeTokenizer.EndOfText);
        var produced = new List<int>();
        var emitted = 0;
        var previous = Ops.NoGrad;
        Ops.NoGrad = true;
        try
        {
            for (var step = 0; step < maxNewTokens; step++)
            {
                ct.ThrowIfCancellationRequested();
                var window = ids.Skip(Math.Max(0, ids.Count - Config.ContextLength)).ToArray();
                var logits = Forward(window);
                var v = Config.VocabSize;
                var last = new float[v];
                Array.Copy(logits.Data, (window.Length - 1) * v, last, 0, v);
                var next = Sample(last, temperature, topK, rng);
                if (next == BpeTokenizer.EndOfText) yield break;
                ids.Add(next);
                produced.Add(next);

                var text = Tokenizer.Decode(produced);
                var stop = text.IndexOf("###", StringComparison.Ordinal);
                if (stop >= 0)
                {
                    if (stop > emitted) yield return text[emitted..stop];
                    yield break;
                }
                // only emit whole UTF-8 characters (decoder emits U+FFFD for partial bytes)
                if (!text.EndsWith('\uFFFD') && text.Length > emitted)
                {
                    yield return text[emitted..];
                    emitted = text.Length;
                }
            }
        }
        finally
        {
            Ops.NoGrad = previous;
        }
    }

    /// <summary>Samples the next token.</summary>
    /// <remarks>How it works: Greedy at temperature 0, otherwise softmax over the top-k logits. Purpose: Text generation.</remarks>
    private static int Sample(float[] logits, double temperature, int topK, Random rng)
    {
        if (temperature <= 1e-6)
        {
            var best = 0;
            for (var i = 1; i < logits.Length; i++) if (logits[i] > logits[best]) best = i;
            return best;
        }

        var indexed = logits.Select((l, i) => (l: l / (float)temperature, i))
            .OrderByDescending(p => p.l).Take(Math.Max(1, topK)).ToArray();
        var max = indexed[0].l;
        var probs = indexed.Select(p => Math.Exp(p.l - max)).ToArray();
        var sum = probs.Sum();
        var r = rng.NextDouble() * sum;
        for (var k = 0; k < probs.Length; k++)
        {
            r -= probs[k];
            if (r <= 0) return indexed[k].i;
        }
        return indexed[^1].i;
    }

    // ------------------------------------------------------------------ persistence

    private static readonly byte[] Magic = "CLMSGPT1"u8.ToArray();

    private sealed class Header
    {
        public GptConfig Config { get; set; } = null!;
        public List<int[]> Merges { get; set; } = new();
        public NativeModelMetadata Metadata { get; set; } = new();
    }

    /// <summary>Saves the model.</summary>
    /// <remarks>How it works: Writes config, tokenizer, metadata and weights to the stream. Purpose: Encrypted model files.</remarks>
    public void Save(Stream stream)
    {
        Metadata.Parameters = ParameterCount;
        var header = new Header
        {
            Config = Config,
            Merges = Tokenizer.Merges.Select(m => new[] { m.Left, m.Right }).ToList(),
            Metadata = Metadata
        };
        var json = JsonSerializer.SerializeToUtf8Bytes(header);
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(json.Length);
        w.Write(json);
        foreach (var p in Parameters)
            foreach (var f in p.Data) w.Write(f);
    }

    /// <summary>Loads a saved model.</summary>
    /// <remarks>How it works: Reads the same layout and rebuilds the model. Purpose: Running trained models.</remarks>
    public static GptModel Load(Stream stream)
    {
        using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (!r.ReadBytes(Magic.Length).SequenceEqual(Magic)) throw new InvalidDataException("not a CLMS native model file");
        var len = r.ReadInt32();
        if (len is <= 0 or > 64 * 1024 * 1024) throw new InvalidDataException("corrupt model header");
        var header = JsonSerializer.Deserialize<Header>(r.ReadBytes(len)) ?? throw new InvalidDataException("corrupt model header");
        var tok = BpeTokenizer.FromMerges(header.Merges);
        if (tok.VocabSize != header.Config.VocabSize) throw new InvalidDataException("tokenizer/vocab mismatch");
        var model = new GptModel(header.Config, tok, header.Metadata);
        foreach (var p in model.Parameters)
            for (var i = 0; i < p.Data.Length; i++) p.Data[i] = r.ReadSingle();
        return model;
    }

    /// <summary>Render chat messages for the native model: only the latest user question is used.</summary>
    public static string PromptFromMessages(IReadOnlyList<ChatTurn> messages)
    {
        var lastUser = messages.LastOrDefault(m => m.Role == "user")?.Content ?? string.Empty;
        return FormatPrompt(lastUser);
    }
}
