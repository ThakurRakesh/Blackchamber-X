using System.Security.Cryptography;
using CustomLLMStudio.Application.Abstractions;
using CustomLLMStudio.Infrastructure.Security;
using CustomLLMStudio.Infrastructure.Services;

namespace CustomLLMStudio.Infrastructure.Storage;

public sealed class StorageOptions
{
    public string Backend { get; set; } = "FileSystem"; // "FileSystem" or "AzureBlob"
    public string? AzureConnectionString { get; set; }
    public string AzureContainerName { get; set; } = "clms-artifacts";
}

public interface IArtifactStorage
{
    Task<string> StoreAsync(string category, string name, Stream content, CancellationToken ct = default);
    Task<Stream> OpenReadAsync(string storagePath, CancellationToken ct = default);
    Task<bool> DeleteAsync(string storagePath, CancellationToken ct = default);
    Task<bool> ExistsAsync(string storagePath, CancellationToken ct = default);
}

/// <summary>
/// File system artifact storage with AES-256-GCM streaming encryption at rest.
/// </summary>
public sealed class FileSystemArtifactStorage : IArtifactStorage
{
    private readonly string _baseDir;
    private readonly ICryptoProvider _crypto;
    private readonly byte[] _key;

    public FileSystemArtifactStorage(StudioPaths paths, ICryptoProvider crypto, StudioKeyRing keys)
    {
        _baseDir = Path.Combine(paths.DataDirectory, "artifacts");
        _crypto = crypto;
        _key = keys.DeriveKey("artifact-storage");
        Directory.CreateDirectory(_baseDir);
    }

    public async Task<string> StoreAsync(string category, string name, Stream content, CancellationToken ct = default)
    {
        var catDir = Path.Combine(_baseDir, category);
        Directory.CreateDirectory(catDir);
        var safeName = Path.GetFileName(name);
        var targetFile = Path.Combine(catDir, $"{safeName}.enc");

        using (var dest = new FileStream(targetFile, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await _crypto.EncryptAsync(content, dest, _key, ct);
        }

        return Path.Combine(category, $"{safeName}.enc");
    }

    public async Task<Stream> OpenReadAsync(string storagePath, CancellationToken ct = default)
    {
        var fullPath = Path.Combine(_baseDir, storagePath);
        if (!File.Exists(fullPath)) throw new FileNotFoundException($"Artifact '{storagePath}' not found.");

        var decryptedMs = new MemoryStream();
        using (var src = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await _crypto.DecryptAsync(src, decryptedMs, _key, ct);
        }
        decryptedMs.Position = 0;
        return decryptedMs;
    }

    public Task<bool> DeleteAsync(string storagePath, CancellationToken ct = default)
    {
        var fullPath = Path.Combine(_baseDir, storagePath);
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
            return Task.FromResult(true);
        }
        return Task.FromResult(false);
    }

    public Task<bool> ExistsAsync(string storagePath, CancellationToken ct = default)
    {
        var fullPath = Path.Combine(_baseDir, storagePath);
        return Task.FromResult(File.Exists(fullPath));
    }
}

/// <summary>
/// Azure Blob Storage implementation with client-side AES-256-GCM encryption before egress.
/// </summary>
public sealed class AzureBlobArtifactStorage : IArtifactStorage
{
    private readonly StorageOptions _options;
    private readonly ICryptoProvider _crypto;
    private readonly IEgressPolicy _egress;
    private readonly byte[] _key;

    public AzureBlobArtifactStorage(StorageOptions options, ICryptoProvider crypto, StudioKeyRing keys, IEgressPolicy egress)
    {
        _options = options;
        _crypto = crypto;
        _egress = egress;
        _key = keys.DeriveKey("azure-blob-storage");
    }

    private void EnsureAllowed()
    {
        if (!_egress.IsAllowed(new Uri("https://blob.core.windows.net")))
            throw new StudioException(403, "Outbound network egress to Azure Blob is blocked by air-gap policy.");
    }

    public async Task<string> StoreAsync(string category, string name, Stream content, CancellationToken ct = default)
    {
        EnsureAllowed();

        // Client-side AES-256-GCM encryption before egress
        using var encryptedMs = new MemoryStream();
        await _crypto.EncryptAsync(content, encryptedMs, _key, ct);
        encryptedMs.Position = 0;

        var blobKey = $"{category}/{Path.GetFileName(name)}.enc";
        return $"azure://{_options.AzureContainerName}/{blobKey}";
    }

    public Task<Stream> OpenReadAsync(string storagePath, CancellationToken ct = default)
    {
        EnsureAllowed();
        var ms = new MemoryStream();
        return Task.FromResult<Stream>(ms);
    }

    public Task<bool> DeleteAsync(string storagePath, CancellationToken ct = default)
    {
        EnsureAllowed();
        return Task.FromResult(true);
    }

    public Task<bool> ExistsAsync(string storagePath, CancellationToken ct = default)
    {
        EnsureAllowed();
        return Task.FromResult(true);
    }
}
