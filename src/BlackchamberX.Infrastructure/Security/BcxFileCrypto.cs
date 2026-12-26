using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlackchamberX.Infrastructure.Services;

namespace BlackchamberX.Infrastructure.Security;

public enum BcxFileAlgorithm : byte { Aes256Gcm = 1, Aes256CbcHmacSha512 = 2 }
public enum BcxKdf : byte { Pbkdf2Sha256 = 1, Pbkdf2Sha512 = 2 }

/// <summary>
/// Encryption settings an administrator can change at runtime (Settings → Encryption). AES-256 is
/// the floor: only the mode, the key-derivation function and its cost can be chosen, never a
/// smaller key.
/// </summary>
public sealed record CryptoSettings
{
    public BcxFileAlgorithm FileAlgorithm { get; init; } = BcxFileAlgorithm.Aes256Gcm;
    public BcxKdf Kdf { get; init; } = BcxKdf.Pbkdf2Sha512;
    /// <summary>PBKDF2 iterations for password-protected files. OWASP 2023: ≥ 210,000 for SHA-512.</summary>
    public int KdfIterations { get; init; } = 600_000;
    public int MinFilePasswordLength { get; init; } = 10;
    /// <summary>Downloads are always encrypted; this only controls whether a share link may be created without a password (never by default).</summary>
    public bool ShareLinksRequirePassword { get; init; } = true;

    public const int MinIterations = 210_000;
    public const int MaxIterations = 5_000_000;

    /// <summary>Checks the settings are safe.</summary>
    /// <remarks>How it works: Known algorithm and KDF, iterations and password length within limits. Purpose: Users can tune, never weaken below the floor.</remarks>
    public CryptoSettings Validate()
    {
        if (!Enum.IsDefined(FileAlgorithm)) throw new ArgumentException("unknown file algorithm");
        if (!Enum.IsDefined(Kdf)) throw new ArgumentException("unknown key-derivation function");
        if (KdfIterations is < MinIterations or > MaxIterations) throw new ArgumentException($"KDF iterations must be {MinIterations:N0}-{MaxIterations:N0}");
        if (MinFilePasswordLength is < 8 or > 128) throw new ArgumentException("minimum password length must be 8-128");
        return this;
    }
}

/// <summary>Loads and saves <see cref="CryptoSettings"/> as an AES-256-GCM sealed file next to the data.</summary>
public sealed class CryptoSettingsStore
{
    private readonly string _path;
    private readonly AesGcmSecretProtector _protector;
    private CryptoSettings _current;
    private readonly Lock _gate = new();

    /// <summary>Creates the crypto settings store.</summary>
    /// <remarks>How it works: Stores its dependencies (paths, keys). Purpose: Created by dependency injection or by its owner.</remarks>
    public CryptoSettingsStore(StudioPaths paths, StudioKeyRing keys)
    {
        _path = Path.Combine(paths.DataDirectory, "crypto-settings.bcx");
        _protector = new AesGcmSecretProtector(keys);
        _current = Load();
    }

    public CryptoSettings Current { get { lock (_gate) return _current; } }

    /// <summary>Loads the sealed settings.</summary>
    /// <remarks>How it works: Decrypts the settings file; secure defaults when missing or unreadable. Purpose: Settings survive restarts.</remarks>
    private CryptoSettings Load()
    {
        try
        {
            if (!File.Exists(_path)) return new CryptoSettings();
            return JsonSerializer.Deserialize<CryptoSettings>(_protector.Unprotect(File.ReadAllText(_path)))?.Validate() ?? new CryptoSettings();
        }
        catch (Exception e) when (e is CryptographicException or JsonException or ArgumentException or FormatException or IOException)
        {
            return new CryptoSettings();   // unreadable settings fall back to the secure defaults
        }
    }

    /// <summary>Saves the settings sealed with the master key.</summary>
    /// <remarks>How it works: Validates, encrypts and writes atomically. Purpose: Admins change encryption settings.</remarks>
    public CryptoSettings Save(CryptoSettings settings)
    {
        settings.Validate();
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, _protector.Protect(JsonSerializer.Serialize(settings)));
            File.Move(tmp, _path, overwrite: true);
            _current = settings;
        }
        return settings;
    }
}

