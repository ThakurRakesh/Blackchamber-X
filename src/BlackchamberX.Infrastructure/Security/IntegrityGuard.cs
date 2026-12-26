using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BlackchamberX.Infrastructure.Security;

public sealed record IntegrityResult(bool Ok, bool ManifestPresent, string Message, IReadOnlyList<string> Problems);

/// <summary>
/// Anti-tamper startup check. At release time <c>clms integrity sign</c> hashes every .dll/.exe
/// in the publish folder (SHA-384) into integrity.manifest.json and signs it with an ECDSA P-384
/// private key kept offline. At startup the app verifies the signature with the public key from
/// configuration and re-hashes each binary. Any mismatch: the app refuses to run and exits
/// cleanly. It never deletes or corrupts files.
/// </summary>
public static class IntegrityGuard
{
    public const string ManifestName = "integrity.manifest.json";
    public const string SignatureName = "integrity.manifest.sig";

    private sealed class Manifest
    {
        public string Product { get; set; } = "BlackchamberX";
        public DateTime CreatedUtc { get; set; }
        public Dictionary<string, string> Files { get; set; } = new();
    }

    /// <summary>Lists the binaries covered by the integrity manifest.</summary>
    /// <remarks>How it works: DLLs, EXEs, native .so/.dylib and the app host. Purpose: DLL locks.</remarks>
    public static IEnumerable<string> Binaries(string dir)
        => Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".so", StringComparison.Ordinal) || f.EndsWith(".dylib", StringComparison.Ordinal)   // native engine (bcxcore)
                        || Path.GetFileName(f) == Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? ""))
            .OrderBy(f => f, StringComparer.Ordinal);

    /// <summary>Writes a signed integrity manifest.</summary>
    /// <remarks>How it works: SHA-256 of every binary, signed with ECDSA P-384. Purpose: Release signing.</remarks>
    public static void Sign(string publishDir, string privateKeyPem)
    {
        var manifest = new Manifest { CreatedUtc = DateTime.UtcNow };
        foreach (var f in Binaries(publishDir))
            manifest.Files[Path.GetFileName(f)] = Hash(f);
        var json = JsonSerializer.SerializeToUtf8Bytes(manifest, new JsonSerializerOptions { WriteIndented = true });
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privateKeyPem);
        File.WriteAllBytes(Path.Combine(publishDir, ManifestName), json);
        File.WriteAllText(Path.Combine(publishDir, SignatureName), Convert.ToBase64String(ecdsa.SignData(json, HashAlgorithmName.SHA384)));
    }

    /// <summary>Creates an ECDSA P-384 key pair.</summary>
    /// <remarks>How it works: Exports PEM private and public keys. Purpose: Release signing set-up.</remarks>
    public static (string PrivatePem, string PublicPem) CreateKeyPair()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        return (ecdsa.ExportPkcs8PrivateKeyPem(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    /// <summary>Verifies the binaries against the signed manifest.</summary>
    /// <remarks>How it works: Checks the signature, then every hash; reports missing or changed files. Purpose: The app refuses to run when tampered.</remarks>
    public static IntegrityResult Verify(string baseDir, string? publicKeyPem)
    {
        var manifestPath = Path.Combine(baseDir, ManifestName);
        var sigPath = Path.Combine(baseDir, SignatureName);
        if (!File.Exists(manifestPath))
            return new IntegrityResult(true, false, "no integrity manifest (development build)", Array.Empty<string>());

        var problems = new List<string>();
        var json = File.ReadAllBytes(manifestPath);
        if (string.IsNullOrWhiteSpace(publicKeyPem)) problems.Add("manifest present but no public key configured");
        else if (!File.Exists(sigPath)) problems.Add("manifest signature missing");
        else
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(publicKeyPem);
            if (!ecdsa.VerifyData(json, Convert.FromBase64String(File.ReadAllText(sigPath).Trim()), HashAlgorithmName.SHA384))
                problems.Add("manifest signature invalid");
        }

        var manifest = JsonSerializer.Deserialize<Manifest>(json) ?? new Manifest();
        foreach (var (name, expected) in manifest.Files)
        {
            var path = Path.Combine(baseDir, name);
            if (!File.Exists(path)) problems.Add($"missing {name}");
            else if (Hash(path) != expected) problems.Add($"modified {name}");
        }
        foreach (var f in Binaries(baseDir))
            if (!manifest.Files.ContainsKey(Path.GetFileName(f))) problems.Add($"unexpected binary {Path.GetFileName(f)}");

        return problems.Count == 0
            ? new IntegrityResult(true, true, $"integrity verified ({manifest.Files.Count} binaries)", problems)
            : new IntegrityResult(false, true, "tampering detected", problems);
    }

    /// <summary>Hashes a file with SHA-256.</summary>
    /// <remarks>How it works: Streams the file. Purpose: Manifest entries.</remarks>
    private static string Hash(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA384.HashData(fs));
    }
}
