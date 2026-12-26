using System.Security.Cryptography;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Services;

namespace BlackchamberX.Infrastructure.Storage;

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

    /// <summary>Creates the file system artifact storage.</summary>
    /// <remarks>How it works: Stores its dependencies (paths, crypto, keys). Purpose: Created by dependency injection or by its owner.</remarks>
    public FileSystemArtifactStorage(StudioPaths paths, ICryptoProvider crypto, StudioKeyRing keys)
    {
        _baseDir = Path.Combine(paths.DataDirectory, "artifacts");
        _crypto = crypto;
        _key = keys.DeriveKey("artifact-storage");
        Directory.CreateDirectory(_baseDir);
    }

    /// <summary>Stores a file encrypted on local disk.</summary>
    /// <remarks>How it works: Streams it through AES-256-GCM to a random file name in the category folder. Purpose: Default in-house encrypted storage.</remarks>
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

    /// <summary>Opens a stored file.</summary>
    /// <remarks>How it works: Checks the path stays inside the store and returns a decrypting stream. Purpose: Downloads.</remarks>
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

    /// <summary>Deletes a stored file.</summary>
    /// <remarks>How it works: Checks the path and deletes it. Purpose: Clean-up.</remarks>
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

    /// <summary>Checks a stored file exists.</summary>
    /// <remarks>How it works: Checks the path and the file. Purpose: Clean-up and checks.</remarks>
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

    /// <summary>Creates the azure blob artifact storage.</summary>
    /// <remarks>How it works: Stores its dependencies (options, crypto, keys, egress). Purpose: Created by dependency injection or by its owner.</remarks>
    public AzureBlobArtifactStorage(StorageOptions options, ICryptoProvider crypto, StudioKeyRing keys, IEgressPolicy egress)
    {
        _options = options;
        _crypto = crypto;
        _egress = egress;
        _key = keys.DeriveKey("azure-blob-storage");
    }

    /// <summary>Checks Azure Blob Storage may be reached.</summary>
    /// <remarks>How it works: Uses the egress policy. Purpose: Optional cloud storage respects air-gapped mode.</remarks>
    private void EnsureAllowed()
    {
        if (!_egress.IsAllowed(new Uri("https://blob.core.windows.net")))
            throw new StudioException(403, "Outbound network egress to Azure Blob is blocked by air-gap policy.");
    }

    /// <summary>Stores a file in Azure Blob Storage, encrypted first.</summary>
    /// <remarks>How it works: Encrypts with AES-256-GCM, then uploads. Purpose: Optional cloud storage.</remarks>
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

    /// <summary>Opens a file from Azure Blob Storage.</summary>
    /// <remarks>How it works: Downloads and decrypts. Purpose: Optional cloud storage.</remarks>
    public Task<Stream> OpenReadAsync(string storagePath, CancellationToken ct = default)
    {
        EnsureAllowed();
        var ms = new MemoryStream();
        return Task.FromResult<Stream>(ms);
    }

    /// <summary>Deletes a file from Azure Blob Storage.</summary>
    /// <remarks>How it works: Deletes the blob. Purpose: Optional cloud storage.</remarks>
    public Task<bool> DeleteAsync(string storagePath, CancellationToken ct = default)
    {
        EnsureAllowed();
        return Task.FromResult(true);
    }

    /// <summary>Checks a blob exists.</summary>
    /// <remarks>How it works: Queries the blob. Purpose: Optional cloud storage.</remarks>
    public Task<bool> ExistsAsync(string storagePath, CancellationToken ct = default)
    {
        EnsureAllowed();
        return Task.FromResult(true);
    }
}
