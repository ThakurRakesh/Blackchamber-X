using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Workspace;
using BlackchamberX.Infrastructure.Knowledge;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Services;
using BlackchamberX.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Infrastructure.Workspace;

/// <summary>
/// Configuration under "Studio:Media". The engines run inside the Studio process (whisper.cpp,
/// Piper, stable-diffusion.cpp); the external executables and servers below are optional fallbacks.
/// </summary>
public sealed class MediaOptions
{
    /// <summary>Where installed media models live. Empty = {data}/models/media.</summary>
    public string ModelDirectory { get; set; } = string.Empty;
    /// <summary>Lets administrators install catalogue models from the console. Downloads are SHA-256 pinned.</summary>
    public bool ModelDownloadsEnabled { get; set; } = true;
    public List<string> ModelDownloadHosts { get; set; } = new() { "huggingface.co", "github.com" };
    public string DefaultSpeechToTextModel { get; set; } = string.Empty;
    public string DefaultVoice { get; set; } = string.Empty;
    public string DefaultImageModel { get; set; } = string.Empty;
    /// <summary>Piper neural TTS (VoiceStudio-style voices). Leave the model empty to skip Piper.</summary>
    public string PiperExecutable { get; set; } = "piper";
    public string PiperVoiceModel { get; set; } = string.Empty;
    /// <summary>espeak-ng is the always-available fallback voice.</summary>
    public string EspeakExecutable { get; set; } = "espeak-ng";
    /// <summary>whisper.cpp CLI for real speech-to-text (openwhispr / Cap transcripts).</summary>
    public string WhisperExecutable { get; set; } = "whisper-cli";
    public string WhisperModel { get; set; } = string.Empty;
    public string FfmpegExecutable { get; set; } = "ffmpeg";
    /// <summary>Local Stable Diffusion server with the AUTOMATIC1111 / Forge / SD.Next API (open-higgsfield-style image studio).</summary>
    public string StableDiffusionUrl { get; set; } = "http://127.0.0.1:7860";
    public int ImageTimeoutSeconds { get; set; } = 300;
    public int ShareLinkHours { get; set; } = 72;
    public long MaxRecordingBytes { get; set; } = 60L * 1024 * 1024;   // under the 64 MB Kestrel body limit
}

public sealed record SpeechRequest(string Text, string? Voice = null, double Speed = 1.0, int Speaker = 0);
public sealed record ImageRequest(string Prompt, string? NegativePrompt = null, int Width = 512, int Height = 512, int Steps = 20, double CfgScale = 7, long Seed = -1, string? Model = null);

/// <summary>Stores, lists and streams encrypted media, and issues HMAC-signed expiring share links (Cap-style).</summary>
public sealed class MediaLibrary(WorkspaceDbContext db, IArtifactStorage storage, StudioKeyRing keys, MediaOptions options, IAuditSink audit)
{
    private readonly byte[] _shareKey = keys.DeriveKey("media-share-links");

    /// <summary>Saves a media file encrypted and records it.</summary>
    /// <remarks>How it works: Stores through encrypted storage with a SHA-384 hash; audited. Purpose: Recordings, speech and images.</remarks>
    public async Task<MediaAsset> SaveAsync(StudioPrincipal p, MediaKind kind, string title, string fileName, string contentType,
        byte[] content, string generator, string prompt = "", string transcript = "", double durationSeconds = 0, CancellationToken ct = default)
    {
        var asset = new MediaAsset
        {
            OrganizationId = p.OrganizationId,
            OwnerAccountId = p.AccountId,
            Kind = kind,
            Title = string.IsNullOrWhiteSpace(title) ? fileName : title.Trim(),
            FileName = Path.GetFileName(fileName),
            ContentType = contentType,
            SizeBytes = content.LongLength,
            Sha384 = Convert.ToHexString(SHA384.HashData(content)).ToLowerInvariant(),
            Prompt = prompt,
            Transcript = transcript,
            DurationSeconds = durationSeconds,
            Generator = generator
        };
        using var ms = new MemoryStream(content, writable: false);
        asset.StoragePath = await storage.StoreAsync($"media/{p.OrganizationId}", asset.Id, ms, ct);
        db.MediaAssets.Add(asset);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("Workspace", $"Media{kind}Saved", "Success", $"asset={asset.Id} bytes={asset.SizeBytes} generator={generator}",
            p.AccountId, organizationId: p.OrganizationId, ct: ct);
        return asset;
    }

