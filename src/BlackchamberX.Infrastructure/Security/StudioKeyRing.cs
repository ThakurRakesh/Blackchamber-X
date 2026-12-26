using System.Security.Cryptography;
using System.Text;
using BlackchamberX.Application.Abstractions;

namespace BlackchamberX.Infrastructure.Security;

/// <summary>
/// Holds the install's 256-bit master key and derives purpose-bound subkeys with HKDF-SHA-384,
/// so no two subsystems share a key. The master key never sits on disk in plain form:
/// <list type="bullet">
/// <item><c>BCX_MASTER_KEY</c> (base64) can supply it directly (e.g. from a secrets manager).</item>
/// <item>Otherwise it lives in the key file, wrapped with AES-256-GCM under a key derived from
/// <c>BCX_MASTER_PASSPHRASE</c> (PBKDF2-SHA-512, 600,000 iterations) — the recommended setup.</item>
/// <item>Without a passphrase: Windows DPAPI (machine scope), or on other systems a machine-bound
/// key (weaker; a warning is logged). A key file written before this change is re-wrapped on load.</item>
/// </list>
/// </summary>
public sealed class StudioKeyRing
{
    private readonly byte[] _master;
    private const string Prefix = "bcx-key-v2:";
    public const int PassphraseIterations = 600_000;

    /// <summary>How the key file is protected: passphrase, dpapi, machine, or env (no file).</summary>
    public string Protection { get; private init; } = "memory";

    /// <summary>Creates the key ring from the master key.</summary>
    /// <remarks>How it works: Keeps a copy of the 256-bit master key for HKDF key derivation. Purpose: Every subsystem gets its own derived key.</remarks>
    public StudioKeyRing(byte[] masterKey)
    {
        if (masterKey.Length != 32) throw new ArgumentException("master key must be 32 bytes");
        _master = masterKey;
    }

    /// <summary>Loads the master key, creating it on first run.</summary>
    /// <remarks>How it works: Uses BCX_MASTER_KEY, else the key file wrapped by passphrase, DPAPI or machine key, upgrading the wrapping when possible. Purpose: Root of all encryption at rest.</remarks>
    public static StudioKeyRing LoadOrCreate(string keyFilePath)
    {
        var env = BlackchamberX.Domain.Common.Env.Get("MASTER_KEY");
        if (!string.IsNullOrWhiteSpace(env)) return new StudioKeyRing(Convert.FromBase64String(env)) { Protection = "env" };
        var passphrase = BlackchamberX.Domain.Common.Env.Get("MASTER_PASSPHRASE");

        byte[] key;
        string protection;
        if (File.Exists(keyFilePath))
        {
            var text = File.ReadAllText(keyFilePath).Trim();
            (key, protection) = Unwrap(text, keyFilePath, passphrase);
            var desired = PreferredProtection(passphrase);
            if (protection != desired && Rank(desired) >= Rank(protection))
            {
                WriteKeyFile(keyFilePath, Wrap(key, keyFilePath, passphrase, desired));   // upgrade: plain → wrapped, machine → passphrase
                protection = desired;
            }
        }
        else
        {
            key = RandomNumberGenerator.GetBytes(32);
            protection = PreferredProtection(passphrase);
            WriteKeyFile(keyFilePath, Wrap(key, keyFilePath, passphrase, protection));
        }
        return new StudioKeyRing(key) { Protection = protection };
    }

    /// <summary>Re-wraps the key file under a new passphrase (CLI: <c>bcx key passphrase</c>).</summary>
    public static void ChangePassphrase(string keyFilePath, string? currentPassphrase, string newPassphrase)
    {
        if (string.IsNullOrEmpty(newPassphrase) || newPassphrase.Length < 12) throw new ArgumentException("the new passphrase must be at least 12 characters");
        var (key, _) = Unwrap(File.ReadAllText(keyFilePath).Trim(), keyFilePath, currentPassphrase);
        try { WriteKeyFile(keyFilePath, Wrap(key, keyFilePath, newPassphrase, "passphrase")); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    /// <summary>Ranks key protections.</summary>
    /// <remarks>How it works: passphrase &gt; dpapi &gt; machine. Purpose: Automatic upgrades.</remarks>
    private static int Rank(string p) => p switch { "passphrase" => 3, "dpapi" => 2, "machine" => 1, _ => 0 };

    /// <summary>Chooses the best available protection.</summary>
    /// <remarks>How it works: Passphrase when set, else DPAPI on Windows, else machine-bound. Purpose: Strongest wrapping by default.</remarks>
    private static string PreferredProtection(string? passphrase)
        => !string.IsNullOrEmpty(passphrase) ? "passphrase" : OperatingSystem.IsWindows() ? "dpapi" : "machine";

    /// <summary>Writes the key file with owner-only access.</summary>
    /// <remarks>How it works: Creates the folder, writes and restricts permissions. Purpose: Key file protection.</remarks>
    private static void WriteKeyFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Wraps the master key for storage.</summary>
    /// <remarks>How it works: AES-256-GCM under a key from PBKDF2-SHA-512, DPAPI or a machine-bound HKDF key. Purpose: The key is never stored in plain.</remarks>
    private static string Wrap(byte[] key, string keyFilePath, string? passphrase, string protection)
    {
        switch (protection)
        {
            case "passphrase":
            {
                var salt = RandomNumberGenerator.GetBytes(16);
                var kek = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase!), salt, PassphraseIterations, HashAlgorithmName.SHA512, 32);
                return Prefix + "passphrase:" + Seal(key, kek, salt);
            }
            case "dpapi" when OperatingSystem.IsWindows():
                return Prefix + "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(key, Encoding.UTF8.GetBytes("blackchamber-x-master"), DataProtectionScope.LocalMachine));
            default:
            {
                var salt = RandomNumberGenerator.GetBytes(16);
                return Prefix + "machine:" + Seal(key, MachineKek(keyFilePath, salt), salt);
            }
        }
    }

