using System.Collections.Concurrent;
using System.Formats.Tar;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Services;
using ICSharpCode.SharpZipLib.BZip2;

namespace BlackchamberX.Infrastructure.Workspace;

public enum MediaModelKind { SpeechToText = 0, TextToSpeech = 1, Image = 2 }

/// <summary>A model the Studio can download and verify itself. Every entry is pinned by SHA-256.</summary>
public sealed record MediaModelEntry(
    string Id,
    MediaModelKind Kind,
    string Name,
    string Description,
    string Language,
    string Url,
    string FileName,
    string Sha256,
    long SizeBytes,
    bool IsArchive = false);

public sealed record InstalledMediaModel(string Id, MediaModelKind Kind, string Name, string Language, string Directory, string MainFile, long SizeBytes, string Sha256, string Source, DateTime InstalledUtc, bool Encrypted = false);

public sealed record InstallProgress(string Id, string State, long BytesDone, long BytesTotal, string? Error, DateTime StartedUtc)
{
    public int Percent => BytesTotal <= 0 ? 0 : (int)Math.Min(100, BytesDone * 100 / BytesTotal);
}

/// <summary>
/// Built-in catalogue of offline media models. Only models without usage restrictions are listed:
/// Whisper weights (MIT) and a Piper voice trained on public-domain data. Image models with
/// restrictive licences (Stable Diffusion's OpenRAIL-M, SD-Turbo) are deliberately not offered:
/// train your own in the Studio or import one whose licence you accept. Hashes are the publishers'
/// LFS / release SHA-256 digests, so a tampered or swapped download is refused.
/// </summary>
public static class MediaModelCatalog
{
    private const string Whisper = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";
    private const string Piper = "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/";

    public static readonly IReadOnlyList<MediaModelEntry> All = new List<MediaModelEntry>
    {
        new("whisper-tiny-en", MediaModelKind.SpeechToText, "Whisper tiny (English)", "Fastest. Good for clear English speech.", "en",
            Whisper + "ggml-tiny.en.bin", "ggml-tiny.en.bin", "921e4cf8686fdd993dcd081a5da5b6c365bfde1162e72b08d75ac75289920b1f", 77704715),
        new("whisper-base-en", MediaModelKind.SpeechToText, "Whisper base (English)", "Better accuracy, still quick on CPU.", "en",
            Whisper + "ggml-base.en.bin", "ggml-base.en.bin", "a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002", 147964211),
        new("whisper-base", MediaModelKind.SpeechToText, "Whisper base (multilingual)", "99 languages including Hindi; detects the language.", "multi",
            Whisper + "ggml-base.bin", "ggml-base.bin", "60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe", 147951465),
        new("whisper-small", MediaModelKind.SpeechToText, "Whisper small (multilingual)", "Most accurate here; slower on CPU.", "multi",
            Whisper + "ggml-small.bin", "ggml-small.bin", "1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b", 487601967),
        new("piper-en-us-ljspeech-medium", MediaModelKind.TextToSpeech, "Piper LJSpeech (US English, female)", "Neural voice trained on the public-domain LJ Speech dataset.", "en",
            Piper + "vits-piper-en_US-ljspeech-medium.tar.bz2", "vits-piper-en_US-ljspeech-medium.tar.bz2", "3dfb4b759d8be032a4903a9538d128b0fda2a06ab1de6cbc2d93a97e2dd83dba", 67169893, true),
    };

    /// <summary>Finds a catalogue entry.</summary>
    /// <remarks>How it works: Case-insensitive id lookup. Purpose: Installs.</remarks>
    public static MediaModelEntry? Find(string id) => All.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Downloads, imports, verifies and lists media models under {data}/models/media/{id}. Each install
/// writes a manifest whose HMAC is bound to the studio master key, so a model folder swapped on disk
/// is ignored. Downloads are admin-only, audited, restricted to the catalogue's hosts and checked
/// against the pinned SHA-256 before anything is kept.
/// </summary>
public sealed class MediaModelManager
{
    private const string ManifestName = "clms-model.json";
    private readonly string _root;
    private readonly MediaOptions _options;
    private readonly IHttpClientFactory _http;
    private readonly IAuditSink _audit;
    private readonly byte[] _macKey;
    private readonly ConcurrentDictionary<string, InstallProgress> _jobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _cancels = new(StringComparer.OrdinalIgnoreCase);

