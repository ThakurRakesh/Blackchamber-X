using System.Security.Cryptography;
using System.Text;
using CustomLLMStudio.Application.Abstractions;

namespace CustomLLMStudio.Infrastructure.Security;

/// <summary>
/// Holds the install's 256-bit master key and derives purpose-bound subkeys with HKDF-SHA-384,
/// so no two subsystems share a key. The master key comes from the CLMS_MASTER_KEY environment
/// variable (base64) or a key file created on first run with owner-only permissions. In a
/// hardened deployment, replace this with an HSM / TPM-backed provider behind the same API.
/// </summary>
public sealed class StudioKeyRing
{
    private readonly byte[] _master;

    public StudioKeyRing(byte[] masterKey)
    {
        if (masterKey.Length != 32) throw new ArgumentException("master key must be 32 bytes");
        _master = masterKey;
    }

    public static StudioKeyRing LoadOrCreate(string keyFilePath)
    {
        var env = Environment.GetEnvironmentVariable("CLMS_MASTER_KEY");
        if (!string.IsNullOrWhiteSpace(env)) return new StudioKeyRing(Convert.FromBase64String(env));

        if (File.Exists(keyFilePath)) return new StudioKeyRing(Convert.FromBase64String(File.ReadAllText(keyFilePath).Trim()));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(keyFilePath))!);
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllText(keyFilePath, Convert.ToBase64String(key));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(keyFilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return new StudioKeyRing(key);
    }

    public byte[] DeriveKey(string purpose, int length = 32)
        => HKDF.DeriveKey(HashAlgorithmName.SHA384, _master, length, info: Encoding.UTF8.GetBytes("clms:" + purpose));
}

/// <summary>AES-256-GCM protection for small secrets (connection strings). Output: base64(nonce|tag|ciphertext).</summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    private readonly byte[] _key;

    public AesGcmSecretProtector(StudioKeyRing keys) => _key = keys.DeriveKey("secret-protector");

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