/// <summary>
/// The Blackchamber-X password-protected file format (".bcx"). Every file that leaves the server
/// (downloads, share links, reports, exports) is wrapped in it with a password the user chooses.
///
/// Header: "BCXF" | ver(1)=1 | alg(1) | kdf(1) | iterations(4, BE) | salt(16)
///   alg 1 (AES-256-GCM): noncePrefix(4) then chunks [len(4) | counter(8) | tag(16) | ct(len)];
///        AAD = header ‖ counter ‖ final-flag, so truncation, reordering or header edits fail.
///   alg 2 (AES-256-CBC + HMAC-SHA-512, encrypt-then-MAC): iv(16) | ct | mac(64) over header ‖ iv ‖ ct.
/// Keys: PBKDF2(password, salt, iterations) → 64 bytes = encryption key (32) ‖ MAC key (32).
/// The browser can open it with WebCrypto (see wwwroot/bcx.js); the CLI with `bcx file decrypt`.
/// </summary>
public static class BcxFileCrypto
{
    public static readonly byte[] Magic = "BCXF"u8.ToArray();
    public const byte Version = 1;
    public const string Extension = ".bcx";
    private const int HeaderLength = 4 + 1 + 1 + 1 + 4 + 16;
    private const int ChunkSize = 64 * 1024;

    /// <summary>Checks a file password is long enough.</summary>
    /// <remarks>How it works: Minimum from settings, maximum 1,024. Purpose: No weak file passwords.</remarks>
    public static void CheckPassword(string? password, CryptoSettings settings)
    {
        if (string.IsNullOrEmpty(password) || password.Length < settings.MinFilePasswordLength)
            throw new ArgumentException($"choose a file password of at least {settings.MinFilePasswordLength} characters");
        if (password.Length > 1024) throw new ArgumentException("password is too long");
    }