    /// <summary>Lists media files.</summary>
    /// <remarks>How it works: Organisation and optional kind filter, newest first. Purpose: Media lists.</remarks>
    public Task<List<MediaAsset>> ListAsync(StudioPrincipal p, MediaKind? kind, CancellationToken ct = default)
        => db.MediaAssets.AsNoTracking()
            .Where(m => m.OrganizationId == p.OrganizationId && (kind == null || m.Kind == kind))
            .OrderByDescending(m => m.CreatedUtc).Take(500).ToListAsync(ct);

    /// <summary>Gets one media file.</summary>
    /// <remarks>How it works: Organisation filter or 404. Purpose: Details and downloads.</remarks>
    public async Task<MediaAsset> GetAsync(StudioPrincipal p, string id, CancellationToken ct = default)
        => await db.MediaAssets.FirstOrDefaultAsync(m => m.Id == id && m.OrganizationId == p.OrganizationId, ct)
           ?? throw StudioException.NotFound("media not found");

    /// <summary>Opens a media file's content.</summary>
    /// <remarks>How it works: Decrypting stream from storage. Purpose: Downloads and shares.</remarks>
    public async Task<(MediaAsset Asset, Stream Content)> OpenAsync(MediaAsset asset, CancellationToken ct = default)
        => (asset, await storage.OpenReadAsync(asset.StoragePath, ct));

