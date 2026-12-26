namespace BlackchamberX.Infrastructure.Native;

/// <summary>
/// A row-major float matrix that records the operation that produced it, so gradients can flow
/// back through the graph (reverse-mode automatic differentiation). Deliberately small and
/// dependency-free: it exists so the Studio can train and run models from scratch fully offline,
/// in pure .NET, on any machine. It is not a substitute for a GPU framework at scale.
/// </summary>
public sealed class Mat
{
    public readonly int Rows;
    public readonly int Cols;
    public readonly float[] Data;
    public float[]? Grad;
    internal Action? BackwardFn;
    internal Mat[] Parents = Array.Empty<Mat>();
    public readonly bool IsParameter;

    /// <summary>Creates a matrix of zeros.</summary>
    /// <remarks>How it works: Allocates the data and, for parameters, the gradient. Purpose: Tensor type for the in-house GPT.</remarks>
    public Mat(int rows, int cols, bool isParameter = false)
    {
        Rows = rows;
        Cols = cols;
        Data = new float[rows * cols];
        IsParameter = isParameter;
        if (isParameter) Grad = new float[rows * cols];
    }

    public float this[int r, int c]
    {
        get => Data[r * Cols + c];
        set => Data[r * Cols + c] = value;
    }

    public float[] G => Grad ??= new float[Data.Length];

    /// <summary>Clears the gradient.</summary>
    /// <remarks>How it works: Zeroes the gradient array. Purpose: Before each training step.</remarks>
    public void ZeroGrad()
    {
        if (Grad is not null) Array.Clear(Grad);
    }

    /// <summary>Back-propagate from this scalar (1x1) node through the whole graph.</summary>
    public void Backward()
    {
        if (Rows * Cols != 1) throw new InvalidOperationException("Backward must start from a scalar.");
        var order = new List<Mat>();
        var seen = new HashSet<Mat>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(Mat node, bool expanded)>();
        stack.Push((this, false));
        while (stack.Count > 0)
        {
            var (node, expanded) = stack.Pop();
            if (expanded) { order.Add(node); continue; }
            if (!seen.Add(node)) continue;
            stack.Push((node, true));
            foreach (var p in node.Parents)
                if (!seen.Contains(p)) stack.Push((p, false));
        }

        G[0] = 1f;
        for (var i = order.Count - 1; i >= 0; i--)
            order[i].BackwardFn?.Invoke();
    }

    /// <summary>Creates a matrix of random normal values.</summary>
    /// <remarks>How it works: Box-Muller samples scaled by std. Purpose: Weight initialisation.</remarks>
    public static Mat Randn(int rows, int cols, Random rng, float std, bool isParameter = true)
    {
        var m = new Mat(rows, cols, isParameter);
        for (var i = 0; i < m.Data.Length; i++)
        {
            // Box-Muller
            var u1 = 1.0 - rng.NextDouble();
            var u2 = rng.NextDouble();
            m.Data[i] = (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2) * std);
        }
        return m;
    }

    /// <summary>Creates a matrix filled with one value.</summary>
    /// <remarks>How it works: Sets every element. Purpose: Biases and norm weights.</remarks>
    public static Mat Filled(int rows, int cols, float value, bool isParameter = true)
    {
        var m = new Mat(rows, cols, isParameter);
        Array.Fill(m.Data, value);
        return m;
    }
}

/// <summary>Differentiable operations used by the GPT model. Every op defines forward and backward.</summary>
public static class Ops
{
    /// <summary>When false, ops skip recording backward closures (inference).</summary>
    [ThreadStatic] public static bool NoGrad;

    /// <summary>Creates an operation result that remembers how to back-propagate.</summary>
    /// <remarks>How it works: Stores parents and the backward closure unless NoGrad. Purpose: Autograd graph.</remarks>
    private static Mat Node(int rows, int cols, Mat[] parents, Action backward)
    {
        var m = new Mat(rows, cols);
        if (!NoGrad)
        {
            m.Parents = parents;
            m.BackwardFn = backward;
        }
        return m;
    }

