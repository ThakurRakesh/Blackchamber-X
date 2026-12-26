using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Services;
using BlackchamberX.Infrastructure.Training;

namespace BlackchamberX.Infrastructure.LocalModels;

public sealed class LocalModelOptions
{
    /// <summary>Where GGUF models live. Empty = {data}/models/local.</summary>
    public string Directory { get; set; } = string.Empty;
    public bool DownloadsEnabled { get; set; } = true;
    public List<string> DownloadHosts { get; set; } = new() { "huggingface.co", "hf.co", "cdn-lfs.huggingface.co", "cdn-lfs-us-1.huggingface.co", "cas-bridge.xethub.hf.co" };
    /// <summary>AES-256-GCM at rest; a private plain copy exists only while the model is loaded.</summary>
    public bool EncryptAtRest { get; set; } = true;
    public int DefaultContext { get; set; } = 4096;
    public int Threads { get; set; } = 0;
    public int KeepAliveMinutes { get; set; } = 5;
    public int MaxLoadedModels { get; set; } = 2;
    /// <summary>"Privileged" (default): only administrators chat with raw local models. "Everyone": any signed-in user.</summary>
    public string RawModelAccess { get; set; } = "Privileged";
    public string DefaultPullQuant { get; set; } = "Q4_K_M";
}

/// <summary>Ollama Modelfile-style defaults saved with a model (LM Studio calls these presets).</summary>
public sealed class ModelPreset
{
    public string? System { get; set; }
    public string Template { get; set; } = "auto";
    public Dictionary<string, JsonElement> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Stop { get; set; } = new();
}

public sealed class LocalModelManifest
{
    public string Name { get; set; } = "";
    public string Blob { get; set; } = "";
    public long SizeBytes { get; set; }
    public bool Encrypted { get; set; }
    public string Family { get; set; } = "";
    public long Parameters { get; set; }
    public string Quantization { get; set; } = "";
    public int ContextTrain { get; set; }
    public string Source { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime ModifiedUtc { get; set; }
    public ModelPreset Preset { get; set; } = new();
    public string Mac { get; set; } = "";
    public string ParameterSize => Parameters <= 0 ? "" : Parameters >= 1_000_000_000 ? $"{Parameters / 1e9:0.#}B" : $"{Parameters / 1e6:0.#}M";
}

public sealed record PullProgress(string Id, string Name, string Status, long Completed, long Total, string? Error, DateTime StartedUtc)
{
    public int Percent => Total <= 0 ? 0 : (int)Math.Min(100, Completed * 100 / Total);
}

/// <summary>
/// Ollama / LM Studio style model library for GGUF files: import, pull (Hugging Face "hf.co/user/repo:quant"
/// or a direct https link), list, show, copy, create from a Modelfile, quantize (C++), delete.
/// Blobs are content-addressed (sha256) and AES-256-GCM encrypted at rest; manifests carry an HMAC.
/// </summary>
public sealed partial class LocalModelLibrary
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly LocalModelOptions _o;
    private readonly IHttpClientFactory _http;
    private readonly IAuditSink _audit;
    private readonly ICryptoProvider _crypto;
    private readonly byte[] _fileKey, _macKey;
    private readonly ConcurrentDictionary<string, PullProgress> _jobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _write = new(1, 1);

    public string Root { get; }
    public LocalModelOptions Options => _o;
    private string Blobs => Path.Combine(Root, "blobs");
    private string Manifests => Path.Combine(Root, "manifests");

    /// <summary>Creates the local model library.</summary>
    /// <remarks>How it works: Stores its dependencies (paths, options, http, audit, keys, crypto). Purpose: Created by dependency injection or by its owner.</remarks>
    public LocalModelLibrary(StudioPaths paths, LocalModelOptions options, IHttpClientFactory http, IAuditSink audit, StudioKeyRing keys, ICryptoProvider? crypto = null)
    {
        _o = options;
        Root = Path.GetFullPath(string.IsNullOrWhiteSpace(options.Directory) ? Path.Combine(paths.DataDirectory, "models", "local") : options.Directory);
        System.IO.Directory.CreateDirectory(Blobs);
        System.IO.Directory.CreateDirectory(Manifests);
        _http = http;
        _audit = audit;
        _crypto = crypto ?? new AesGcmStreamingCrypto();
        _fileKey = keys.DeriveKey("local-model-files");
        _macKey = keys.DeriveKey("local-model-manifest");
    }