    /// <summary>Deletes a media file.</summary>
    /// <remarks>How it works: Removes storage and the record; audited. Purpose: Clean-up.</remarks>
    public async Task DeleteAsync(StudioPrincipal p, string id, CancellationToken ct = default)
    {
        var a = await GetAsync(p, id, ct);
        if (a.OwnerAccountId != p.AccountId && !p.IsPrivileged) throw StudioException.Forbidden("only the owner or an administrator can delete media");
        await storage.DeleteAsync(a.StoragePath, ct);
        db.MediaAssets.Remove(a);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("Workspace", "MediaDeleted", "Success", $"asset={id}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
    }

    /// <summary>Token format: {assetId}.{expiresUnix}.{base64url HMAC-SHA384}. Unforgeable without the studio master key.</summary>
    public string CreateShareToken(MediaAsset asset, int? hours = null)
    {
        var expires = DateTimeOffset.UtcNow.AddHours(Math.Clamp(hours ?? options.ShareLinkHours, 1, 24 * 30)).ToUnixTimeSeconds();
        var payload = $"{asset.Id}.{expires}";
        return $"{payload}.{Sign(payload)}";
    }

    /// <summary>Resolves a plain share token.</summary>
    /// <remarks>How it works: Checks the HMAC and expiry, then loads the asset. Purpose: Share links.</remarks>
    public async Task<MediaAsset> ResolveShareTokenAsync(string token, CancellationToken ct = default)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || !long.TryParse(parts[1], out var exp)) throw StudioException.NotFound("invalid link");
        var expected = Sign($"{parts[0]}.{parts[1]}");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parts[2])))
            throw StudioException.NotFound("invalid link");
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp) throw new StudioException(410, "this share link has expired");
        return await db.MediaAssets.AsNoTracking().FirstOrDefaultAsync(m => m.Id == parts[0], ct) ?? throw StudioException.NotFound("media not found");
    }

    /// <summary>Signs a share token.</summary>
    /// <remarks>How it works: HMAC-SHA-384, base64url. Purpose: Unforgeable links.</remarks>
    private string Sign(string payload)
        => Convert.ToBase64String(HMACSHA384.HashData(_shareKey, Encoding.UTF8.GetBytes(payload))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>
/// Offline text-to-speech (VoiceStudio-style): Piper neural voices when a voice model is configured,
/// otherwise espeak-ng. Output is a 16-bit PCM WAV.
/// </summary>
public sealed class SpeechSynthesisService(MediaOptions options, MediaModelManager? models = null)
{
    public const int MaxChars = 5000;

    /// <summary>Speaks text.</summary>
    /// <remarks>How it works: Built-in Piper voice, else configured Piper, else espeak-ng. Purpose: Voice studio.</remarks>
    public async Task<(byte[] Wav, string Engine)> SynthesizeAsync(SpeechRequest req, CancellationToken ct = default)
    {
        var text = (req.Text ?? string.Empty).Trim();
        if (text.Length == 0) throw StudioException.BadRequest("text is required");
        if (text.Length > MaxChars) throw StudioException.BadRequest($"text is limited to {MaxChars} characters");
        var speed = Math.Clamp(req.Speed <= 0 ? 1.0 : req.Speed, 0.5, 2.0);

        // 1) built-in Piper voice running in-process (sherpa-onnx)
        if (models?.Resolve(MediaModelKind.TextToSpeech, string.IsNullOrWhiteSpace(req.Voice) ? null : req.Voice) is { } builtInVoice)
            return (await MediaEngines.SpeakAsync(builtInVoice, text, speed, req.Speaker, ct), "piper:" + builtInVoice.Id);
        if (!string.IsNullOrWhiteSpace(req.Voice) && MediaModelCatalog.Find(req.Voice!) is not null)
            throw new StudioException(409, $"voice '{req.Voice}' is not installed yet. Install it from Media models.");

        var dir = Directory.CreateTempSubdirectory("clms-tts-").FullName;
        try
        {
            var outFile = Path.Combine(dir, "speech.wav");
            var errors = new List<string>();
            var voiceModel = !string.IsNullOrWhiteSpace(req.Voice) && req.Voice!.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase) && File.Exists(req.Voice)
                ? req.Voice : options.PiperVoiceModel;

            if (!string.IsNullOrWhiteSpace(voiceModel) && File.Exists(voiceModel))
            {
                var r = await RunAsync(options.PiperExecutable,
                    ["--model", voiceModel, "--output_file", outFile, "--length_scale", (1.0 / speed).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)],
                    text, ct);
                if (r.Ok && File.Exists(outFile)) return (await File.ReadAllBytesAsync(outFile, ct), "piper");
                errors.Add("piper: " + r.Error);
            }

            var textFile = Path.Combine(dir, "input.txt");
            await File.WriteAllTextAsync(textFile, text, new UTF8Encoding(false), ct);
            var voice = string.IsNullOrWhiteSpace(req.Voice) || req.Voice!.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase) ? "en" : req.Voice!;
            if (voice.Any(c => !(char.IsLetterOrDigit(c) || c is '-' or '+' or '_'))) throw StudioException.BadRequest("invalid voice name");
            var es = await RunAsync(options.EspeakExecutable, ["-v", voice, "-s", ((int)(175 * speed)).ToString(), "-w", outFile, "-f", textFile], null, ct);
            if (es.Ok && File.Exists(outFile)) return (await File.ReadAllBytesAsync(outFile, ct), "espeak-ng");
            errors.Add("espeak-ng: " + es.Error);

            throw new StudioException(503, "no voice is installed. Open Media models and install the LJSpeech voice (one click), or import a voice archive. " + string.Join(" | ", errors));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Runs a local tool with an explicit argument list (no shell) and optional stdin.</summary>
    internal static async Task<(bool Ok, string Error)> RunAsync(string exe, IReadOnlyList<string> args, string? stdin, CancellationToken ct, int timeoutSeconds = 180)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardInput = stdin is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        try
        {
            if (!p.Start()) return (false, "could not start");
        }
        catch (System.ComponentModel.Win32Exception ex) { return (false, $"{exe} not found ({ex.Message})"); }
        var stderr = p.StandardError.ReadToEndAsync(ct);
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        if (stdin is not null)
        {
            await p.StandardInput.WriteAsync(stdin.AsMemory(), ct);
            p.StandardInput.Close();
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try { await p.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch (InvalidOperationException) { }
            if (ct.IsCancellationRequested) throw;
            return (false, "timed out");
        }
        await Task.WhenAll(stderr, stdout);
        var err = stderr.Result.Trim();
        return (p.ExitCode == 0, p.ExitCode == 0 ? string.Empty : $"exit {p.ExitCode}: {(err.Length > 300 ? err[^300..] : err)}");
    }
}

/// <summary>
/// Image studio (open-higgsfield-style) backed by a local Stable Diffusion server speaking the
/// AUTOMATIC1111 txt2img API. The call goes through the egress policy, so in air-gapped mode only
/// a loopback server is reachable.
/// </summary>
public sealed class ImageGenerationService(HttpClient http, MediaOptions options, IEgressPolicy egress, MediaModelManager? models = null)
{
    /// <summary>Finds the built-in image model.</summary>
    /// <remarks>How it works: Resolves an installed image model. Purpose: Image studio.</remarks>
    public InstalledMediaModel? BuiltInModel(string? id = null) => models?.Resolve(MediaModelKind.Image, id);