    /// <summary>Multiply-adds above which MatMul uses the C++ kernels (when bcxcore is installed).</summary>
    public static long NativeThreshold { get; set; } = 32_768;

    /// <summary>Matrix multiply with gradients.</summary>
    /// <remarks>How it works: Uses the C++ kernels above the size threshold, otherwise managed loops, for forward and backward. Purpose: Core of training and inference.</remarks>
    public static Mat MatMul(Mat a, Mat b)
    {
        if (a.Cols != b.Rows) throw new ArgumentException($"matmul shape mismatch {a.Rows}x{a.Cols} * {b.Rows}x{b.Cols}");
        int n = a.Rows, k = a.Cols, m = b.Cols;
        Mat? outM = null;
        var useNative = (long)n * k * m >= NativeThreshold && LocalModels.BcxNative.IsAvailable;
        outM = Node(n, m, new[] { a, b }, () =>
        {
            if (useNative)
            {
                // dA += dO · Bᵀ ; dB += Aᵀ · dO  (C++ kernels, multi-threaded)
                var tmp = new float[n * k];
                LocalModels.BcxNative.bcx_matmul_bt_f32(outM!.G, b.Data, tmp, n, m, k, 0);
                var ga = a.G;
                for (var i = 0; i < tmp.Length; i++) ga[i] += tmp[i];
                LocalModels.BcxNative.bcx_matmul_at_acc_f32(a.Data, outM.G, b.G, n, k, m, 0);
                return;
            }
            var dO = outM!.G;
            var dA = a.G;
            var dB = b.G;
            for (var i = 0; i < n; i++)
            {
                var oRow = i * m;
                var aRow = i * k;
                for (var p = 0; p < k; p++)
                {
                    float acc = 0;
                    var bRow = p * m;
                    var aip = a.Data[aRow + p];
                    for (var j = 0; j < m; j++)
                    {
                        var g = dO[oRow + j];
                        acc += g * b.Data[bRow + j];
                        dB[bRow + j] += aip * g;
                    }
                    dA[aRow + p] += acc;
                }
            }
        });
        var o = outM.Data;
        if (useNative)
        {
            LocalModels.BcxNative.bcx_matmul_f32(a.Data, b.Data, o, n, k, m, 0);
            return outM;
        }
        for (var i = 0; i < n; i++)
        {
            var oRow = i * m;
            for (var p = 0; p < k; p++)
            {
                var aip = a.Data[i * k + p];
                if (aip == 0) continue;
                var bRow = p * m;
                for (var j = 0; j < m; j++) o[oRow + j] += aip * b.Data[bRow + j];
            }
        }
        return outM;
    }

    /// <summary>A (RxC) + bias (1xC) broadcast over rows.</summary>
    public static Mat AddBias(Mat a, Mat bias)
    {
        int r = a.Rows, c = a.Cols;
        Mat? o = null;
        o = Node(r, c, new[] { a, bias }, () =>
        {
            var g = o!.G;
            var dA = a.G;
            var dB = bias.G;
            for (var i = 0; i < r; i++)
                for (var j = 0; j < c; j++)
                {
                    dA[i * c + j] += g[i * c + j];
                    dB[j] += g[i * c + j];
                }
        });
        for (var i = 0; i < r; i++)
            for (var j = 0; j < c; j++)
                o.Data[i * c + j] = a.Data[i * c + j] + bias.Data[j];
        return o;
    }

    /// <summary>Element-wise add with gradients.</summary>
    /// <remarks>How it works: Adds and passes gradients to both inputs. Purpose: Residual connections.</remarks>
    public static Mat Add(Mat a, Mat b)
    {
        Mat? o = null;
        o = Node(a.Rows, a.Cols, new[] { a, b }, () =>
        {
            var g = o!.G;
            var dA = a.G;
            var dB = b.G;
            for (var i = 0; i < g.Length; i++) { dA[i] += g[i]; dB[i] += g[i]; }
        });
        for (var i = 0; i < o.Data.Length; i++) o.Data[i] = a.Data[i] + b.Data[i];
        return o;
    }