    /// <summary>Regex for valid model names.</summary>
    /// <remarks>How it works: name or name:tag with a-z, 0-9, dot, underscore and dash. Purpose: Names can never escape the models folder.</remarks>
    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}(:[a-z0-9._-]{1,40})?$")]
    private static partial Regex NameRx();

    /// <summary>Normalises "Smol" → "smol:latest" and rejects anything that could escape the folder.</summary>
    public static string NormalizeName(string name)
    {
        var n = (name ?? "").Trim().ToLowerInvariant();
        if (n.StartsWith("local/")) n = n[6..];
        if (!n.Contains(':')) n += ":latest";
        if (!NameRx().IsMatch(n) || n.Contains("..")) throw StudioException.BadRequest("model name must look like name or name:tag (a-z, 0-9, . _ -)");
        return n;
    }

    /// <summary>Path of a model's manifest file.</summary>
    /// <remarks>How it works: manifests/{name}/{tag}.json. Purpose: Ollama-like layout.</remarks>
    private string ManifestPath(string name)
    {
        var parts = name.Split(':');
        return Path.Combine(Manifests, parts[0], parts[1] + ".json");
    }

    /// <summary>Signs a manifest with HMAC-SHA-256.</summary>
    /// <remarks>How it works: Hashes name, blob, size, encryption flag and source with a key derived from the master key. Purpose: Tampered manifests are ignored.</remarks>
    private string Sign(LocalModelManifest m)
        => Convert.ToHexString(HMACSHA256.HashData(_macKey, Encoding.UTF8.GetBytes($"{m.Name}|{m.Blob}|{m.SizeBytes}|{m.Encrypted}|{m.Source}")));

    /// <summary>Lists installed models.</summary>
    /// <remarks>How it works: Reads every manifest, skips ones with a bad signature or a missing blob. Purpose: Model library listing.</remarks>
    public IReadOnlyList<LocalModelManifest> List()
    {
        var list = new List<LocalModelManifest>();
        foreach (var f in System.IO.Directory.EnumerateFiles(Manifests, "*.json", SearchOption.AllDirectories))
        {
            try
            {
                var m = JsonSerializer.Deserialize<LocalModelManifest>(File.ReadAllText(f), JsonOpts);
                if (m is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(m.Mac), Encoding.ASCII.GetBytes(Sign(m)))) continue; // tampered → hidden
                if (!File.Exists(BlobPath(m))) continue;
                list.Add(m);
            }
            catch (JsonException) { }
            catch (IOException) { }
        }
        return list.OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>Finds a model by name.</summary>
    /// <remarks>How it works: Normalises the name and searches the list. Purpose: Lookups that may miss.</remarks>
    public LocalModelManifest? Find(string name)
    {
        string n;
        try { n = NormalizeName(name); } catch (StudioException) { return null; }
        return List().FirstOrDefault(m => m.Name == n);
    }

    /// <summary>Gets a model by name or throws 404.</summary>
    /// <remarks>How it works: Calls Find. Purpose: Lookups that must succeed.</remarks>
    public LocalModelManifest Get(string name) => Find(name) ?? throw StudioException.NotFound($"local model '{name}' not found");

    /// <summary>Path of a model's blob.</summary>
    /// <remarks>How it works: blobs/sha256-{hash}.gguf(.enc). Purpose: Content-addressed storage.</remarks>
    internal string BlobPath(LocalModelManifest m) => Path.Combine(Blobs, "sha256-" + m.Blob + (m.Encrypted ? ".gguf.enc" : ".gguf"));

    /// <summary>Saves a manifest atomically.</summary>
    /// <remarks>How it works: Updates the time, signs it, writes a temp file and renames it. Purpose: No half-written manifests.</remarks>
    private async Task SaveAsync(LocalModelManifest m)
    {
        m.ModifiedUtc = DateTime.UtcNow;
        m.Mac = Sign(m);
        var path = ManifestPath(m.Name);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(m, JsonOpts));
        File.Move(tmp, path, true);
    }

    /// <summary>Throws 403 unless the caller is an administrator.</summary>
    /// <remarks>How it works: Checks IsPrivileged. Purpose: Library changes are admin-only.</remarks>
    private static void RequireAdmin(StudioPrincipal p)
    {
        if (!p.IsPrivileged) throw StudioException.Forbidden("only an administrator can manage local models");
    }

    // ------------------------------------------------------------------ plain access for the runner
    /// <summary>Decrypts into a private temp file (0700 dir) that the caller must shred when done.</summary>
    public async Task<(string path, bool temporary)> OpenPlainAsync(LocalModelManifest m, CancellationToken ct)
    {
        var blob = BlobPath(m);
        if (!m.Encrypted) return (blob, false);
        var dir = DatasetVault.PrivateTempDirectory();
        var dst = Path.Combine(dir, "model.gguf");
        try
        {
            await using var src = File.OpenRead(blob);
            await using var outp = new FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20);
            await _crypto.DecryptAsync(src, outp, _fileKey, ct);
            return (dst, true);
        }
        catch
        {
            ReleasePlain(dst);
            throw;
        }
    }

    /// <summary>Shreds a temporary plain model file.</summary>
    /// <remarks>How it works: Overwrites and deletes it, then removes the empty folder. Purpose: No plain weights left behind.</remarks>
    public static void ReleasePlain(string path)
    {
        try
        {
            DatasetVault.Shred(path);
            var dir = Path.GetDirectoryName(path);
            if (dir is not null && System.IO.Directory.Exists(dir) && !System.IO.Directory.EnumerateFileSystemEntries(dir).Any()) System.IO.Directory.Delete(dir);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // ------------------------------------------------------------------ add a model
    /// <summary>Validates a plain GGUF file and stores it (encrypted) under <paramref name="name"/>.</summary>
    private async Task<LocalModelManifest> AddFileAsync(string name, string plainFile, string source, ModelPreset? preset, CancellationToken ct)
    {
        name = NormalizeName(name);
        using (var fs = File.OpenRead(plainFile))
        {
            var magic = new byte[4];
            if (await fs.ReadAsync(magic, ct) != 4 || Encoding.ASCII.GetString(magic) != "GGUF") throw StudioException.BadRequest("not a GGUF model file");
        }
        JsonObject? info = null;
        if (BcxNative.IsAvailable)
        {
            try { info = JsonNode.Parse(BcxNative.GgufInfoJson(plainFile)) as JsonObject; }
            catch (InvalidDataException e) { throw StudioException.BadRequest("invalid GGUF file: " + e.Message); }
        }
        string sha;
        await using (var fs = File.OpenRead(plainFile)) sha = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
        var size = new FileInfo(plainFile).Length;

        var m = new LocalModelManifest
        {
            Name = name, Blob = sha, SizeBytes = size, Encrypted = _o.EncryptAtRest, Source = source,
            CreatedUtc = DateTime.UtcNow, Preset = preset ?? new ModelPreset()
        };
        ReadInfo(m, info);
        var blob = BlobPath(m);
        if (!File.Exists(blob))
        {
            var tmp = blob + ".part";
            if (m.Encrypted)
            {
                await using var src = File.OpenRead(plainFile);
                await using var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
                await _crypto.EncryptAsync(src, dst, _fileKey, ct);
            }
            else File.Copy(plainFile, tmp, true);
            File.Move(tmp, blob, true);
        }
        await _write.WaitAsync(ct);
        try { await SaveAsync(m); } finally { _write.Release(); }
        return m;
    }

    /// <summary>Copies GGUF facts into a manifest.</summary>
    /// <remarks>How it works: Reads architecture, parameter count, context length and quantization. Purpose: Library details without reopening the file.</remarks>
    private static void ReadInfo(LocalModelManifest m, JsonObject? info)
    {
        if (info is null) return;
        var meta = info["metadata"] as JsonObject;
        var arch = (string?)meta?["general.architecture"] ?? "";
        m.Family = arch;
        m.Parameters = (long?)info["parameters"] ?? 0;
        m.ContextTrain = meta?[arch + ".context_length"] is JsonValue cv && cv.TryGetValue<long>(out var c) ? (int)c : 0;
        var types = info["tensorTypes"] as JsonObject;
        var ft = meta?["general.file_type"] is JsonValue fv && fv.TryGetValue<long>(out var f) ? f : -1;
        m.Quantization = ft switch
        {
            0 => "F32", 1 => "F16", 2 => "Q4_0", 3 => "Q4_1", 7 => "Q8_0", 8 => "Q5_0", 9 => "Q5_1", 15 => "Q4_K_M", 14 => "Q4_K_S",
            17 => "Q5_K_M", 16 => "Q5_K_S", 18 => "Q6_K", 32 => "BF16",
            _ => types?.OrderByDescending(t => (int?)t.Value ?? 0).Select(t => t.Key).FirstOrDefault() ?? ""
        };
    }

    /// <summary>Imports an uploaded GGUF file.</summary>
    /// <remarks>How it works: Writes the upload to a private temp file, validates, hashes, encrypts and records it, then shreds the temp file. Purpose: Add models without internet access.</remarks>
    public async Task<LocalModelManifest> ImportAsync(StudioPrincipal p, string name, Stream content, string fileName, CancellationToken ct = default)
    {
        RequireAdmin(p);
        var dir = DatasetVault.PrivateTempDirectory();
        var tmp = Path.Combine(dir, "upload.gguf");
        try
        {
            await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20)) await content.CopyToAsync(fs, ct);
            var m = await AddFileAsync(name, tmp, "upload " + Path.GetFileName(fileName), null, ct);
            await _audit.WriteAsync("LocalModels", "Imported", "Success", $"model={m.Name} sha256={m.Blob}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
            return m;
        }
        finally { ReleasePlain(tmp); }
    }

    /// <summary>Adds a GGUF from a path on this server (CLI and tests).</summary>
    public async Task<LocalModelManifest> ImportFileAsync(StudioPrincipal p, string name, string path, CancellationToken ct = default)
    {
        RequireAdmin(p);
        if (!File.Exists(path)) throw StudioException.NotFound("file not found");
        var m = await AddFileAsync(name, Path.GetFullPath(path), "file " + Path.GetFileName(path), null, ct);
        await _audit.WriteAsync("LocalModels", "Imported", "Success", $"model={m.Name}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
        return m;
    }

    // ------------------------------------------------------------------ pull
    /// <summary>Lists download jobs, newest first.</summary>
    /// <remarks>How it works: Reads the in-memory job table. Purpose: Pull progress.</remarks>
    public IReadOnlyCollection<PullProgress> Jobs() => _jobs.Values.OrderByDescending(j => j.StartedUtc).ToList();

    /// <summary>
    /// Pulls "hf.co/{user}/{repo}[:{quant}]" or an https link to a .gguf file. Reports progress through
    /// <paramref name="progress"/> (used for Ollama's streaming /api/pull) and the job list.
    /// </summary>
    public async Task<LocalModelManifest> PullAsync(StudioPrincipal p, string source, string? name, IProgress<PullProgress>? progress = null, CancellationToken ct = default)
    {
        RequireAdmin(p);
        if (!_o.DownloadsEnabled) throw StudioException.Forbidden("downloads are disabled (Studio:LocalModels:DownloadsEnabled). Import the GGUF file instead.");
        var id = Guid.NewGuid().ToString("n")[..12];
        void Report(string status, long done = 0, long total = 0, string? err = null)
        {
            var pr = new PullProgress(id, name ?? source, status, done, total, err, _jobs.TryGetValue(id, out var o) ? o.StartedUtc : DateTime.UtcNow);
            _jobs[id] = pr;
            progress?.Report(pr);
        }
        Report("pulling manifest");
        var dir = DatasetVault.PrivateTempDirectory();
        var tmp = Path.Combine(dir, "pull.gguf");
        try
        {
            var (url, suggested) = await ResolveSourceAsync(source, ct);
            name ??= suggested;
            var client = _http.CreateClient("local-models");
            using var resp = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) throw StudioException.BadRequest($"download failed: HTTP {(int)resp.StatusCode}");
            var finalHost = resp.RequestMessage?.RequestUri?.Host ?? url.Host;
            CheckHost(finalHost);
            var total = resp.Content.Headers.ContentLength ?? 0;
            await using (var src = await resp.Content.ReadAsStreamAsync(ct))
            await using (var dst = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            {
                var buf = new byte[1 << 20];
                long done = 0, lastReport = 0;
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    if (done - lastReport > (8 << 20)) { Report("downloading", done, total); lastReport = done; }
                }
                Report("downloading", done, total == 0 ? done : total);
            }
            Report("verifying sha256 digest");
            Report(_o.EncryptAtRest ? "encrypting (AES-256-GCM)" : "writing manifest");
            var m = await AddFileAsync(name, tmp, url.ToString(), null, ct);
            Report("success", m.SizeBytes, m.SizeBytes);
            await _audit.WriteAsync("LocalModels", "Pulled", "Success", $"model={m.Name} from={url.Host}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
            return m;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Report("error", err: e.Message);
            throw;
        }
        finally { ReleasePlain(tmp); }
    }

    /// <summary>Checks a download host is allowed.</summary>
    /// <remarks>How it works: Matches the host or its parent against DownloadHosts. Purpose: Downloads only from trusted hosts.</remarks>
    private void CheckHost(string host)
    {
        if (!_o.DownloadHosts.Any(h => host.Equals(h, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)))
            throw StudioException.Forbidden($"host '{host}' is not in Studio:LocalModels:DownloadHosts");
    }

    /// <summary>Turns a pull source into a download URL and a name.</summary>
    /// <remarks>How it works: Accepts https .gguf links or hf.co/user/repo:quant and picks the matching file from the Hugging Face API. Purpose: Ollama-style 'pull hf.co/...'.</remarks>
    private async Task<(Uri url, string name)> ResolveSourceAsync(string source, CancellationToken ct)
    {
        source = source.Trim();
        if (source.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && source.Contains(".gguf", StringComparison.OrdinalIgnoreCase))
        {
            var u = new Uri(source);
            CheckHost(u.Host);
            var file = Path.GetFileNameWithoutExtension(u.AbsolutePath).ToLowerInvariant();
            return (u, Slug(file) + ":latest");
        }
        var s = source.Replace("https://huggingface.co/", "hf.co/").Replace("huggingface.co/", "hf.co/");
        if (!s.StartsWith("hf.co/")) throw StudioException.BadRequest("source must be hf.co/{user}/{repo}[:quant] or an https link to a .gguf file");
        var rest = s[6..];
        var quant = _o.DefaultPullQuant;
        var colon = rest.IndexOf(':');
        if (colon > 0) { quant = rest[(colon + 1)..]; rest = rest[..colon]; }
        var parts = rest.Split('/');
        if (parts.Length != 2 || parts.Any(x => x.Length == 0 || x.Contains(".."))) throw StudioException.BadRequest("expected hf.co/{user}/{repo}");
        CheckHost("huggingface.co");
        var client = _http.CreateClient("local-models");
        var api = await client.GetFromJsonAsync<JsonObject>($"https://huggingface.co/api/models/{Uri.EscapeDataString(parts[0])}/{Uri.EscapeDataString(parts[1])}", ct)
                  ?? throw StudioException.NotFound("repository not found");
        var files = (api["siblings"] as JsonArray ?? new JsonArray()).Select(x => (string?)x?["rfilename"] ?? "")
            .Where(f => f.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) && !f.Contains("mmproj", StringComparison.OrdinalIgnoreCase)).ToList();
        var pick = files.FirstOrDefault(f => f.Contains(quant, StringComparison.OrdinalIgnoreCase))
                   ?? files.FirstOrDefault(f => f.Contains("Q4_K_M", StringComparison.OrdinalIgnoreCase))
                   ?? files.FirstOrDefault()
                   ?? throw StudioException.NotFound("no .gguf file in that repository");
        var url = new Uri($"https://huggingface.co/{parts[0]}/{parts[1]}/resolve/main/{string.Join('/', pick.Split('/').Select(Uri.EscapeDataString))}");
        var repo = Slug(parts[1].Replace("-GGUF", "", StringComparison.OrdinalIgnoreCase));
        return (url, $"{repo}:{Slug(quant)}");
    }

    /// <summary>Makes a safe name part from text.</summary>
    /// <remarks>How it works: Lower-cases and replaces other characters with dashes. Purpose: Default model names.</remarks>
    private static string Slug(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s.ToLowerInvariant()) sb.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-');
        var r = sb.ToString().Trim('-', '.');
        return r.Length == 0 ? "model" : r.Length > 60 ? r[..60] : r;
    }

    // ------------------------------------------------------------------ copy / delete / create / preset / quantize
    /// <summary>Copies a model under a new name.</summary>
    /// <remarks>How it works: Writes a second manifest for the same blob. Purpose: Like 'ollama cp'; no extra disk space.</remarks>
    public async Task<LocalModelManifest> CopyAsync(StudioPrincipal p, string from, string to, CancellationToken ct = default)
    {
        RequireAdmin(p);
        var src = Get(from);
        var name = NormalizeName(to);
        if (Find(name) is not null) throw StudioException.Conflict($"'{name}' already exists");
        var copy = JsonSerializer.Deserialize<LocalModelManifest>(JsonSerializer.Serialize(src, JsonOpts), JsonOpts)!;
        copy.Name = name;
        copy.CreatedUtc = DateTime.UtcNow;
        await SaveAsync(copy);
        await _audit.WriteAsync("LocalModels", "Copied", "Success", $"{src.Name} -> {name}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
        return copy;
    }

    /// <summary>Deletes a model.</summary>
    /// <remarks>How it works: Removes the manifest and the blob when no other name uses it. Purpose: Like 'ollama rm'.</remarks>
    public async Task DeleteAsync(StudioPrincipal p, string name, CancellationToken ct = default)
    {
        RequireAdmin(p);
        var m = Get(name);
        File.Delete(ManifestPath(m.Name));
        // drop the blob when no other tag points at it
        if (!List().Any(x => x.Blob == m.Blob)) File.Delete(BlobPath(m));
        await _audit.WriteAsync("LocalModels", "Deleted", "Success", $"model={m.Name}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
    }

    /// <summary>Saves a model's preset.</summary>
    /// <remarks>How it works: Validates the template name and saves the manifest. Purpose: LM Studio-style presets.</remarks>
    public async Task<LocalModelManifest> SetPresetAsync(StudioPrincipal p, string name, ModelPreset preset, CancellationToken ct = default)
    {
        RequireAdmin(p);
        var m = Get(name);
        if (preset.Template is not ("auto" or "jinja" or "chatml" or "llama3" or "mistral" or "phi3" or "gemma" or "plain"))
            throw StudioException.BadRequest("template must be auto, jinja, chatml, llama3, mistral, phi3, gemma or plain");
        m.Preset = preset;
        await SaveAsync(m);
        await _audit.WriteAsync("LocalModels", "PresetSaved", "Success", $"model={m.Name}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
        return m;
    }

    /// <summary>Ollama "create": FROM base, PARAMETER k v, SYSTEM, TEMPLATE (named), STOP.</summary>
    public async Task<LocalModelManifest> CreateAsync(StudioPrincipal p, string name, string modelfile, CancellationToken ct = default)
    {
        RequireAdmin(p);
        var (from, preset) = ParseModelfile(modelfile);
        var baseModel = Get(from ?? throw StudioException.BadRequest("Modelfile needs a FROM line naming an installed model"));
        var target = NormalizeName(name);
        var m = JsonSerializer.Deserialize<LocalModelManifest>(JsonSerializer.Serialize(baseModel, JsonOpts), JsonOpts)!;
        m.Name = target;
        m.CreatedUtc = DateTime.UtcNow;
        m.Source = "modelfile FROM " + baseModel.Name;
        foreach (var kv in baseModel.Preset.Parameters) preset.Parameters.TryAdd(kv.Key, kv.Value);
        preset.System ??= baseModel.Preset.System;
        if (preset.Stop.Count == 0) preset.Stop = baseModel.Preset.Stop;
        m.Preset = preset;
        await SaveAsync(m);
        await _audit.WriteAsync("LocalModels", "Created", "Success", $"model={target} from={baseModel.Name}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
        return m;
    }

    /// <summary>Parses an Ollama Modelfile.</summary>
    /// <remarks>How it works: Reads FROM, SYSTEM, TEMPLATE, PARAMETER (incl. stop) and triple-quoted blocks. Purpose: Like 'ollama create'.</remarks>
    public static (string? from, ModelPreset preset) ParseModelfile(string text)
    {
        var preset = new ModelPreset();
        string? from = null;
        var lines = (text ?? "").Replace("\r", "").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var sp = line.IndexOf(' ');
            var cmd = (sp < 0 ? line : line[..sp]).ToUpperInvariant();
            var arg = sp < 0 ? "" : line[(sp + 1)..].Trim();
            if (arg.StartsWith("\"\"\""))
            {
                var sb = new StringBuilder(arg[3..]);
                while (!sb.ToString().Contains("\"\"\"") && ++i < lines.Length) sb.Append('\n').Append(lines[i]);
                var s = sb.ToString();
                arg = s[..Math.Max(0, s.IndexOf("\"\"\"", StringComparison.Ordinal) is var x and >= 0 ? x : s.Length)];
            }
            switch (cmd)
            {
                case "FROM": from = arg; break;
                case "SYSTEM": preset.System = arg; break;
                case "TEMPLATE": preset.Template = arg.Trim().ToLowerInvariant() is "jinja" or "chatml" or "llama3" or "mistral" or "phi3" or "gemma" or "plain" ? arg.Trim().ToLowerInvariant() : "auto"; break;
                case "PARAMETER":
                    var ps = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    if (ps.Length != 2) break;
                    var key = ps[0].ToLowerInvariant();
                    var val = ps[1].Trim().Trim('"');
                    if (key == "stop") { preset.Stop.Add(val); break; }
                    preset.Parameters[key] = double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)
                        ? JsonSerializer.SerializeToElement(d) : JsonSerializer.SerializeToElement(val);
                    break;
            }
        }
        return (from, preset);
    }

    /// <summary>Writes a model's settings as a Modelfile.</summary>
    /// <remarks>How it works: Prints FROM, TEMPLATE, SYSTEM and PARAMETER lines. Purpose: Like 'ollama show --modelfile'.</remarks>
    public static string ToModelfile(LocalModelManifest m)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Blackchamber-X local model {m.Name}");
        sb.AppendLine($"FROM {m.Name}");
        sb.AppendLine($"TEMPLATE {m.Preset.Template}");
        if (!string.IsNullOrWhiteSpace(m.Preset.System)) sb.AppendLine($"SYSTEM \"\"\"{m.Preset.System}\"\"\"");
        foreach (var kv in m.Preset.Parameters) sb.AppendLine($"PARAMETER {kv.Key} {kv.Value}");
        foreach (var s in m.Preset.Stop) sb.AppendLine($"PARAMETER stop \"{s}\"");
        return sb.ToString();
    }

    /// <summary>Re-encodes the weights with the C++ quantizer (Q8_0, Q4_0 or F16) as a new model.</summary>
    public async Task<LocalModelManifest> QuantizeAsync(StudioPrincipal p, string name, string target, string? newName, CancellationToken ct = default)
    {
        RequireAdmin(p);
        BcxNative.EnsureAvailable();
        var m = Get(name);
        var outName = NormalizeName(newName ?? $"{m.Name.Split(':')[0]}:{target.ToLowerInvariant()}");
        var (plain, temp) = await OpenPlainAsync(m, ct);
        var dir = DatasetVault.PrivateTempDirectory();
        var outFile = Path.Combine(dir, "quantized.gguf");
        try
        {
            await Task.Run(() => BcxNative.Quantize(plain, outFile, target, _o.Threads), ct);
            var q = await AddFileAsync(outName, outFile, $"quantize {m.Name} -> {target.ToUpperInvariant()}", m.Preset, ct);
            await _audit.WriteAsync("LocalModels", "Quantized", "Success", $"{m.Name} -> {q.Name} ({target})", p.AccountId, organizationId: p.OrganizationId, ct: ct);
            return q;
        }
        finally
        {
            if (temp) ReleasePlain(plain);
            ReleasePlain(outFile);
        }
    }

    /// <summary>Installs the tiny demo model so a fresh install can try the playground offline.</summary>
    public async Task<LocalModelManifest> InstallDemoAsync(StudioPrincipal p, CancellationToken ct = default)
    {
        RequireAdmin(p);
        BcxNative.EnsureAvailable();
        var dir = DatasetVault.PrivateTempDirectory();
        var f = Path.Combine(dir, "demo.gguf");
        try
        {
            BcxNative.WriteTinyModel(f);
            return await AddFileAsync("bcx-demo:tiny", f, "built-in demo (random weights)", new ModelPreset { Template = "chatml" }, ct);
        }
        finally { ReleasePlain(f); }
    }
}