    /// <summary>Unwraps the master key from the key file.</summary>
    /// <remarks>How it works: Reads the protection kind and decrypts; old plain files are accepted for upgrade. Purpose: Startup.</remarks>
    private static (byte[] Key, string Protection) Unwrap(string text, string keyFilePath, string? passphrase)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal))
            return (Convert.FromBase64String(text), "plain");               // pre-v2 file: re-wrapped by the caller
        var rest = text[Prefix.Length..];
        var colon = rest.IndexOf(':');
        var kind = rest[..colon];
        var body = rest[(colon + 1)..];
        switch (kind)
        {
            case "passphrase":
                if (string.IsNullOrEmpty(passphrase))
                    throw new InvalidOperationException("the master key is passphrase-protected: set BCX_MASTER_PASSPHRASE before starting Blackchamber-X");
                return (Open(body, salt => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, PassphraseIterations, HashAlgorithmName.SHA512, 32),
                    "wrong BCX_MASTER_PASSPHRASE"), "passphrase");
            case "dpapi" when OperatingSystem.IsWindows():
                return (ProtectedData.Unprotect(Convert.FromBase64String(body), Encoding.UTF8.GetBytes("blackchamber-x-master"), DataProtectionScope.LocalMachine), "dpapi");
            case "machine":
                return (Open(body, salt => MachineKek(keyFilePath, salt), "the key file was moved to another machine; restore it with BCX_MASTER_KEY"), "machine");
            default:
                throw new InvalidOperationException($"the master key file uses '{kind}' protection, which this system can't open");
        }
    }

    /// <summary>Seals a key with a key-encryption key.</summary>
    /// <remarks>How it works: AES-256-GCM; salt, nonce, tag and ciphertext together. Purpose: Key wrapping.</remarks>
    private static string Seal(byte[] key, byte[] kek, byte[] salt)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var ct = new byte[key.Length];
        using (var aes = new AesGcm(kek, 16)) aes.Encrypt(nonce, key, ct, tag, "bcx-master-key"u8);
        CryptographicOperations.ZeroMemory(kek);
        return Convert.ToBase64String([.. salt, .. nonce, .. tag, .. ct]);
    }

    /// <summary>Opens a sealed key.</summary>
    /// <remarks>How it works: Splits the parts, derives the KEK and decrypts. Purpose: Key unwrapping.</remarks>
    private static byte[] Open(string body, Func<byte[], byte[]> kekFor, string failure)
    {
        var raw = Convert.FromBase64String(body);
        if (raw.Length != 16 + 12 + 16 + 32) throw new InvalidOperationException("the master key file is damaged");
        var kek = kekFor(raw[..16]);
        var key = new byte[32];
        try
        {
            using var aes = new AesGcm(kek, 16);
            aes.Decrypt(raw.AsSpan(16, 12), raw.AsSpan(44, 32), raw.AsSpan(28, 16), key, "bcx-master-key"u8);
            return key;
        }
        catch (AuthenticationTagMismatchException) { throw new InvalidOperationException(failure); }
        finally { CryptographicOperations.ZeroMemory(kek); }
    }

    /// <summary>Machine-bound key-encryption key: ties the key file to this machine and folder. Weaker than a passphrase.</summary>
    private static byte[] MachineKek(string keyFilePath, byte[] salt)
    {
        string machineId = Environment.MachineName;
        foreach (var f in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
            if (File.Exists(f)) { machineId = File.ReadAllText(f).Trim(); break; }
        var ikm = Encoding.UTF8.GetBytes($"{machineId}|{Path.GetFullPath(keyFilePath)}");
        return HKDF.DeriveKey(HashAlgorithmName.SHA384, ikm, 32, salt, "bcx-machine-kek"u8.ToArray());
    }

    /// <summary>Derives a purpose-specific key.</summary>
    /// <remarks>How it works: HKDF-SHA-384 from the master key. Purpose: Separate keys for databases, files and signatures.</remarks>
    public byte[] DeriveKey(string purpose, int length = 32)
        => HKDF.DeriveKey(HashAlgorithmName.SHA384, _master, length, info: Encoding.UTF8.GetBytes("clms:" + purpose));
}

/// <summary>AES-256-GCM protection for small secrets (connection strings). Output: base64(nonce|tag|ciphertext).</summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    private readonly byte[] _key;

    /// <summary>Creates the aes gcm secret protector.</summary>
    /// <remarks>How it works: Stores its dependencies (keys, _key). Purpose: Created by dependency injection or by its owner.</remarks>
    public AesGcmSecretProtector(StudioKeyRing keys) => _key = keys.DeriveKey("secret-protector");

    /// <summary>Encrypts a small secret.</summary>
    /// <remarks>How it works: AES-256-GCM with a derived key; base64 output. Purpose: Sealed settings and records.</remarks>
    public string Protect(string plaintext)
    {
        var data = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[data.Length];
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, data, cipher, tag, "clms-secret-v1"u8);
        return Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
    }

    /// <summary>Decrypts a small secret.</summary>
    /// <remarks>How it works: Reverses Protect. Purpose: Sealed settings and records.</remarks>
    public string Unprotect(string protectedValue)
    {
        var raw = Convert.FromBase64String(protectedValue);
        if (raw.Length < 28) throw new CryptographicException("protected value too short");
        var plain = new byte[raw.Length - 28];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(raw.AsSpan(0, 12), raw.AsSpan(28), raw.AsSpan(12, 16), plain, "clms-secret-v1"u8);
        return Encoding.UTF8.GetString(plain);
    }
}