    /// <summary>GELU (tanh approximation), as in GPT-2.</summary>
    public static Mat Scale(Mat a, float scalar)
    {
        Mat? o = null;
        o = Node(a.Rows, a.Cols, new[] { a }, () =>
        {
            var g = o!.G;
            var dA = a.G;
            for (var i = 0; i < g.Length; i++) dA[i] += g[i] * scalar;
        });
        for (var i = 0; i < o.Data.Length; i++) o.Data[i] = a.Data[i] * scalar;
        return o;
    }

    /// <summary>GELU (tanh approximation), as in GPT-2.</summary>
    public static Mat Gelu(Mat a)
    {
        const float k = 0.7978845608f; // sqrt(2/pi)
        Mat? o = null;
        o = Node(a.Rows, a.Cols, new[] { a }, () =>
        {
            var g = o!.G;
            var dA = a.G;
            for (var i = 0; i < g.Length; i++)
            {
                var x = a.Data[i];
                var u = k * (x + 0.044715f * x * x * x);
                var t = MathF.Tanh(u);
                var du = k * (1 + 3 * 0.044715f * x * x);
                var d = 0.5f * (1 + t) + 0.5f * x * (1 - t * t) * du;
                dA[i] += g[i] * d;
            }
        });
        for (var i = 0; i < a.Data.Length; i++)
        {
            var x = a.Data[i];
            o.Data[i] = 0.5f * x * (1 + MathF.Tanh(k * (x + 0.044715f * x * x * x)));
        }
        return o;
    }

    /// <summary>Layer normalisation with gradients.</summary>
    /// <remarks>How it works: Normalises each row, scales and shifts, with the full backward pass. Purpose: Transformer blocks.</remarks>
    public static Mat LayerNorm(Mat a, Mat gamma, Mat beta, float eps = 1e-5f)
    {
        int r = a.Rows, c = a.Cols;
        var mean = new float[r];
        var rstd = new float[r];
        Mat? o = null;
        o = Node(r, c, new[] { a, gamma, beta }, () =>
        {
            var g = o!.G;
            var dA = a.G;
            var dG = gamma.G;
            var dBeta = beta.G;
            for (var i = 0; i < r; i++)
            {
                float sumDy = 0, sumDyXhat = 0;
                for (var j = 0; j < c; j++)
                {
                    var xhat = (a.Data[i * c + j] - mean[i]) * rstd[i];
                    var dy = g[i * c + j];
                    dG[j] += dy * xhat;
                    dBeta[j] += dy;
                    var dxhat = dy * gamma.Data[j];
                    sumDy += dxhat;
                    sumDyXhat += dxhat * xhat;
                }
                for (var j = 0; j < c; j++)
                {
                    var xhat = (a.Data[i * c + j] - mean[i]) * rstd[i];
                    var dxhat = g[i * c + j] * gamma.Data[j];
                    dA[i * c + j] += rstd[i] * (dxhat - sumDy / c - xhat * sumDyXhat / c);
                }
            }
        });
        for (var i = 0; i < r; i++)
        {
            float m = 0;
            for (var j = 0; j < c; j++) m += a.Data[i * c + j];
            m /= c;
            float v = 0;
            for (var j = 0; j < c; j++) { var d = a.Data[i * c + j] - m; v += d * d; }
            v /= c;
            mean[i] = m;
            rstd[i] = 1f / MathF.Sqrt(v + eps);
            for (var j = 0; j < c; j++)
                o.Data[i * c + j] = (a.Data[i * c + j] - m) * rstd[i] * gamma.Data[j] + beta.Data[j];
        }
        return o;
    }

