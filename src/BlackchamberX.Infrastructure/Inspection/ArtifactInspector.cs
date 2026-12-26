using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BlackchamberX.Infrastructure.Inspection;

public sealed record ArtifactFinding(string Severity, string Message);

public sealed record ArtifactReport(
    string FileName,
    long SizeBytes,
    string Sha384,
    string Kind,
    double EntropyBitsPerByte,
    IReadOnlyDictionary<string, string> Metadata,
    IReadOnlyList<ArtifactFinding> Findings)
{
    public bool HasErrors => Findings.Any(f => f.Severity == "error");
}

/// <summary>
/// Static, read-only triage of artifacts before the Studio trusts them (model files, plugin DLLs,
/// datasets), in the spirit of REA's evidence-first inspection and the static-analysis tools listed in
/// awesome-reverse-engineering. It never executes or loads the artifact:
/// GGUF headers are parsed with bounded reads, pickle-based PyTorch checkpoints (arbitrary code on
/// load) are flagged, safetensors headers are validated, PE/.NET images are inspected through
/// System.Reflection.Metadata (references, P/Invoke, strong name), and byte entropy is reported.
/// </summary>
public static class ArtifactInspector
{
    private const int MaxGgufString = 1 << 20;
    private const long MaxGgufArray = 1 << 24;

    /// <summary>Inspects a model or binary file before it is trusted.</summary>
    /// <remarks>How it works: Detects the format, reads metadata and records risky findings (pickles, executables, high entropy). Purpose: Stops unsafe model files at import.</remarks>
    public static ArtifactReport Inspect(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("artifact not found", path);
        var findings = new List<ArtifactFinding>();
        var meta = new Dictionary<string, string>();

        string sha;
        using (var fs = File.OpenRead(path)) sha = Convert.ToHexString(SHA384.HashData(fs));

        var head = new byte[Math.Min(info.Length, 1 << 20)];
        using (var fs = File.OpenRead(path)) _ = fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        var entropy = Entropy(head);

        var kind = Sniff(head, path);
        try
        {
            switch (kind)
            {
                case "gguf": InspectGguf(path, meta, findings); break;
                case "safetensors": InspectSafetensors(path, meta, findings); break;
                case "pytorch-pickle":
                case "pickle":
                    findings.Add(new("error", "pickle-based checkpoint: loading it can execute arbitrary code; convert to GGUF or safetensors in an isolated environment"));
                    break;
                case "pe": InspectPe(path, meta, findings); break;
                case "elf": findings.Add(new("warning", "native ELF executable/library")); break;
                case "macho": findings.Add(new("warning", "native Mach-O executable/library")); break;
                case "clms-envelope": meta["format"] = "CLMS AES-256-GCM envelope"; break;
                case "zip": findings.Add(new("info", "zip container")); break;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or BadImageFormatException or JsonException or OverflowException)
        {
            findings.Add(new("error", $"malformed {kind}: {ex.Message}"));
        }

        if (entropy > 7.95 && kind is "unknown" or "text") findings.Add(new("warning", "near-random content (encrypted or packed?)"));
        return new ArtifactReport(info.Name, info.Length, sha, kind, Math.Round(entropy, 3), meta, findings);
    }

    /// <summary>Detects a file format from its first bytes.</summary>
    /// <remarks>How it works: Checks magic numbers (GGUF, ZIP, PE, ELF, safetensors and others). Purpose: File type without trusting the extension.</remarks>
    public static string Sniff(byte[] h, string path)
    {
        bool Starts(params byte[] m) => h.Length >= m.Length && h.AsSpan(0, m.Length).SequenceEqual(m);
        if (Starts((byte)'G', (byte)'G', (byte)'U', (byte)'F')) return "gguf";
        if (Starts((byte)'C', (byte)'L', (byte)'M', (byte)'S')) return "clms-envelope";
        if (Starts((byte)'M', (byte)'Z')) return "pe";
        if (Starts(0x7F, (byte)'E', (byte)'L', (byte)'F')) return "elf";
        if (Starts(0xCF, 0xFA, 0xED, 0xFE) || Starts(0xCE, 0xFA, 0xED, 0xFE) || Starts(0xCA, 0xFE, 0xBA, 0xBE)) return "macho";
        if (Starts(0x80) && h.Length > 1 && h[1] is >= 2 and <= 5) return "pickle";
        if (Starts((byte)'P', (byte)'K', 3, 4))
        {
            // torch.save() zips contain a data.pkl
            var text = Encoding.ASCII.GetString(h);
            return text.Contains("data.pkl") || path.EndsWith(".pt") || path.EndsWith(".pth") || path.EndsWith(".bin") ? "pytorch-pickle" : "zip";
        }
        if (path.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase) && h.Length >= 8) return "safetensors";
        if (h.Length > 0 && h.Take(4096).All(b => b is 9 or 10 or 13 || b >= 32)) return "text";
        return "unknown";
    }