    private readonly byte[] _fileKey;
    private readonly ICryptoProvider _crypto;
    private readonly ConcurrentDictionary<string, Lazy<Task<string>>> _plain = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates the media model manager.</summary>
    /// <remarks>How it works: Stores its dependencies (paths, options, http, audit, keys, crypto). Purpose: Created by dependency injection or by its owner.</remarks>
    public MediaModelManager(StudioPaths paths, MediaOptions options, IHttpClientFactory http, IAuditSink audit, StudioKeyRing keys, ICryptoProvider? crypto = null)
    {
        _root = Path.GetFullPath(string.IsNullOrWhiteSpace(options.ModelDirectory) ? Path.Combine(paths.DataDirectory, "models", "media") : options.ModelDirectory);
        Directory.CreateDirectory(_root);
        _options = options;
        _http = http;
        _audit = audit;
        _macKey = keys.DeriveKey("media-model-manifest");
        _fileKey = keys.DeriveKey("media-model-files");
        _crypto = crypto ?? new AesGcmStreamingCrypto();
    }

    public string Root => _root;

    private sealed class Manifest
    {
        public string Id { get; set; } = "";
        public MediaModelKind Kind { get; set; }
        public string Name { get; set; } = "";
        public string Language { get; set; } = "";
        public string MainFile { get; set; } = "";
        public long SizeBytes { get; set; }
        public string Sha256 { get; set; } = "";
        public string Source { get; set; } = "";
        public DateTime InstalledUtc { get; set; }
        public bool Encrypted { get; set; }
        public string Mac { get; set; } = "";
    }

    /// <summary>Signs a media model manifest.</summary>
    /// <remarks>How it works: HMAC-SHA-256 over its fields. Purpose: Tampered manifests are ignored.</remarks>
    private string Mac(Manifest m)
        => Convert.ToHexString(HMACSHA256.HashData(_macKey, Encoding.UTF8.GetBytes($"{m.Id}|{m.Kind}|{m.MainFile}|{m.SizeBytes}|{m.Sha256}|{m.Source}" + (m.Encrypted ? "|enc" : ""))));