    /// <summary>Row lookup: out[t] = table[ids[t]] (+ positional row t when <paramref name="positions"/> is given).</summary>
    public static Mat Embed(Mat table, int[] ids, Mat? positions = null)
    {
        int t = ids.Length, c = table.Cols;
        var parents = positions is null ? new[] { table } : new[] { table, positions };
        Mat? o = null;
        o = Node(t, c, parents, () =>
        {
            var g = o!.G;
            var dT = table.G;
            for (var i = 0; i < t; i++)
                for (var j = 0; j < c; j++)
                    dT[ids[i] * c + j] += g[i * c + j];
            if (positions is not null)
            {
                var dP = positions.G;
                for (var i = 0; i < t; i++)
                    for (var j = 0; j < c; j++)
                        dP[i * c + j] += g[i * c + j];
            }
        });
        for (var i = 0; i < t; i++)
            for (var j = 0; j < c; j++)
                o.Data[i * c + j] = table.Data[ids[i] * c + j] + (positions?.Data[i * c + j] ?? 0f);
        return o;
    }

    /// <summary>
    /// Fused multi-head causal self-attention. Input is the packed projection [Q | K | V] of shape
    /// T x 3C; output is T x C (heads concatenated). Position t attends only to positions ≤ t.
    /// </summary>
    public static Mat CausalSelfAttention(Mat qkv, int heads)
    {
        int t = qkv.Rows, c3 = qkv.Cols, c = c3 / 3, hd = c / heads;
        if (c % heads != 0) throw new ArgumentException("embedding dim must be divisible by heads");
        var scale = 1f / MathF.Sqrt(hd);
        var probs = new float[heads * t * t];
        var x = qkv.Data;
        Mat? o = null;
        o = Node(t, c, new[] { qkv }, () =>
        {
            var g = o!.G;
            var dX = qkv.G;
            var dp = new float[t];
            for (var h = 0; h < heads; h++)
            {
                int qOff = h * hd, kOff = c + h * hd, vOff = 2 * c + h * hd;
                for (var i = 0; i < t; i++)
                {
                    var pRow = (h * t + i) * t;
                    // dV and dP
                    float dot = 0;
                    for (var s = 0; s <= i; s++)
                    {
                        float d = 0;
                        var p = probs[pRow + s];
                        for (var e = 0; e < hd; e++)
                        {
                            var go = g[i * c + h * hd + e];
                            dX[s * c3 + vOff + e] += p * go;
                            d += go * x[s * c3 + vOff + e];
                        }
                        dp[s] = d;
                        dot += p * d;
                    }
                    // softmax backward -> dScore, then dQ, dK
                    for (var s = 0; s <= i; s++)
                    {
                        var ds = probs[pRow + s] * (dp[s] - dot) * scale;
                        if (ds == 0) continue;
                        for (var e = 0; e < hd; e++)
                        {
                            dX[i * c3 + qOff + e] += ds * x[s * c3 + kOff + e];
                            dX[s * c3 + kOff + e] += ds * x[i * c3 + qOff + e];
                        }
                    }
                }
            }
        });

        for (var h = 0; h < heads; h++)
        {
            int qOff = h * hd, kOff = c + h * hd, vOff = 2 * c + h * hd;
            for (var i = 0; i < t; i++)
            {
                var pRow = (h * t + i) * t;
                var max = float.NegativeInfinity;
                for (var s = 0; s <= i; s++)
                {
                    float sc = 0;
                    for (var e = 0; e < hd; e++) sc += x[i * c3 + qOff + e] * x[s * c3 + kOff + e];
                    sc *= scale;
                    probs[pRow + s] = sc;
                    if (sc > max) max = sc;
                }
                float sum = 0;
                for (var s = 0; s <= i; s++)
                {
                    var ev = MathF.Exp(probs[pRow + s] - max);
                    probs[pRow + s] = ev;
                    sum += ev;
                }
                for (var s = 0; s <= i; s++) probs[pRow + s] /= sum;
                for (var e = 0; e < hd; e++)
                {
                    float acc = 0;
                    for (var s = 0; s <= i; s++) acc += probs[pRow + s] * x[s * c3 + vOff + e];
                    o.Data[i * c + h * hd + e] = acc;
                }
            }
        }
        return o;
    }