    /// <summary>Computes byte entropy.</summary>
    /// <remarks>How it works: Shannon entropy in bits per byte. Purpose: Flags packed or encrypted payloads.</remarks>
    public static double Entropy(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return 0;
        Span<int> counts = stackalloc int[256];
        foreach (var b in data) counts[b]++;
        double e = 0;
        foreach (var c in counts)
        {
            if (c == 0) continue;
            var p = c / (double)data.Length;
            e -= p * Math.Log2(p);
        }
        return e;
    }

    // ---------------------------------------------------------------- GGUF

    /// <summary>Reads GGUF header metadata.</summary>
    /// <remarks>How it works: Parses version, counts and key values with size limits. Purpose: Model metadata at import.</remarks>
    private static void InspectGguf(string path, Dictionary<string, string> meta, List<ArtifactFinding> findings)
    {
        using var r = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
        r.ReadUInt32();                                // magic
        var version = r.ReadUInt32();
        if (version is < 1 or > 3) throw new InvalidDataException($"unsupported GGUF version {version}");
        var tensors = version == 1 ? r.ReadUInt32() : r.ReadUInt64();
        var kvs = version == 1 ? r.ReadUInt32() : r.ReadUInt64();
        if (kvs > 100_000 || tensors > 1_000_000) throw new InvalidDataException("implausible GGUF header counts");
        meta["gguf.version"] = version.ToString();
        meta["tensor_count"] = tensors.ToString();

        string ReadString()
        {
            var len = version == 1 ? r.ReadUInt32() : r.ReadUInt64();
            if (len > MaxGgufString) throw new InvalidDataException("GGUF string too long");
            return Encoding.UTF8.GetString(r.ReadBytes((int)len));
        }

        object? ReadValue(uint type, int depth)
        {
            if (depth > 2) throw new InvalidDataException("GGUF arrays nested too deeply");
            switch (type)
            {
                case 0: return r.ReadByte();
                case 1: return r.ReadSByte();
                case 2: return r.ReadUInt16();
                case 3: return r.ReadInt16();
                case 4: return r.ReadUInt32();
                case 5: return r.ReadInt32();
                case 6: return r.ReadSingle();
                case 7: return r.ReadBoolean();
                case 8: return ReadString();
                case 9:
                    var itemType = r.ReadUInt32();
                    var count = version == 1 ? r.ReadUInt32() : r.ReadUInt64();
                    if (count > MaxGgufArray) throw new InvalidDataException("GGUF array too long");
                    for (ulong i = 0; i < count; i++) ReadValue(itemType, depth + 1);
                    return $"[array of {count}]";
                case 10: return r.ReadUInt64();
                case 11: return r.ReadInt64();
                case 12: return r.ReadDouble();
                default: throw new InvalidDataException($"unknown GGUF value type {type}");
            }
        }

        var interesting = new[] { "general.architecture", "general.name", "general.file_type", "general.quantization_version", "general.license", "tokenizer.ggml.model" };
        for (ulong i = 0; i < kvs; i++)
        {
            var key = ReadString();
            var type = r.ReadUInt32();
            var value = ReadValue(type, 0);
            if (interesting.Contains(key) || key.EndsWith(".context_length") || key.EndsWith(".block_count") || key.EndsWith(".embedding_length"))
                meta[key] = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
            if (key == "tokenizer.chat_template" && value is string tpl && tpl.Contains("{%") && (tpl.Contains("import") || tpl.Contains("__")))
                findings.Add(new("warning", "chat template contains unusual Jinja constructs; review before serving"));
        }
        if (!meta.ContainsKey("general.architecture")) findings.Add(new("warning", "GGUF lacks general.architecture"));
    }

