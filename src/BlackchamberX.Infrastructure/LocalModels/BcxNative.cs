using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace BlackchamberX.Infrastructure.LocalModels;

/// <summary>
/// P/Invoke bridge to the in-house C++ engine (native/bcx_core → bcxcore.dll / libbcxcore.so).
/// Every caller must check <see cref="IsAvailable"/>; managed fallbacks exist for kernels, vectors and text,
/// and features that need the engine (local GGUF models, quantize) report a clear error instead of crashing.
/// </summary>
public static class BcxNative
{
    private const string Lib = "bcxcore";
    private static readonly Lazy<(bool ok, string? path, string? error)> State = new(Probe);

    static BcxNative()
    {
        try { NativeLibrary.SetDllImportResolver(typeof(BcxNative).Assembly, Resolve); }
        catch (InvalidOperationException) { /* another resolver is already set for this assembly */ }
    }

    public static bool IsAvailable => State.Value.ok;
    public static string? LoadedFrom => State.Value.path;
    public static string? LoadError => State.Value.error;
    public static int Version => IsAvailable ? bcx_version() : 0;
    public static int HardwareThreads => IsAvailable ? bcx_hardware_threads() : Environment.ProcessorCount;

    private static IntPtr _handle;

    /// <summary>Finds the bcxcore native library for P/Invoke.</summary>
    /// <remarks>How it works: Tries BCX_NATIVE_DIR, the app folder, runtimes/{rid}/native and the repo's native/bcx_core/build, then the default search. Purpose: Works in development, published builds and Docker.</remarks>
    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return IntPtr.Zero;
        if (_handle != IntPtr.Zero) return _handle;
        foreach (var candidate in Candidates())
            if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var h)) { _handle = h; return h; }
        return NativeLibrary.TryLoad(Lib, assembly, path, out var any) ? (_handle = any) : IntPtr.Zero;
    }

    /// <summary>Lists the places the native library may be.</summary>
    /// <remarks>How it works: Builds file paths for the current OS. Purpose: Used by the resolver and status page.</remarks>
    private static IEnumerable<string> Candidates()
    {
        var file = OperatingSystem.IsWindows() ? "bcxcore.dll" : OperatingSystem.IsMacOS() ? "libbcxcore.dylib" : "libbcxcore.so";
        var dirs = new List<string>();
        var env = BlackchamberX.Domain.Common.Env.Get("NATIVE_DIR");
        if (!string.IsNullOrWhiteSpace(env)) dirs.Add(env);
        dirs.Add(AppContext.BaseDirectory);
        dirs.Add(Path.Combine(AppContext.BaseDirectory, "runtimes", RuntimeInformation.RuntimeIdentifier, "native"));
        // developer builds: walk up to the repo and use native/bcx_core/build
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && d is not null; i++, d = d.Parent)
        {
            dirs.Add(Path.Combine(d.FullName, "native", "bcx_core", "build"));
            dirs.Add(Path.Combine(d.FullName, "native", "bcx_core", "build", "Release"));
        }
        return dirs.Select(x => Path.Combine(x, file));
    }

    /// <summary>Checks whether the native library loads.</summary>
    /// <remarks>How it works: Calls bcx_version and catches load errors. Purpose: Lets the app run (with fallbacks) when the engine is missing.</remarks>
    private static (bool, string?, string?) Probe()
    {
        try
        {
            var v = bcx_version();
            return (v > 0, _handle != IntPtr.Zero ? Candidates().FirstOrDefault(File.Exists) : Lib, null);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return (false, null, e.Message);
        }
    }

    /// <summary>Throws a clear error when the native engine is missing.</summary>
    /// <remarks>How it works: Checks IsAvailable. Purpose: Features that need C++ fail with instructions instead of crashing.</remarks>
    public static void EnsureAvailable()
    {
        if (!IsAvailable)
            throw new InvalidOperationException("The native engine (bcxcore) is not installed. Build it with scripts/build-native.sh or scripts/build-native.ps1. " + LoadError);
    }

    // ------------------------------------------------------------------ helpers
    /// <summary>Encodes a string as NUL-terminated UTF-8.</summary>
    /// <remarks>How it works: UTF-8 bytes plus a zero byte. Purpose: Passing strings to C.</remarks>
    internal static byte[] Utf8(string? s)
    {
        var bytes = Encoding.UTF8.GetBytes(s ?? string.Empty);
        Array.Resize(ref bytes, bytes.Length + 1);   // NUL terminator
        return bytes;
    }

    /// <summary>Calls a "returns needed length" native function until the buffer is large enough.</summary>
    internal static string ReadString(Func<byte[]?, int, int> fill, int initial = 4096)
    {
        var buf = new byte[initial];
        var need = fill(buf, buf.Length);
        if (need > buf.Length) { buf = new byte[need]; need = fill(buf, buf.Length); }
        return Encoding.UTF8.GetString(buf, 0, Math.Min(need, buf.Length));
    }

    /// <summary>Reads bytes from a 'returns needed length' native function.</summary>
    /// <remarks>How it works: Calls once, grows the buffer if needed and calls again. Purpose: Safe buffer handling.</remarks>
    internal static byte[] ReadBytes(Func<byte[]?, int, int> fill, int initial = 64)
    {
        var buf = new byte[initial];
        var need = fill(buf, buf.Length);
        if (need > buf.Length) { buf = new byte[need]; need = fill(buf, buf.Length); }
        return buf.AsSpan(0, Math.Min(need, buf.Length)).ToArray();
    }

    /// <summary>Reads an error message from a native error buffer.</summary>
    /// <remarks>How it works: Decodes UTF-8 up to the first zero byte. Purpose: Readable native errors.</remarks>
    internal static string Error(byte[] err) { var n = Array.IndexOf(err, (byte)0); return Encoding.UTF8.GetString(err, 0, n < 0 ? err.Length : n); }

    // ------------------------------------------------------------------ imports
    [DllImport(Lib)] internal static extern int bcx_version();
    [DllImport(Lib)] internal static extern int bcx_hardware_threads();

    [DllImport(Lib)] internal static extern void bcx_matmul_f32(float[] a, float[] b, float[] c, int m, int k, int n, int threads);
    [DllImport(Lib)] internal static extern void bcx_matmul_bt_f32(float[] a, float[] b, float[] c, int m, int k, int n, int threads);
    [DllImport(Lib)] internal static extern void bcx_matmul_at_acc_f32(float[] a, float[] b, float[] c, int m, int k, int n, int threads);

    [DllImport(Lib)] internal static extern float bcx_l2norm(float[] v, int n);
    [DllImport(Lib)] internal static extern float bcx_cosine(float[] a, float[] b, int n);
    [DllImport(Lib)] internal static extern int bcx_topk_cosine(float[] matrix, int rows, int dim, float[] query, int k, int[] outIndex, float[] outScore, int threads);

    [DllImport(Lib)] internal static extern IntPtr bcx_bm25_create();
    [DllImport(Lib)] internal static extern void bcx_bm25_add(IntPtr index, long id, byte[] utf8);
    [DllImport(Lib)] internal static extern int bcx_bm25_search(IntPtr index, byte[] query, int k, long[] outIds, float[] outScores);
    [DllImport(Lib)] internal static extern int bcx_bm25_count(IntPtr index);
    [DllImport(Lib)] internal static extern void bcx_bm25_free(IntPtr index);
    [DllImport(Lib)] internal static extern int bcx_snippet(byte[] text, byte[] query, int maxChars, byte[]? output, int cap);
    [DllImport(Lib)] internal static extern int bcx_compress(byte[] query, byte[] context, int budgetTokens, byte[]? output, int cap);
    [DllImport(Lib)] internal static extern int bcx_estimate_tokens(byte[] utf8);

    [DllImport(Lib)] internal static extern IntPtr bcx_gguf_open(byte[] path, byte[] err, int errCap);
    [DllImport(Lib)] internal static extern int bcx_gguf_info_json(IntPtr gguf, byte[]? output, int cap);
    [DllImport(Lib)] internal static extern void bcx_gguf_close(IntPtr gguf);
    [DllImport(Lib)] internal static extern int bcx_gguf_quantize(byte[] inPath, byte[] outPath, int target, int threads, byte[] err, int errCap);
    [DllImport(Lib)] internal static extern int bcx_gguf_write_tiny_llama(byte[] path, uint seed);

    [DllImport(Lib)] internal static extern IntPtr bcx_llm_load(byte[] path, int nCtx, int threads, byte[] err, int errCap);
    [DllImport(Lib)] internal static extern int bcx_llm_info_json(IntPtr llm, byte[]? output, int cap);
    [DllImport(Lib)] internal static extern int bcx_llm_tokenize(IntPtr llm, byte[] utf8, int addBos, int parseSpecial, int[]? output, int cap);
    [DllImport(Lib)] internal static extern int bcx_llm_token_bytes(IntPtr llm, int token, byte[]? output, int cap);
    [DllImport(Lib)] internal static extern int bcx_llm_is_eog(IntPtr llm, int token);
    [DllImport(Lib)] internal static extern int bcx_llm_n_ctx(IntPtr llm);
    [DllImport(Lib)] internal static extern int bcx_llm_n_past(IntPtr llm);
    [DllImport(Lib)] internal static extern int bcx_llm_eval(IntPtr llm, int[] tokens, int n);
    [DllImport(Lib)] internal static extern int bcx_llm_sample(IntPtr llm, float temperature, int topK, float topP, float minP, float repeatPenalty, int repeatLastN);
    [DllImport(Lib)] internal static extern void bcx_llm_seed(IntPtr llm, ulong seed);
    [DllImport(Lib)] internal static extern void bcx_llm_truncate(IntPtr llm, int keep);
    [DllImport(Lib)] internal static extern void bcx_llm_free(IntPtr llm);

    // ------------------------------------------------------------------ public wrappers
    /// <summary>GGUF metadata and tensor list as JSON.</summary>
    public static string GgufInfoJson(string path)
    {
        EnsureAvailable();
        var err = new byte[512];
        var h = bcx_gguf_open(Utf8(path), err, err.Length);
        if (h == IntPtr.Zero) throw new InvalidDataException(Error(err));
        try { return ReadString((b, c) => bcx_gguf_info_json(h, b, c), 64 * 1024); }
        finally { bcx_gguf_close(h); }
    }

    /// <summary>Writes a quantized copy. target: Q8_0, Q4_0 or F16.</summary>
    public static void Quantize(string input, string output, string target, int threads = 0)
    {
        EnsureAvailable();
        var t = target.ToUpperInvariant() switch { "Q8_0" or "Q8" => 8, "Q4_0" or "Q4" => 2, "F16" => 1, _ => throw new ArgumentException("target must be Q8_0, Q4_0 or F16") };
        var err = new byte[512];
        if (bcx_gguf_quantize(Utf8(input), Utf8(output), t, threads, err, err.Length) != 0) throw new InvalidDataException(Error(err));
    }

    /// <summary>Writes a tiny random Llama model (tests and the first-run demo).</summary>
    public static void WriteTinyModel(string path, uint seed = 1234)
    {
        EnsureAvailable();
        if (bcx_gguf_write_tiny_llama(Utf8(path), seed) != 0) throw new IOException("could not write the demo model");
    }
}