    /// <summary>Mean cross-entropy of each row's logits against its target id. Targets &lt; 0 are ignored.</summary>
    public static Mat CrossEntropy(Mat logits, int[] targets)
    {
        int t = logits.Rows, v = logits.Cols;
        var soft = new float[t * v];
        var count = targets.Count(x => x >= 0);
        Mat? o = null;
        o = Node(1, 1, new[] { logits }, () =>
        {
            var g = o!.G[0] / Math.Max(1, count);
            var dL = logits.G;
            for (var i = 0; i < t; i++)
            {
                if (targets[i] < 0) continue;
                for (var j = 0; j < v; j++)
                    dL[i * v + j] += g * (soft[i * v + j] - (j == targets[i] ? 1f : 0f));
            }
        });
        double loss = 0;
        for (var i = 0; i < t; i++)
        {
            var max = float.NegativeInfinity;
            for (var j = 0; j < v; j++) max = Math.Max(max, logits.Data[i * v + j]);
            float sum = 0;
            for (var j = 0; j < v; j++) { var e = MathF.Exp(logits.Data[i * v + j] - max); soft[i * v + j] = e; sum += e; }
            for (var j = 0; j < v; j++) soft[i * v + j] /= sum;
            if (targets[i] >= 0) loss -= Math.Log(Math.Max(soft[i * v + targets[i]], 1e-12f));
        }
        o.Data[0] = (float)(loss / Math.Max(1, count));
        return o;
    }
}

/// <summary>AdamW with global-norm gradient clipping.</summary>
public sealed class AdamW
{
    private readonly IReadOnlyList<Mat> _params;
    private readonly float[][] _m;
    private readonly float[][] _v;
    private int _step;

    public float LearningRate { get; set; }
    public float Beta1 { get; init; } = 0.9f;
    public float Beta2 { get; init; } = 0.95f;
    public float Eps { get; init; } = 1e-8f;
    public float WeightDecay { get; init; } = 0.01f;
    public float ClipNorm { get; init; } = 1.0f;

    /// <summary>Creates the adam w.</summary>
    /// <remarks>How it works: Stores its dependencies (parameters, learningRate). Purpose: Created by dependency injection or by its owner.</remarks>
    public AdamW(IReadOnlyList<Mat> parameters, float learningRate)
    {
        _params = parameters;
        LearningRate = learningRate;
        _m = parameters.Select(p => new float[p.Data.Length]).ToArray();
        _v = parameters.Select(p => new float[p.Data.Length]).ToArray();
    }

    /// <summary>Applies one AdamW update.</summary>
    /// <remarks>How it works: Bias-corrected moments, weight decay and learning-rate step. Purpose: Training.</remarks>
    public void Step(float gradScale = 1f)
    {
        _step++;
        double norm = 0;
        foreach (var p in _params)
            foreach (var g in p.G) norm += (double)g * g * gradScale * gradScale;
        norm = Math.Sqrt(norm);
        var clip = norm > ClipNorm ? (float)(ClipNorm / norm) : 1f;

        var bc1 = 1 - MathF.Pow(Beta1, _step);
        var bc2 = 1 - MathF.Pow(Beta2, _step);
        for (var pi = 0; pi < _params.Count; pi++)
        {
            var p = _params[pi];
            var m = _m[pi];
            var v = _v[pi];
            var g = p.G;
            var decay = p.Rows > 1 && p.Cols > 1 ? WeightDecay : 0f; // no decay on biases / norms
            for (var i = 0; i < p.Data.Length; i++)
            {
                var gi = g[i] * gradScale * clip;
                m[i] = Beta1 * m[i] + (1 - Beta1) * gi;
                v[i] = Beta2 * v[i] + (1 - Beta2) * gi * gi;
                var mh = m[i] / bc1;
                var vh = v[i] / bc2;
                p.Data[i] -= LearningRate * (mh / (MathF.Sqrt(vh) + Eps) + decay * p.Data[i]);
            }
            p.ZeroGrad();
        }
    }
}
