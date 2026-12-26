using System.Security.Cryptography;
using System.Text;
using BlackchamberX.Application.Abstractions;
using Konscious.Security.Cryptography;

namespace BlackchamberX.Infrastructure.Security;

/// <summary>
/// Argon2id password hashing. Encodes salt + parameters alongside the hash so verification is
/// self-describing. Parameters are conservative defaults; tune per deployment hardware.
/// </summary>
public sealed class Argon2PasswordHasher : IPasswordHasher
{
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int DegreeOfParallelism = 4;
    private const int Iterations = 3;
    private const int MemoryKb = 64 * 1024; // 64 MiB

    /// <summary>Hashes a password with Argon2id.</summary>
    /// <remarks>How it works: Random salt, encodes parameters, salt and hash together. Purpose: Passwords are never stored in plain.</remarks>
    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Derive(password, salt, Iterations, MemoryKb, DegreeOfParallelism, HashSize);
        return $"$argon2id$v=19$m={MemoryKb},t={Iterations},p={DegreeOfParallelism}$" +
               $"{Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>Verifies a password.</summary>
    /// <remarks>How it works: Recomputes with the stored parameters and compares in constant time. Purpose: Sign-in.</remarks>
    public bool Verify(string password, string encoded)
    {
        try
        {
            var parts = encoded.Split('$', StringSplitOptions.RemoveEmptyEntries);
            // parts: [argon2id, v=19, m=..,t=..,p=.., saltB64, hashB64]
            var pv = parts[2].Split(',');
            var m = int.Parse(pv[0].Split('=')[1]);
            var t = int.Parse(pv[1].Split('=')[1]);
            var p = int.Parse(pv[2].Split('=')[1]);
            var salt = Convert.FromBase64String(parts[3]);
            var expected = Convert.FromBase64String(parts[4]);
            var actual = Derive(password, salt, t, m, p, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Runs Argon2id.</summary>
    /// <remarks>How it works: Konscious Argon2id with the given cost. Purpose: Password hashing.</remarks>
    private static byte[] Derive(string password, byte[] salt, int iterations, int memoryKb, int parallelism, int size)
    {
        using var argon = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            Iterations = iterations,
            MemorySize = memoryKb,
            DegreeOfParallelism = parallelism
        };
        return argon.GetBytes(size);
    }
}