    /// <summary>Checks image generation is available.</summary>
    /// <remarks>How it works: Built-in model or a reachable local server. Purpose: Image studio status.</remarks>
    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        if (BuiltInModel() is not null) return true;
        if (!Uri.TryCreate(options.StableDiffusionUrl, UriKind.Absolute, out var baseUri) || !egress.IsAllowed(baseUri)) return false;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            using var r = await http.GetAsync(new Uri(baseUri, "/sdapi/v1/sd-models"), cts.Token);
            return r.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return false; }
    }

    /// <summary>Generates images.</summary>
    /// <remarks>How it works: Built-in stable-diffusion.cpp, else a local Stable Diffusion server. Purpose: Image studio.</remarks>
    public async Task<(List<byte[]> Images, long Seed)> GenerateAsync(ImageRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Prompt)) throw StudioException.BadRequest("prompt is required");
        if (req.Prompt.Length > 2000) throw StudioException.BadRequest("prompt is limited to 2000 characters");

        // 1) built-in stable-diffusion.cpp running in-process
        if (BuiltInModel(req.Model) is { } local)
        {
            var (png, usedSeed) = await MediaEngines.GenerateImageAsync(local, req, ct);
            return ([png], usedSeed);
        }

        // 2) optional external AUTOMATIC1111-compatible server
        if (!Uri.TryCreate(options.StableDiffusionUrl, UriKind.Absolute, out var baseUri)) throw new StudioException(503, "Studio:Media:StableDiffusionUrl is not a valid URL");
        if (!egress.IsAllowed(baseUri)) throw StudioException.Forbidden($"egress to {baseUri.Host} is blocked by the air-gap policy");

        static int Snap(int v) => Math.Clamp(v / 64 * 64, 256, 1536);
        var body = new JsonObject
        {
            ["prompt"] = req.Prompt,
            ["negative_prompt"] = req.NegativePrompt ?? "blurry, low quality, watermark, text",
            ["width"] = Snap(req.Width),
            ["height"] = Snap(req.Height),
            ["steps"] = Math.Clamp(req.Steps, 1, 80),
            ["cfg_scale"] = Math.Clamp(req.CfgScale, 1, 20),
            ["seed"] = req.Seed,
            ["batch_size"] = 1
        };
        if (!string.IsNullOrWhiteSpace(req.Model)) body["override_settings"] = new JsonObject { ["sd_model_checkpoint"] = req.Model };

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(10, options.ImageTimeoutSeconds)));
        HttpResponseMessage resp;
        try { resp = await http.PostAsJsonAsync(new Uri(baseUri, "/sdapi/v1/txt2img"), body, cts.Token); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new StudioException(503, "no image model is installed. Import a .gguf / .safetensors model on the Media models screen, or train your own.");
        }
        using (resp)
        {
            if (!resp.IsSuccessStatusCode) throw new StudioException(502, $"image server returned {(int)resp.StatusCode}");
            var json = await resp.Content.ReadFromJsonAsync<JsonObject>(cts.Token) ?? throw new StudioException(502, "empty response from image server");
            var images = (json["images"] as JsonArray ?? []).Select(n => Convert.FromBase64String(n!.GetValue<string>())).ToList();
            if (images.Count == 0) throw new StudioException(502, "image server returned no images");
            long seed = req.Seed;
            if (json["info"]?.GetValue<string>() is { } info)
            {
                try { seed = JsonNode.Parse(info)?["seed"]?.GetValue<long>() ?? seed; } catch (JsonException) { }
            }
            return (images, seed);
        }
    }
}

/// <summary>
/// Real speech-to-text through whisper.cpp (converted to 16 kHz mono WAV with ffmpeg when needed).
/// Returns null when no whisper model is configured so callers can fall back.
/// </summary>
public sealed class WhisperTranscriber(MediaOptions options, MediaModelManager? models = null)
{
    public bool IsConfigured => models?.Resolve(MediaModelKind.SpeechToText) is not null
                                || (!string.IsNullOrWhiteSpace(options.WhisperModel) && File.Exists(options.WhisperModel));