    // ---------------------------------------------------------------- safetensors

    /// <summary>Reads a safetensors header.</summary>
    /// <remarks>How it works: Parses the JSON header length and contents. Purpose: Model metadata at import.</remarks>
    private static void InspectSafetensors(string path, Dictionary<string, string> meta, List<ArtifactFinding> findings)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        var len = r.ReadUInt64();
        if (len > 100_000_000) throw new InvalidDataException("safetensors header too large");
        using var doc = JsonDocument.Parse(r.ReadBytes((int)len));
        var tensors = doc.RootElement.EnumerateObject().Count(p => p.Name != "__metadata__");
        meta["tensor_count"] = tensors.ToString();
        findings.Add(new("info", "safetensors has no runtime in this build; convert to GGUF (soup export --format gguf)"));
    }

    // ---------------------------------------------------------------- PE / .NET

    private static readonly string[] RiskyNamespaces =
    {
        "System.Diagnostics.Process", "System.Net.Sockets", "System.Net.Http", "System.Reflection.Emit",
        "System.Runtime.InteropServices.Marshal", "Microsoft.Win32.Registry", "System.IO.Pipes", "System.Management"
    };

    /// <summary>Reads a Windows executable header.</summary>
    /// <remarks>How it works: Checks PE signatures and machine type. Purpose: Flags executables disguised as models.</remarks>
    private static void InspectPe(string path, Dictionary<string, string> meta, List<ArtifactFinding> findings)
    {
        using var fs = File.OpenRead(path);
        using var pe = new PEReader(fs);
        var headers = pe.PEHeaders;
        meta["machine"] = headers.CoffHeader.Machine.ToString();
        meta["subsystem"] = headers.PEHeader?.Subsystem.ToString() ?? "";
        if (!pe.HasMetadata)
        {
            meta["managed"] = "false";
            findings.Add(new("warning", "native PE image (not a .NET assembly)"));
            return;
        }

        var md = pe.GetMetadataReader();
        meta["managed"] = "true";
        if (md.IsAssembly)
        {
            var asm = md.GetAssemblyDefinition();
            meta["assembly"] = md.GetString(asm.Name);
            meta["version"] = asm.Version.ToString();
            meta["strong_named"] = (!asm.PublicKey.IsNil && md.GetBlobBytes(asm.PublicKey).Length > 0).ToString().ToLowerInvariant();
        }
        var refs = md.AssemblyReferences.Select(h => md.GetString(md.GetAssemblyReference(h).Name)).ToList();
        meta["references"] = string.Join(",", refs);

        var pinvokes = md.MethodDefinitions.Select(md.GetMethodDefinition)
            .Where(m => (m.Attributes & System.Reflection.MethodAttributes.PinvokeImpl) != 0)
            .Select(m => m.GetImport()).Select(i => md.GetString(md.GetModuleReference(i.Module).Name)).Distinct().ToList();
        if (pinvokes.Count > 0) findings.Add(new("error", $"P/Invoke into native code: {string.Join(", ", pinvokes)}"));

        var typeRefs = md.TypeReferences.Select(md.GetTypeReference)
            .Select(t => $"{md.GetString(t.Namespace)}.{md.GetString(t.Name)}").ToHashSet();
        foreach (var risky in RiskyNamespaces)
            if (typeRefs.Any(t => t.StartsWith(risky, StringComparison.Ordinal)))
                findings.Add(new("error", $"uses {risky}"));
        if (typeRefs.Contains("System.Reflection.Assembly") && md.MemberReferences.Select(md.GetMemberReference).Any(m => md.GetString(m.Name) is "Load" or "LoadFrom" or "LoadFile"))
            findings.Add(new("error", "loads other assemblies dynamically"));
        if ((headers.CorHeader?.Flags & CorFlags.ILOnly) == 0) findings.Add(new("error", "mixed-mode assembly (contains native code)"));
    }
}