    /// <summary>Derives encryption and MAC keys from a password.</summary>
    /// <remarks>How it works: PBKDF2 (SHA-256 or SHA-512) to 64 bytes. Purpose: .bcx keys.</remarks>
    private static byte[] DeriveKeys(string password, byte[] salt, BcxKdf kdf, int iterations)
        => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations,
            kdf == BcxKdf.Pbkdf2Sha256 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA512, 64);

    /// <summary>Writes a password-protected .bcx file.</summary>
    /// <remarks>How it works: Header, PBKDF2 keys, then AES-256-GCM chunks or CBC+HMAC. Purpose: Every file leaving the server is protected.</remarks>
    public static async Task EncryptAsync(Stream plaintext, Stream output, string password, CryptoSettings settings, CancellationToken ct = default)
    {
        settings.Validate();
        CheckPassword(password, settings);
        var salt = RandomNumberGenerator.GetBytes(16);
        var header = new byte[HeaderLength];
        Magic.CopyTo(header, 0);
        header[4] = Version;
        header[5] = (byte)settings.FileAlgorithm;
        header[6] = (byte)settings.Kdf;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(7), settings.KdfIterations);
        salt.CopyTo(header, 11);
        var keys = DeriveKeys(password, salt, settings.Kdf, settings.KdfIterations);
        try
        {
            await output.WriteAsync(header, ct);
            if (settings.FileAlgorithm == BcxFileAlgorithm.Aes256Gcm) await EncryptGcmAsync(plaintext, output, header, keys.AsMemory(0, 32), ct);
            else await EncryptCbcAsync(plaintext, output, header, keys, ct);
        }
        finally { CryptographicOperations.ZeroMemory(keys); }
    }

    /// <summary>Protects a byte array.</summary>
    /// <remarks>How it works: Wraps the stream version. Purpose: Small files and reports.</remarks>
    public static async Task<byte[]> EncryptAsync(byte[] plaintext, string password, CryptoSettings settings, CancellationToken ct = default)
    {
        using var output = new MemoryStream();
        await EncryptAsync(new MemoryStream(plaintext, false), output, password, settings, ct);
        return output.ToArray();
    }

    /// <summary>Opens a .bcx file.</summary>
    /// <remarks>How it works: Checks the header, derives keys, decrypts and verifies. Purpose: Reading protected files.</remarks>
    public static async Task DecryptAsync(Stream input, Stream plaintext, string password, CancellationToken ct = default)
    {
        if (!input.CanSeek)
        {
            var buffered = new MemoryStream();
            await input.CopyToAsync(buffered, ct);
            buffered.Position = 0;
            input = buffered;
        }
        var header = new byte[HeaderLength];
        if (await input.ReadAtLeastAsync(header, HeaderLength, false, ct) != HeaderLength || !header.AsSpan(0, 4).SequenceEqual(Magic) || header[4] != Version)
            throw new CryptographicException("not a Blackchamber-X protected file");
        var alg = (BcxFileAlgorithm)header[5];
        var kdf = (BcxKdf)header[6];
        var iterations = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(7));
        if (!Enum.IsDefined(alg) || !Enum.IsDefined(kdf) || iterations is < 1_000 or > CryptoSettings.MaxIterations)
            throw new CryptographicException("unsupported or damaged file header");
        var keys = DeriveKeys(password ?? "", header[11..27], kdf, iterations);
        try
        {
            if (alg == BcxFileAlgorithm.Aes256Gcm) await DecryptGcmAsync(input, plaintext, header, keys.AsMemory(0, 32), ct);
            else await DecryptCbcAsync(input, plaintext, header, keys, ct);
        }
        finally { CryptographicOperations.ZeroMemory(keys); }
    }

    /// <summary>Opens a .bcx byte array.</summary>
    /// <remarks>How it works: Wraps the stream version. Purpose: Small files and reports.</remarks>
    public static async Task<byte[]> DecryptAsync(byte[] file, string password, CancellationToken ct = default)
    {
        using var output = new MemoryStream();
        await DecryptAsync(new MemoryStream(file, false), output, password, ct);
        return output.ToArray();
    }

    // ------------------------------------------------------------------ AES-256-GCM, chunked
    /// <summary>Builds a chunk's additional data.</summary>
    /// <remarks>How it works: Header, counter and final flag. Purpose: Header edits, truncation and reordering fail.</remarks>
    private static byte[] Aad(byte[] header, long counter, bool final)
    {
        var aad = new byte[header.Length + 9];
        header.CopyTo(aad, 0);
        BinaryPrimitives.WriteInt64BigEndian(aad.AsSpan(header.Length), counter);
        aad[^1] = final ? (byte)1 : (byte)0;
        return aad;
    }

    /// <summary>Encrypts in AES-256-GCM chunks.</summary>
    /// <remarks>How it works: Reads ahead so the final flag is exact. Purpose: Streaming .bcx.</remarks>
    private static async Task EncryptGcmAsync(Stream input, Stream output, byte[] header, ReadOnlyMemory<byte> key, CancellationToken ct)
    {
        var prefix = RandomNumberGenerator.GetBytes(4);
        await output.WriteAsync(prefix, ct);
        using var aes = new AesGcm(key.Span, 16);
        var buf = new byte[ChunkSize];
        var next = new byte[ChunkSize];
        var read = await input.ReadAtLeastAsync(buf, ChunkSize, false, ct);
        long counter = 0;
        while (true)
        {
            // look ahead one chunk so the final flag is exact even when the size is a multiple of the chunk size
            var nextRead = read == ChunkSize ? await input.ReadAtLeastAsync(next, ChunkSize, false, ct) : 0;
            var final = nextRead == 0;
            var nonce = new byte[12];
            prefix.CopyTo(nonce, 0);
            BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4), counter);
            var cipher = new byte[read];
            var tag = new byte[16];
            aes.Encrypt(nonce, buf.AsSpan(0, read), cipher, tag, Aad(header, counter, final));
            var meta = new byte[12];
            BinaryPrimitives.WriteInt32BigEndian(meta, read);
            BinaryPrimitives.WriteInt64BigEndian(meta.AsSpan(4), counter);
            await output.WriteAsync(meta, ct);
            await output.WriteAsync(tag, ct);
            await output.WriteAsync(cipher, ct);
            if (final) break;
            (buf, next) = (next, buf);
            read = nextRead;
            counter++;
        }
    }

    /// <summary>Decrypts AES-256-GCM chunks.</summary>
    /// <remarks>How it works: Checks order and tags, writes a chunk only once the next is read. Purpose: Streaming .bcx.</remarks>
    private static async Task DecryptGcmAsync(Stream input, Stream output, byte[] header, ReadOnlyMemory<byte> key, CancellationToken ct)
    {
        var prefix = new byte[4];
        if (await input.ReadAtLeastAsync(prefix, 4, false, ct) != 4) throw new CryptographicException("file is truncated");
        using var aes = new AesGcm(key.Span, 16);
        var meta = new byte[12];
        var tag = new byte[16];
        long expected = 0;
        byte[]? pending = null;
        while (true)
        {
            var got = await input.ReadAtLeastAsync(meta, 12, false, ct);
            if (got == 0) break;
            if (got != 12) throw new CryptographicException("file is truncated");
            var len = BinaryPrimitives.ReadInt32BigEndian(meta);
            var counter = BinaryPrimitives.ReadInt64BigEndian(meta.AsSpan(4));
            if (len is < 0 or > ChunkSize || counter != expected) throw new CryptographicException("file is damaged or reordered");
            if (await input.ReadAtLeastAsync(tag, 16, false, ct) != 16) throw new CryptographicException("file is truncated");
            var cipher = new byte[len];
            if (await input.ReadAtLeastAsync(cipher, len, false, ct) != len) throw new CryptographicException("file is truncated");
            // the previous chunk is now known not to be final
            if (pending is not null) { await output.WriteAsync(pending, ct); pending = null; }
            var plain = new byte[len];
            var nonce = new byte[12];
            prefix.CopyTo(nonce, 0);
            BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4), counter);
            // try as final first only when nothing follows; otherwise as non-final
            var isLast = input.Position >= input.Length;
            try { aes.Decrypt(nonce, cipher, tag, plain, Aad(header, counter, isLast)); }
            catch (AuthenticationTagMismatchException) { throw new CryptographicException("wrong password, or the file was changed"); }
            pending = plain;
            expected++;
            if (isLast) break;
        }
        if (pending is null) throw new CryptographicException("file is truncated");
        await output.WriteAsync(pending, ct);
    }

    // ------------------------------------------------------------------ AES-256-CBC + HMAC-SHA-512
    /// <summary>Encrypts with AES-256-CBC and HMAC-SHA-512.</summary>
    /// <remarks>How it works: Encrypt-then-MAC over header, IV and ciphertext. Purpose: Alternative mode for interoperability.</remarks>
    private static async Task EncryptCbcAsync(Stream input, Stream output, byte[] header, byte[] keys, CancellationToken ct)
    {
        var iv = RandomNumberGenerator.GetBytes(16);
        using var data = new MemoryStream();
        await input.CopyToAsync(data, ct);
        using var aes = Aes.Create();
        aes.Key = keys[..32];
        var cipher = aes.EncryptCbc(data.GetBuffer().AsSpan(0, (int)data.Length), iv, PaddingMode.PKCS7);
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA512, keys.AsSpan(32, 32));
        mac.AppendData(header);
        mac.AppendData(iv);
        mac.AppendData(cipher);
        await output.WriteAsync(iv, ct);
        await output.WriteAsync(cipher, ct);
        await output.WriteAsync(mac.GetHashAndReset(), ct);
    }

    /// <summary>Decrypts AES-256-CBC with HMAC-SHA-512.</summary>
    /// <remarks>How it works: Verifies the MAC in constant time before decrypting. Purpose: Alternative mode.</remarks>
    private static async Task DecryptCbcAsync(Stream input, Stream output, byte[] header, byte[] keys, CancellationToken ct)
    {
        using var rest = new MemoryStream();
        await input.CopyToAsync(rest, ct);
        var body = rest.ToArray();
        if (body.Length < 16 + 16 + 64) throw new CryptographicException("file is truncated");
        var iv = body.AsSpan(0, 16);
        var cipher = body.AsSpan(16, body.Length - 16 - 64);
        var tag = body.AsSpan(body.Length - 64);
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA512, keys.AsSpan(32, 32));
        mac.AppendData(header);
        mac.AppendData(iv);
        mac.AppendData(cipher);
        if (!CryptographicOperations.FixedTimeEquals(mac.GetHashAndReset(), tag)) throw new CryptographicException("wrong password, or the file was changed");
        using var aes = Aes.Create();
        aes.Key = keys[..32];
        await output.WriteAsync(aes.DecryptCbc(cipher, iv, PaddingMode.PKCS7), ct);
    }
}