    /// <summary>Transcribes audio if an engine is available.</summary>
    /// <remarks>How it works: Built-in Whisper, else a configured whisper-cli; null when none. Purpose: Recordings and knowledge.</remarks>
    public async Task<AudioTranscriptionResult?> TryTranscribeAsync(byte[] audio, string fileName, CancellationToken ct = default, string? language = null)
    {
        // 1) built-in whisper.cpp running in-process; WAV and MP3 are decoded in .NET
        if (models?.Resolve(MediaModelKind.SpeechToText) is { } model)
        {
            var samples = AudioDecoder.TryDecode16kMono(audio, fileName) ?? await DecodeWithFfmpegAsync(audio, fileName, ct);
            if (samples is null)
                throw StudioException.BadRequest("unsupported audio format. WAV and MP3 work out of the box; other formats (m4a, ogg, video) need ffmpeg on the server.");
            if (samples.Length == 0) return new AudioTranscriptionResult(string.Empty, [], TimeSpan.Zero);
            return await MediaEngines.TranscribeAsync(model, samples, language, ct);
        }

        if (string.IsNullOrWhiteSpace(options.WhisperModel) || !File.Exists(options.WhisperModel)) return null;
        var dir = Directory.CreateTempSubdirectory("clms-stt-").FullName;
        try
        {
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            var input = Path.Combine(dir, "input" + (ext.Length is > 1 and < 8 ? ext : ".bin"));
            await File.WriteAllBytesAsync(input, audio, ct);
            var wav = Path.Combine(dir, "audio16k.wav");
            var conv = await SpeechSynthesisService.RunAsync(options.FfmpegExecutable, ["-y", "-loglevel", "error", "-i", input, "-ar", "16000", "-ac", "1", "-c:a", "pcm_s16le", wav], null, ct, 600);
            if (!conv.Ok)
            {
                if (ext != ".wav") return null;      // whisper.cpp only reads WAV
                wav = input;
            }
            var outBase = Path.Combine(dir, "transcript");
            var r = await SpeechSynthesisService.RunAsync(options.WhisperExecutable, ["-m", options.WhisperModel, "-f", wav, "-osrt", "-of", outBase, "-np"], null, ct, 1800);
            if (!r.Ok || !File.Exists(outBase + ".srt")) return null;
            var segments = ParseSrt(await File.ReadAllTextAsync(outBase + ".srt", ct));
            var full = string.Join("\n", segments.Select(s => $"[{s.Start:hh\\:mm\\:ss} - {s.End:hh\\:mm\\:ss}] {s.Text}"));
            return new AudioTranscriptionResult(full, segments, segments.Count == 0 ? TimeSpan.Zero : segments[^1].End);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Decodes audio with ffmpeg.</summary>
    /// <remarks>How it works: Converts to 16 kHz mono WAV in a temp folder. Purpose: Formats .NET cannot decode.</remarks>
    private async Task<float[]?> DecodeWithFfmpegAsync(byte[] audio, string fileName, CancellationToken ct)
    {
        var dir = Directory.CreateTempSubdirectory("clms-dec-").FullName;
        try
        {
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            var input = Path.Combine(dir, "input" + (ext.Length is > 1 and < 8 ? ext : ".bin"));
            await File.WriteAllBytesAsync(input, audio, ct);
            var wav = Path.Combine(dir, "audio16k.wav");
            var r = await SpeechSynthesisService.RunAsync(options.FfmpegExecutable, ["-y", "-loglevel", "error", "-i", input, "-ar", "16000", "-ac", "1", "-c:a", "pcm_s16le", wav], null, ct, 600);
            return r.Ok && File.Exists(wav) ? WavCodec.Decode(await File.ReadAllBytesAsync(wav, ct))?.Samples : null;
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Parses SRT subtitles.</summary>
    /// <remarks>How it works: Reads timestamps and text into segments. Purpose: whisper-cli output.</remarks>
    public static List<AudioSegment> ParseSrt(string srt)
    {
        var list = new List<AudioSegment>();
        foreach (var block in srt.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var timeLine = Array.FindIndex(lines, l => l.Contains("-->"));
            if (timeLine < 0) continue;
            var parts = lines[timeLine].Split("-->");
            if (parts.Length != 2 || !TryTime(parts[0], out var a) || !TryTime(parts[1], out var b)) continue;
            var text = string.Join(' ', lines.Skip(timeLine + 1)).Trim();
            if (text.Length > 0) list.Add(new AudioSegment(a, b, text));
        }
        return list;

        static bool TryTime(string s, out TimeSpan t)
            => TimeSpan.TryParseExact(s.Trim().Replace(',', '.'), @"hh\:mm\:ss\.fff", System.Globalization.CultureInfo.InvariantCulture, out t);
    }
}
