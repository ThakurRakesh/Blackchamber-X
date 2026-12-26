using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace BlackchamberX.Infrastructure.Security;

/// <summary>
/// Decrypts configuration values written as <c>enc:&lt;base64(nonce|tag|ciphertext)&gt;</c>
/// (AES-256-GCM). The 32-byte key comes from the CLMS_CONFIG_KEY environment variable (base64)
/// and is never stored in the repository. Plain values still work for development.
/// Create values with: <c>clms protect "value"</c>.
/// </summary>
public static class ConfigProtector
{
    public const string Prefix = "enc:";
    public const string KeyVariable = "CLMS_CONFIG_KEY";
    private static ReadOnlySpan<byte> Aad => "clms-config-v1"u8;

    /// <summary>Reads the config key from the environment.</summary>
    /// <remarks>How it works: Base64 CLMS_CONFIG_KEY, 32 bytes. Purpose: Key never stored in the repo.</remarks>
    public static byte[]? KeyFromEnvironment()
    {
        var b64 = Environment.GetEnvironmentVariable(KeyVariable);
        if (string.IsNullOrWhiteSpace(b64)) return null;
        var key = Convert.FromBase64String(b64.Trim());
        if (key.Length != 32) throw new InvalidOperationException($"{KeyVariable} must be a base64 32-byte key");
        return key;
    }

    /// <summary>Encrypts a config value to enc:...</summary>
    /// <remarks>How it works: AES-256-GCM with a random nonce. Purpose: Secrets in appsettings stay encrypted.</remarks>
    public static string Encrypt(string plaintext, byte[] key)
    {
        var data = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[data.Length];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, data, cipher, tag, Aad);
        return Prefix + Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
    }

    /// <summary>Decrypts an enc:... config value.</summary>
    /// <remarks>How it works: Splits nonce, tag and ciphertext and decrypts. Purpose: Startup secret loading.</remarks>
    public static string Decrypt(string value, byte[] key)
    {
        var raw = Convert.FromBase64String(value[Prefix.Length..]);
        if (raw.Length < 28) throw new CryptographicException("encrypted config value is too short");
        var plain = new byte[raw.Length - 28];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(raw.AsSpan(0, 12), raw.AsSpan(28), raw.AsSpan(12, 16), plain, Aad);
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>Replaces every enc: value in the configuration with its plaintext (in memory only).</summary>
    public static void DecryptInPlace(IConfiguration configuration, byte[]? key = null)
    {
        var encrypted = configuration.AsEnumerable()
            .Where(kv => kv.Value is not null && kv.Value.StartsWith(Prefix, StringComparison.Ordinal))
            .ToList();
        if (encrypted.Count == 0) return;

        key ??= KeyFromEnvironment()
                ?? throw new InvalidOperationException(
                    $"configuration contains encrypted values but {KeyVariable} is not set");
        foreach (var (k, v) in encrypted)
        {
            try { configuration[k] = Decrypt(v!, key); }
            catch (CryptographicException) { throw new InvalidOperationException($"could not decrypt configuration value '{k}' (wrong {KeyVariable}?)"); }
        }
    }
}
