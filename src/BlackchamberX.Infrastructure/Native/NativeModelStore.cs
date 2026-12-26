using System.Collections.Concurrent;
using System.Security.Cryptography;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Infrastructure.Security;

namespace BlackchamberX.Infrastructure.Native;

/// <summary>
/// Saves and loads native models. Files are always written encrypted at rest with the streaming
/// AES-256-GCM envelope (extension .clmsgpt.enc) under a key derived for model storage; a
/// tampered file fails authentication and is refused. Loaded models are cached by path + mtime.
/// </summary>
public sealed class NativeModelStore
{
    public const string Extension = ".clmsgpt.enc";

    private readonly ICryptoProvider _crypto;
    private readonly byte[] _key;
    private readonly ConcurrentDictionary<string, (DateTime Stamp, GptModel Model)> _cache = new();

    /// <summary>Creates the native model store.</summary>
    /// <remarks>How it works: Stores its dependencies (crypto, keys). Purpose: Created by dependency injection or by its owner.</remarks>
    public NativeModelStore(ICryptoProvider crypto, StudioKeyRing keys)
    {
        _crypto = crypto;
        _key = keys.DeriveKey("native-model-storage");
    }

    /// <summary>Saves a model encrypted with AES-256-GCM.</summary>
    /// <remarks>How it works: Serialises the model and streams it through the crypto provider. Purpose: Models are never stored in plain.</remarks>
    public async Task<string> SaveAsync(GptModel model, string path, CancellationToken ct = default)
    {
        if (!path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) path += Extension;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var plain = new MemoryStream();
        model.Save(plain);
        plain.Position = 0;

        var tmp = path + ".tmp";
        await using (var outFile = File.Create(tmp))
            await _crypto.EncryptAsync(plain, outFile, _key, ct);
        File.Move(tmp, path, overwrite: true);   // atomic replace: never a half-written model
        return path;
    }

    /// <summary>Loads an encrypted model.</summary>
    /// <remarks>How it works: Decrypts the file in memory and deserialises it. Purpose: Running in-house models.</remarks>
    public async Task<GptModel> LoadAsync(string path, CancellationToken ct = default)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException("native model not found", path);
        var stamp = File.GetLastWriteTimeUtc(full);
        if (_cache.TryGetValue(full, out var hit) && hit.Stamp == stamp) return hit.Model;

        using var plain = new MemoryStream();
        await using (var file = File.OpenRead(full))
        {
            try { await _crypto.DecryptAsync(file, plain, _key, ct); }
            catch (CryptographicException ex) { throw new InvalidDataException("model file failed integrity check (tampered or wrong key)", ex); }
        }
        plain.Position = 0;
        var model = GptModel.Load(plain);
        _cache[full] = (stamp, model);
        return model;
    }
}
