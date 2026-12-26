using BlackchamberX.Application.Abstractions;
using BlackchamberX.Infrastructure.Security;

namespace BlackchamberX.Infrastructure.Training;

/// <summary>
/// Training datasets are stored AES-256-GCM encrypted (streaming envelope, key derived from the
/// master key). A trainer gets a short-lived plain copy in a private temp folder (owner-only on
/// Unix) that is overwritten and deleted as soon as the run ends. Datasets uploaded before
/// encryption was added are still read as they are.
/// </summary>
public sealed class DatasetVault(ICryptoProvider crypto, StudioKeyRing keys)
{
    private readonly byte[] _key = keys.DeriveKey("datasets");

    /// <summary>Checks whether a file is sealed.</summary>
    /// <remarks>How it works: Looks for the encrypted-stream magic header. Purpose: Upgrade old plain datasets.</remarks>
    public static bool IsSealed(string path)
    {
        if (!File.Exists(path)) return false;
        Span<byte> head = stackalloc byte[4];
        using var f = File.OpenRead(path);
        return f.Read(head) == 4 && head.SequenceEqual("CLMS"u8);
    }

    /// <summary>Seals a dataset with AES-256-GCM.</summary>
    /// <remarks>How it works: Streams it through the crypto provider with a dataset key. Purpose: Datasets at rest are encrypted.</remarks>
    public async Task SealAsync(string plainPath, string sealedPath, CancellationToken ct = default)
    {
        await using var src = File.OpenRead(plainPath);
        await using var dst = File.Create(sealedPath);
        await crypto.EncryptAsync(src, dst, _key, ct);
    }

    /// <summary>A plain working copy for training; dispose it to wipe and delete it.</summary>
    public async Task<PlainCopy> OpenPlainAsync(string storedPath, string extension, CancellationToken ct = default)
    {
        if (!IsSealed(storedPath)) return new PlainCopy(storedPath, ownsFile: false);   // legacy plain dataset
        var dir = PrivateTempDirectory();
        var path = Path.Combine(dir, "dataset" + extension);
        await using (var src = File.OpenRead(storedPath))
        await using (var dst = File.Create(path))
            await crypto.DecryptAsync(src, dst, _key, ct);
        return new PlainCopy(path, ownsFile: true);
    }

    /// <summary>Creates a private temporary folder.</summary>
    /// <remarks>How it works: Random name; owner-only permissions on Unix. Purpose: Plain copies are not readable by others.</remarks>
    public static string PrivateTempDirectory()
    {
        var dir = Directory.CreateTempSubdirectory("bcx-").FullName;
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return dir;
    }

    /// <summary>Overwrites a file with zeros before deleting it, so the plain bytes don't linger on disk.</summary>
    public static void Shred(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var len = new FileInfo(path).Length;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write))
            {
                var zeros = new byte[64 * 1024];
                for (long done = 0; done < len; done += zeros.Length) fs.Write(zeros, 0, (int)Math.Min(zeros.Length, len - done));
            }
            File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public sealed class PlainCopy(string path, bool ownsFile) : IAsyncDisposable
    {
        public string Path { get; } = path;

        /// <summary>Removes the plain copy when done.</summary>
        /// <remarks>How it works: Shreds the file and its folder. Purpose: Plain data never lingers.</remarks>
        public ValueTask DisposeAsync()
        {
            if (ownsFile)
            {
                Shred(Path);
                try { Directory.Delete(System.IO.Path.GetDirectoryName(Path)!, true); } catch (IOException) { }
            }
            return ValueTask.CompletedTask;
        }
    }
}