    /// <summary>Lists installed media models.</summary>
    /// <remarks>How it works: Reads manifests, checks signatures and files. Purpose: Media models screen.</remarks>
    public IReadOnlyList<InstalledMediaModel> Installed()
    {
        var list = new List<InstalledMediaModel>();
        foreach (var dir in Directory.EnumerateDirectories(_root))
        {
            var mf = Path.Combine(dir, ManifestName);
            if (!File.Exists(mf)) continue;
            try
            {
                var m = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(mf));
                if (m is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Mac(m)), Encoding.ASCII.GetBytes(m.Mac))) continue;
                var main = Path.GetFullPath(Path.Combine(dir, m.MainFile));
                if (!main.StartsWith(dir, StringComparison.Ordinal)) continue;
                if (m.Encrypted)
                {
                    if (!File.Exists(main + ".enc")) continue;      // the AES-GCM tags catch any change when it is decrypted
                }
                else
                {
                    if (!File.Exists(main)) continue;
                    if (m.SizeBytes > 0 && new FileInfo(main).Length != m.SizeBytes && !m.Source.StartsWith("archive")) continue;   // swapped or truncated file
                }
                list.Add(new InstalledMediaModel(m.Id, m.Kind, m.Name, m.Language, dir, main, m.SizeBytes, m.Sha256, m.Source, m.InstalledUtc, m.Encrypted));
            }
            catch (JsonException) { }
            catch (IOException) { }
        }
        return list.OrderBy(m => m.Kind).ThenBy(m => m.Name).ToList();
    }

    /// <summary>The model to use for a kind: the requested id, then the configured default, then the first installed.</summary>
    public InstalledMediaModel? Resolve(MediaModelKind kind, string? requestedId = null)
    {
        var installed = Installed().Where(m => m.Kind == kind).ToList();
        if (installed.Count == 0) return null;
        var preferred = requestedId ?? kind switch
        {
            MediaModelKind.SpeechToText => _options.DefaultSpeechToTextModel,
            MediaModelKind.TextToSpeech => _options.DefaultVoice,
            _ => _options.DefaultImageModel
        };
        return installed.FirstOrDefault(m => m.Id.Equals(preferred, StringComparison.OrdinalIgnoreCase))
               ?? (requestedId is null ? installed[0] : null);
    }

    /// <summary>Lists install jobs.</summary>
    /// <remarks>How it works: Newest first. Purpose: Progress display.</remarks>
    public IReadOnlyCollection<InstallProgress> Jobs() => _jobs.Values.OrderByDescending(j => j.StartedUtc).ToList();

    /// <summary>Starts installing a catalogue model.</summary>
    /// <remarks>How it works: Admins only; checks the download switch and hosts, then downloads in the background. Purpose: One-click installs.</remarks>
    public InstallProgress StartInstall(StudioPrincipal p, string id)
    {
        if (!p.IsPrivileged) throw StudioException.Forbidden("only an administrator can install models");
        if (!_options.ModelDownloadsEnabled) throw StudioException.Forbidden("model downloads are disabled (Studio:Media:ModelDownloadsEnabled). Import the model file instead.");
        var entry = MediaModelCatalog.Find(id) ?? throw StudioException.NotFound($"no catalogue model '{id}'");
        if (!Uri.TryCreate(entry.Url, UriKind.Absolute, out var uri) || uri.Scheme != "https"
            || !_options.ModelDownloadHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            throw StudioException.Forbidden($"download host {uri?.Host} is not in Studio:Media:ModelDownloadHosts");
        if (Installed().Any(m => m.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase)))
            return new InstallProgress(entry.Id, "installed", entry.SizeBytes, entry.SizeBytes, null, DateTime.UtcNow);
        if (_jobs.TryGetValue(entry.Id, out var running) && running.State is "queued" or "downloading" or "verifying" or "extracting") return running;

        var job = new InstallProgress(entry.Id, "queued", 0, entry.SizeBytes, null, DateTime.UtcNow);
        _jobs[entry.Id] = job;
        var cts = new CancellationTokenSource();
        _cancels[entry.Id] = cts;
        var actor = p.AccountId;
        var org = p.OrganizationId;
        _ = Task.Run(async () =>
        {
            try
            {
                await DownloadAsync(entry, cts.Token);
                await _audit.WriteAsync("MediaModels", "Installed", "Success", $"model={entry.Id} sha256={entry.Sha256}", actor, organizationId: org);
            }
            catch (Exception ex)
            {
                var msg = ex is OperationCanceledException ? "cancelled" : ex.Message;
                _jobs[entry.Id] = _jobs[entry.Id] with { State = "failed", Error = msg };
                await _audit.WriteAsync("MediaModels", "InstallFailed", "Failure", $"model={entry.Id} error={msg}", actor, organizationId: org);
            }
            finally { _cancels.TryRemove(entry.Id, out _); cts.Dispose(); }
        });
        return job;
    }

    /// <summary>Cancels an install.</summary>
    /// <remarks>How it works: Cancels its token. Purpose: Stop a download.</remarks>
    public void Cancel(string id)
    {
        if (_cancels.TryGetValue(id, out var cts)) cts.Cancel();
    }

    /// <summary>Downloads and installs a model.</summary>
    /// <remarks>How it works: Downloads to staging, checks the pinned SHA-256, then finalises. Purpose: Verified downloads.</remarks>
    private async Task DownloadAsync(MediaModelEntry entry, CancellationToken ct)
    {
        var staging = Path.Combine(_root, ".staging-" + entry.Id + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(staging);
        try
        {
            var file = Path.Combine(staging, entry.FileName);
            using var client = _http.CreateClient("media-models");
            using (var resp = await client.GetAsync(entry.Url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? entry.SizeBytes;
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(file);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buf = new byte[1 << 20];
                long done = 0;
                var lastReport = DateTime.MinValue;
                int n;
                _jobs[entry.Id] = _jobs[entry.Id] with { State = "downloading", BytesTotal = total };
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    sha.AppendData(buf, 0, n);
                    done += n;
                    if (done > entry.SizeBytes + (64L << 20)) throw new InvalidDataException("download is larger than the catalogue says");
                    if (DateTime.UtcNow - lastReport > TimeSpan.FromMilliseconds(500))
                    {
                        _jobs[entry.Id] = _jobs[entry.Id] with { BytesDone = done };
                        lastReport = DateTime.UtcNow;
                    }
                }
                _jobs[entry.Id] = _jobs[entry.Id] with { State = "verifying", BytesDone = done };
                var hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                if (!hash.Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"SHA-256 mismatch: expected {entry.Sha256}, got {hash}. The file was discarded.");
            }
            await FinalizeAsync(entry.Id, entry.Kind, entry.Name, entry.Language, staging, file, entry.Sha256, "catalogue:" + entry.Url, entry.IsArchive, ct);
            _jobs[entry.Id] = _jobs[entry.Id] with { State = "installed", BytesDone = _jobs[entry.Id].BytesTotal };
        }
        finally
        {
            if (Directory.Exists(staging)) try { Directory.Delete(staging, true); } catch (IOException) { }
        }
    }

    /// <summary>Air-gapped install: an administrator uploads a ggml .bin, a .gguf/.safetensors, or a Piper voice .tar.bz2.</summary>
    public async Task<InstalledMediaModel> ImportAsync(StudioPrincipal p, MediaModelKind kind, string fileName, Stream content, string? name, CancellationToken ct = default)
    {
        if (!p.IsPrivileged) throw StudioException.Forbidden("only an administrator can import models");
        var safeName = Path.GetFileName(fileName);
        var lower = safeName.ToLowerInvariant();
        var ok = kind switch
        {
            MediaModelKind.SpeechToText => lower.EndsWith(".bin"),
            MediaModelKind.TextToSpeech => lower.EndsWith(".tar.bz2"),
            _ => lower.EndsWith(".gguf") || lower.EndsWith(".safetensors") || lower.EndsWith(".ckpt")
        };
        if (!ok) throw StudioException.BadRequest(kind switch
        {
            MediaModelKind.SpeechToText => "speech-to-text models must be whisper.cpp ggml .bin files",
            MediaModelKind.TextToSpeech => "voices must be sherpa-onnx Piper .tar.bz2 archives",
            _ => "image models must be .gguf, .safetensors or .ckpt"
        });
        var id = "import-" + ProjectService.Slugify(Path.GetFileNameWithoutExtension(lower.Replace(".tar.bz2", "")));
        var staging = Path.Combine(_root, ".staging-" + id + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(staging);
        try
        {
            var file = Path.Combine(staging, safeName);
            string hash;
            await using (var dst = File.Create(file))
            {
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buf = new byte[1 << 20];
                int n;
                while ((n = await content.ReadAsync(buf, ct)) > 0) { await dst.WriteAsync(buf.AsMemory(0, n), ct); sha.AppendData(buf, 0, n); }
                hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            }
            if (kind == MediaModelKind.SpeechToText && !await LooksLikeGgmlAsync(file, ct)) throw StudioException.BadRequest("file is not a ggml whisper model");
            if (kind == MediaModelKind.Image && lower.EndsWith(".gguf") && !await HasMagicAsync(file, "GGUF"u8.ToArray(), ct)) throw StudioException.BadRequest("file is not a GGUF model");
            var catalogue = MediaModelCatalog.All.FirstOrDefault(e => e.Sha256 == hash);
            if (catalogue is not null) id = catalogue.Id;          // a known model imported offline keeps its catalogue id
            var display = !string.IsNullOrWhiteSpace(name) ? name.Trim() : catalogue?.Name ?? safeName;
            var lang = catalogue?.Language ?? "";
            var installed = await FinalizeAsync(id, kind, display, lang, staging, file, hash, "import:" + safeName, kind == MediaModelKind.TextToSpeech, ct);
            await _audit.WriteAsync("MediaModels", "Imported", "Success", $"model={id} sha256={hash}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
            return installed;
        }
        finally
        {
            if (Directory.Exists(staging)) try { Directory.Delete(staging, true); } catch (IOException) { }
        }
    }

    /// <summary>Removes a media model.</summary>
    /// <remarks>How it works: Admins only; releases engines and deletes files; audited. Purpose: Clean-up.</remarks>
    public async Task DeleteAsync(StudioPrincipal p, string id, CancellationToken ct = default)
    {
        if (!p.IsPrivileged) throw StudioException.Forbidden("only an administrator can remove models");
        var m = Installed().FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? throw StudioException.NotFound("model not installed");
        await ReleasePlainAsync(m);
        Directory.Delete(m.Directory, true);
        _jobs.TryRemove(id, out _);
        await _audit.WriteAsync("MediaModels", "Removed", "Success", $"model={id}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
    }

    /// <summary>Finishes an install.</summary>
    /// <remarks>How it works: Extracts archives, encrypts every file to .enc, writes the signed manifest. Purpose: Models are encrypted at rest.</remarks>
    private async Task<InstalledMediaModel> FinalizeAsync(string id, MediaModelKind kind, string name, string language, string staging, string file, string sha256, string source, bool archive, CancellationToken ct)
    {
        var target = Path.Combine(_root, id);
        var work = Path.Combine(staging, "out");
        Directory.CreateDirectory(work);
        string mainRel;
        long size;
        if (archive)
        {
            if (_jobs.ContainsKey(id)) _jobs[id] = _jobs[id] with { State = "extracting" };
            await ExtractTarBz2Async(file, work, ct);
            var onnx = Directory.EnumerateFiles(work, "*.onnx", SearchOption.AllDirectories).FirstOrDefault()
                       ?? throw new InvalidDataException("archive has no .onnx voice");
            if (!File.Exists(Path.Combine(Path.GetDirectoryName(onnx)!, "tokens.txt"))) throw new InvalidDataException("archive has no tokens.txt");
            mainRel = Path.GetRelativePath(work, onnx);
            size = new FileInfo(onnx).Length;
            source = "archive " + source;
        }
        else
        {
            var dest = Path.Combine(work, Path.GetFileName(file));
            File.Move(file, dest);
            mainRel = Path.GetFileName(dest);
            size = new FileInfo(dest).Length;
        }
        // every model file is stored AES-256-GCM encrypted; engines get a private plain copy while loaded
        if (_jobs.ContainsKey(id)) _jobs[id] = _jobs[id] with { State = "encrypting" };
        foreach (var f in Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories).ToList())
        {
            await using (var src = File.OpenRead(f))
            await using (var dst = File.Create(f + ".enc"))
                await _crypto.EncryptAsync(src, dst, _fileKey, ct);
            Training.DatasetVault.Shred(f);
        }
        var manifest = new Manifest { Id = id, Kind = kind, Name = name, Language = language, MainFile = mainRel, SizeBytes = size, Sha256 = sha256, Source = source, InstalledUtc = DateTime.UtcNow, Encrypted = true };
        manifest.Mac = Mac(manifest);
        await File.WriteAllTextAsync(Path.Combine(work, ManifestName), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), ct);
        if (Directory.Exists(target))
        {
            if (Installed().FirstOrDefault(x => x.Id == id) is { } old) await ReleasePlainAsync(old);
            Directory.Delete(target, true);
        }
        Directory.Move(work, target);
        return new InstalledMediaModel(id, kind, name, language, target, Path.Combine(target, mainRel), size, sha256, source, manifest.InstalledUtc, true);
    }

    /// <summary>
    /// Path of a usable (plain) main file for the engines. Encrypted models are decrypted once into a
    /// private temp folder (owner-only on Unix) and reused while loaded; removing the model or
    /// <see cref="ReleaseAllPlain"/> at shutdown wipes it.
    /// </summary>
    public Task<string> PlainMainFileAsync(InstalledMediaModel m, CancellationToken ct = default)
    {
        if (!m.Encrypted) return Task.FromResult(m.MainFile);
        var lazy = _plain.GetOrAdd(m.Id, _ => new Lazy<Task<string>>(async () =>
        {
            var dir = Training.DatasetVault.PrivateTempDirectory();
            foreach (var enc in Directory.EnumerateFiles(m.Directory, "*.enc", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(m.Directory, enc)[..^4];
                var dest = Path.Combine(dir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                await using var src = File.OpenRead(enc);
                await using var dst = File.Create(dest);
                await _crypto.DecryptAsync(src, dst, _fileKey, CancellationToken.None);
            }
            return Path.Combine(dir, Path.GetRelativePath(m.Directory, m.MainFile));
        }));
        try { return lazy.Value.WaitAsync(ct); }
        catch { _plain.TryRemove(m.Id, out _); throw; }
    }

    /// <summary>Releases a decrypted model copy.</summary>
    /// <remarks>How it works: Evicts the engine and shreds the plain files. Purpose: No plain weights left.</remarks>
    private async Task ReleasePlainAsync(InstalledMediaModel m)
    {
        if (!_plain.TryRemove(m.Id, out var lazy) || !lazy.IsValueCreated) { MediaEngines.Evict(m.MainFile); return; }
        string plainMain;
        try { plainMain = await lazy.Value; }
        catch (Exception) { return; }
        MediaEngines.Evict(plainMain);
        WipeTempTree(plainMain);
    }

    /// <summary>Wipes every decrypted model copy (call on shutdown).</summary>
    public void ReleaseAllPlain()
    {
        foreach (var id in _plain.Keys.ToList())
            if (_plain.TryRemove(id, out var lazy) && lazy.IsValueCreated && lazy.Value.IsCompletedSuccessfully)
            {
                MediaEngines.Evict(lazy.Value.Result);
                WipeTempTree(lazy.Value.Result);
            }
    }

    /// <summary>Deletes a temporary folder tree.</summary>
    /// <remarks>How it works: Only inside the system temp folder. Purpose: Safe clean-up.</remarks>
    private static void WipeTempTree(string fileInside)
    {
        var tmpRoot = Path.GetFullPath(Path.GetTempPath());
        var dir = Path.GetDirectoryName(fileInside)!;
        while (Path.GetDirectoryName(dir) is { } parent && Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) != tmpRoot.TrimEnd(Path.DirectorySeparatorChar)) dir = parent;
        if (!Path.GetFileName(dir).StartsWith("bcx-")) return;
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) Training.DatasetVault.Shred(f);
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    /// <summary>Extracts a .tar.bz2 with path-traversal, link and size guards.</summary>
    public static async Task ExtractTarBz2Async(string archive, string destination, CancellationToken ct, long maxBytes = 4L << 30)
    {
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        await using var fs = File.OpenRead(archive);
        await using var bz = new BZip2InputStream(fs);
        using var reader = new TarReader(bz);
        long total = 0;
        TarEntry? e;
        while ((e = await reader.GetNextEntryAsync(copyData: false, ct)) is not null)
        {
            if (e.EntryType is TarEntryType.SymbolicLink or TarEntryType.HardLink) continue;
            var path = Path.GetFullPath(Path.Combine(root, e.Name));
            if (!path.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException($"archive entry escapes the model folder: {e.Name}");
            if (e.EntryType == TarEntryType.Directory) { Directory.CreateDirectory(path); continue; }
            if (e.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || e.DataStream is null) continue;
            total += e.Length;
            if (total > maxBytes) throw new InvalidDataException("archive is too large");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var o = File.Create(path);
            await e.DataStream.CopyToAsync(o, ct);
        }
    }

    /// <summary>Checks a file's magic bytes.</summary>
    /// <remarks>How it works: Reads the first bytes and compares. Purpose: Import validation.</remarks>
    private static async Task<bool> HasMagicAsync(string file, byte[] magic, CancellationToken ct)
    {
        var head = new byte[magic.Length];
        await using var f = File.OpenRead(file);
        return await f.ReadAtLeastAsync(head, head.Length, false, ct) == head.Length && head.AsSpan().SequenceEqual(magic);
    }

    /// <summary>Checks for a ggml/whisper model.</summary>
    /// <remarks>How it works: Looks for the ggml magic. Purpose: Import validation.</remarks>
    private static async Task<bool> LooksLikeGgmlAsync(string file, CancellationToken ct)
    {
        // whisper.cpp ggml files start with 0x67676d6c ("ggml" little-endian = "lmgg") or "GGUF"
        var head = new byte[4];
        await using var f = File.OpenRead(file);
        if (await f.ReadAtLeastAsync(head, 4, false, ct) != 4) return false;
        return head.AsSpan().SequenceEqual("lmgg"u8) || head.AsSpan().SequenceEqual("ggml"u8) || head.AsSpan().SequenceEqual("GGUF"u8);
    }
}
