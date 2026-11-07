using System.Collections.Concurrent;
using System.Formats.Tar;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CustomLLMStudio.Application.Abstractions;
using CustomLLMStudio.Infrastructure.Security;
using CustomLLMStudio.Infrastructure.Services;
using ICSharpCode.SharpZipLib.BZip2;

namespace CustomLLMStudio.Infrastructure.Workspace;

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

public sealed record InstalledMediaModel(string Id, MediaModelKind Kind, string Name, string Language, string Directory, string MainFile, long SizeBytes, string Sha256, string Source, DateTime InstalledUtc);

public sealed record InstallProgress(string Id, string State, long BytesDone, long BytesTotal, string? Error, DateTime StartedUtc)
{
    public int Percent => BytesTotal <= 0 ? 0 : (int)Math.Min(100, BytesDone * 100 / BytesTotal);
}

/// <summary>
/// Built-in catalogue of offline media models. whisper.cpp (ggml) for speech-to-text, Piper voices
/// (sherpa-onnx VITS) for text-to-speech and stable-diffusion.cpp (gguf) for images. Hashes are the
/// publishers' LFS / release SHA-256 digests, so a tampered or swapped download is refused.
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
        new("piper-en-us-amy-low", MediaModelKind.TextToSpeech, "Piper Amy (US English, female)", "Small and fast neural voice.", "en",
            Piper + "vits-piper-en_US-amy-low.tar.bz2", "vits-piper-en_US-amy-low.tar.bz2", "c70f5284a09a7fd4ed203b39b2ff51cac1432b422b852eb647b481dade3cf639", 67095344, true),
        new("piper-en-us-lessac-medium", MediaModelKind.TextToSpeech, "Piper Lessac (US English, male)", "Natural medium-quality voice.", "en",
            Piper + "vits-piper-en_US-lessac-medium.tar.bz2", "vits-piper-en_US-lessac-medium.tar.bz2", "9e3febfacf0abf4270172d2958bcec246032b7e88efc2720840cc80c93de334e", 67230653, true),
        new("piper-hi-in-pratham-medium", MediaModelKind.TextToSpeech, "Piper Pratham (Hindi, male)", "Hindi neural voice.", "hi",
            Piper + "vits-piper-hi_IN-pratham-medium.tar.bz2", "vits-piper-hi_IN-pratham-medium.tar.bz2", "2084d321e1d2752f2b64ed3012ba27751df01a80da46f52920098cdcb7e35648", 67238438, true),
        new("piper-hi-in-priyamvada-medium", MediaModelKind.TextToSpeech, "Piper Priyamvada (Hindi, female)", "Hindi neural voice.", "hi",
            Piper + "vits-piper-hi_IN-priyamvada-medium.tar.bz2", "vits-piper-hi_IN-priyamvada-medium.tar.bz2", "399d91cc97eb288725633261f26b715f9a971e3bf7ec4fa1d7910cd0080d37eb", 67240610, true),
        new("sd15-q4", MediaModelKind.Image, "Stable Diffusion 1.5 (Q4_0)", "General-purpose images, 512 px; runs on CPU.", "en",
            "https://huggingface.co/second-state/stable-diffusion-v1-5-GGUF/resolve/main/stable-diffusion-v1-5-pruned-emaonly-Q4_0.gguf",
            "stable-diffusion-v1-5-pruned-emaonly-Q4_0.gguf", "b8944e9fe0b69b36ae1b5bb0185b3a7b8ef14347fe0fa9af6c64c4829022261f", 1566768416),
        new("sd-turbo-q8", MediaModelKind.Image, "SD-Turbo (Q8_0)", "1-4 step images: much faster on CPU.", "en",
            "https://huggingface.co/Green-Sky/SD-Turbo-GGUF/resolve/main/sd_turbo-f16-q8_0.gguf",
            "sd_turbo-f16-q8_0.gguf", "d50be7655f0a554cf8041c145d88b210bd5f3c545423119dee62ae08cae51580", 2023745376),
    };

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

    public MediaModelManager(StudioPaths paths, MediaOptions options, IHttpClientFactory http, IAuditSink audit, StudioKeyRing keys)
    {
        _root = Path.GetFullPath(string.IsNullOrWhiteSpace(options.ModelDirectory) ? Path.Combine(paths.DataDirectory, "models", "media") : options.ModelDirectory);
        Directory.CreateDirectory(_root);
        _options = options;
        _http = http;
        _audit = audit;
        _macKey = keys.DeriveKey("media-model-manifest");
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
        public string Mac { get; set; } = "";
    }

    private string Mac(Manifest m)
        => Convert.ToHexString(HMACSHA256.HashData(_macKey, Encoding.UTF8.GetBytes($"{m.Id}|{m.Kind}|{m.MainFile}|{m.SizeBytes}|{m.Sha256}|{m.Source}")));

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
                if (!main.StartsWith(dir, StringComparison.Ordinal) || !File.Exists(main)) continue;
                if (m.SizeBytes > 0 && new FileInfo(main).Length != m.SizeBytes && !m.Source.StartsWith("archive")) continue;   // swapped or truncated file
                list.Add(new InstalledMediaModel(m.Id, m.Kind, m.Name, m.Language, dir, main, m.SizeBytes, m.Sha256, m.Source, m.InstalledUtc));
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

    public IReadOnlyCollection<InstallProgress> Jobs() => _jobs.Values.OrderByDescending(j => j.StartedUtc).ToList();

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

    public void Cancel(string id)
    {
        if (_cancels.TryGetValue(id, out var cts)) cts.Cancel();
    }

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

    public async Task DeleteAsync(StudioPrincipal p, string id, CancellationToken ct = default)
    {
        if (!p.IsPrivileged) throw StudioException.Forbidden("only an administrator can remove models");
        var m = Installed().FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? throw StudioException.NotFound("model not installed");
        MediaEngines.Evict(m.MainFile);
        Directory.Delete(m.Directory, true);
        _jobs.TryRemove(id, out _);
        await _audit.WriteAsync("MediaModels", "Removed", "Success", $"model={id}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
    }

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
        var manifest = new Manifest { Id = id, Kind = kind, Name = name, Language = language, MainFile = mainRel, SizeBytes = size, Sha256 = sha256, Source = source, InstalledUtc = DateTime.UtcNow };
        manifest.Mac = Mac(manifest);
        await File.WriteAllTextAsync(Path.Combine(work, ManifestName), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), ct);
        if (Directory.Exists(target)) { MediaEngines.Evict(Path.Combine(target, mainRel)); Directory.Delete(target, true); }
        Directory.Move(work, target);
        return new InstalledMediaModel(id, kind, name, language, target, Path.Combine(target, mainRel), size, sha256, source, manifest.InstalledUtc);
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

    private static async Task<bool> HasMagicAsync(string file, byte[] magic, CancellationToken ct)
    {
        var head = new byte[magic.Length];
        await using var f = File.OpenRead(file);
        return await f.ReadAtLeastAsync(head, head.Length, false, ct) == head.Length && head.AsSpan().SequenceEqual(magic);
    }

    private static async Task<bool> LooksLikeGgmlAsync(string file, CancellationToken ct)
    {
        // whisper.cpp ggml files start with 0x67676d6c ("ggml" little-endian = "lmgg") or "GGUF"
        var head = new byte[4];
        await using var f = File.OpenRead(file);
        if (await f.ReadAtLeastAsync(head, 4, false, ct) != 4) return false;
        return head.AsSpan().SequenceEqual("lmgg"u8) || head.AsSpan().SequenceEqual("ggml"u8) || head.AsSpan().SequenceEqual("GGUF"u8);
    }
}
