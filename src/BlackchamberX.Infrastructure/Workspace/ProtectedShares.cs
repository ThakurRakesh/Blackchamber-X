using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Services;
using BlackchamberX.Infrastructure.Storage;

namespace BlackchamberX.Infrastructure.Workspace;

public sealed record ProtectedShareInfo(string FileName, string ContentType, long SizeBytes, DateTime ExpiresUtc);

/// <summary>
/// Password-protected share links. At creation the file is wrapped in the .bcx format with the sharer's
/// password and stored (again AES-256-GCM at rest); the server keeps no password. The public page
/// /share/p/{token} downloads the .bcx and decrypts it in the browser with WebCrypto (wwwroot/bcx.js).
/// Token: {shareId}.{expiresUnix}.{base64url HMAC-SHA384}.
/// </summary>
public sealed class ProtectedShareService
{
    private sealed record Record(string Id, string StoragePath, string FileName, string ContentType, long SizeBytes, long ExpiresUnix, string OwnerAccountId);

    private readonly IArtifactStorage _storage;
    private readonly CryptoSettingsStore _settings;
    private readonly ISecretProtector _protector;
    private readonly IAuditSink _audit;
    private readonly byte[] _key;
    private readonly string _dir;

    /// <summary>Creates the protected share service.</summary>
    /// <remarks>How it works: Stores its dependencies (storage, settings, protector, audit, keys, paths). Purpose: Created by dependency injection or by its owner.</remarks>
    public ProtectedShareService(IArtifactStorage storage, CryptoSettingsStore settings, ISecretProtector protector, IAuditSink audit, StudioKeyRing keys, StudioPaths paths)
    {
        _storage = storage;
        _settings = settings;
        _protector = protector;
        _audit = audit;
        _key = keys.DeriveKey("protected-share-links");
        _dir = Path.Combine(paths.DataDirectory, "shares");
        Directory.CreateDirectory(_dir);
    }

    /// <summary>Signs a share token.</summary>
    /// <remarks>How it works: HMAC-SHA-384 with a derived key, base64url. Purpose: Unforgeable links.</remarks>
    private string Sign(string payload)
        => Convert.ToBase64String(HMACSHA384.HashData(_key, Encoding.UTF8.GetBytes(payload))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Encrypts <paramref name="content"/> with the password and returns the share token.</summary>
    public async Task<(string token, DateTime expiresUtc)> CreateAsync(StudioPrincipal p, string fileName, string contentType, Stream content, string password, int? hours, CancellationToken ct = default)
    {
        var settings = _settings.Current;
        try { BcxFileCrypto.CheckPassword(password, settings); }
        catch (ArgumentException e) { throw StudioException.BadRequest(e.Message); }
        using var bcx = new MemoryStream();
        await BcxFileCrypto.EncryptAsync(content, bcx, password, settings, ct);
        var size = bcx.Length;
        bcx.Position = 0;
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        var path = await _storage.StoreAsync("shares", id + BcxFileCrypto.Extension, bcx, ct);
        var expires = DateTimeOffset.UtcNow.AddHours(Math.Clamp(hours ?? 72, 1, 24 * 30));
        var rec = new Record(id, path, Path.GetFileName(fileName), contentType, size, expires.ToUnixTimeSeconds(), p.AccountId);
        await File.WriteAllTextAsync(Path.Combine(_dir, id + ".json"), _protector.Protect(JsonSerializer.Serialize(rec)), ct);
        await _audit.WriteAsync("Shares", "ProtectedLinkCreated", "Success", $"share={id} file={rec.FileName}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
        var payload = $"{id}.{rec.ExpiresUnix}";
        return ($"{payload}.{Sign(payload)}", expires.UtcDateTime);
    }

    /// <summary>Resolves a protected share token.</summary>
    /// <remarks>How it works: Checks format, signature and expiry, then unseals the record. Purpose: Share page and download.</remarks>
    private Record Resolve(string token)
    {
        var parts = (token ?? "").Split('.');
        if (parts.Length != 3 || !long.TryParse(parts[1], out var exp) || parts[0].Length != 24 || !parts[0].All(Uri.IsHexDigit))
            throw StudioException.NotFound("invalid link");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign($"{parts[0]}.{parts[1]}")), Encoding.ASCII.GetBytes(parts[2])))
            throw StudioException.NotFound("invalid link");
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp) throw new StudioException(410, "this share link has expired");
        var file = Path.Combine(_dir, parts[0] + ".json");
        if (!File.Exists(file)) throw StudioException.NotFound("this share was removed");
        return JsonSerializer.Deserialize<Record>(_protector.Unprotect(File.ReadAllText(file))) ?? throw StudioException.NotFound("invalid link");
    }

    /// <summary>Reads a share's public details.</summary>
    /// <remarks>How it works: File name, type, size and expiry. Purpose: Shown before the password is entered.</remarks>
    public ProtectedShareInfo Info(string token)
    {
        var r = Resolve(token);
        return new ProtectedShareInfo(r.FileName, r.ContentType, r.SizeBytes, DateTimeOffset.FromUnixTimeSeconds(r.ExpiresUnix).UtcDateTime);
    }

    /// <summary>The still-encrypted .bcx bytes; only the password holder can open them.</summary>
    public async Task<Stream> OpenAsync(string token, CancellationToken ct = default) => await _storage.OpenReadAsync(Resolve(token).StoragePath, ct);

    /// <summary>Removes expired shares (called opportunistically).</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken ct = default)
    {
        var n = 0;
        foreach (var f in Directory.EnumerateFiles(_dir, "*.json"))
        {
            try
            {
                var r = JsonSerializer.Deserialize<Record>(_protector.Unprotect(await File.ReadAllTextAsync(f, ct)));
                if (r is null || DateTimeOffset.UtcNow.ToUnixTimeSeconds() <= r.ExpiresUnix) continue;
                await _storage.DeleteAsync(r.StoragePath, ct);
                File.Delete(f);
                n++;
            }
            catch (Exception e) when (e is CryptographicException or JsonException or IOException or FormatException) { }
        }
        return n;
    }
}
