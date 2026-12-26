using System.Buffers.Binary;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json.Nodes;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Identity;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Services;
using BlackchamberX.Infrastructure.Workspace;
using ICSharpCode.SharpZipLib.BZip2;

namespace BlackchamberX.Tests;

public class MediaEngineTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("clms-media-test-").FullName;

    /// <summary>Cleans up the test fixture.</summary>
    /// <remarks>How it works: Deletes temporary files. Purpose: Tests leave nothing behind.</remarks>
    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class NullAudit : IAuditSink
    {
        public List<string> Actions { get; } = new();
        /// <summary>Ignores audit events.</summary>
        /// <remarks>How it works: Returns a completed task. Purpose: Unit tests without a database.</remarks>
        public Task WriteAsync(string category, string action, string outcome, string? detail = null, string? accountId = null,
            string? agentId = null, string? organizationId = null, CancellationToken ct = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }

    private sealed class NoHttp : IHttpClientFactory
    {
        /// <summary>Refuses network access.</summary>
        /// <remarks>How it works: Throws for any client. Purpose: Unit tests never touch the network.</remarks>
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("no network in tests");
    }

    /// <summary>Builds a principal of the given account type.</summary>
    /// <remarks>How it works: New Account with that type. Purpose: Permission tests.</remarks>
    private static StudioPrincipal Principal(AccountType type)
        => new(new Account { Email = "t@example.com", AccountType = type, OrganizationId = "org1" }, null);

    /// <summary>Builds a media model manager for tests.</summary>
    /// <remarks>How it works: Temp data folder, test key ring and no network. Purpose: Media model tests.</remarks>
    private MediaModelManager Manager(MediaOptions? o = null, StudioKeyRing? keys = null)
        => new(new StudioPaths { DataDirectory = _dir }, o ?? new MediaOptions(), new NoHttp(), new NullAudit(), keys ?? new StudioKeyRing(new byte[32]));

    /// <summary>Test: Wav round trip and stereo mixdown.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Wav_round_trip_and_stereo_mixdown()
    {
        var tone = Enumerable.Range(0, 1600).Select(i => (float)Math.Sin(i * 2 * Math.PI * 440 / 16000) * 0.5f).ToArray();
        var wav = WavCodec.Decode(WavCodec.Encode16BitMono(tone, 16000))!;
        Assert.Equal(16000, wav.SampleRate);
        Assert.Equal(tone.Length, wav.Samples.Length);
        Assert.All(tone.Zip(wav.Samples), p => Assert.InRange(p.Second - p.First, -0.001f, 0.001f));

        // 2-channel 16-bit: left = +0.5, right = -0.5 → mono 0
        var stereo = WavCodec.Encode16BitMono(new float[4], 8000);
        BinaryPrimitives.WriteInt16LittleEndian(stereo.AsSpan(22), 2);
        for (var i = 0; i < 4; i += 2)
        {
            BinaryPrimitives.WriteInt16LittleEndian(stereo.AsSpan(44 + i * 2), 16384);
            BinaryPrimitives.WriteInt16LittleEndian(stereo.AsSpan(46 + i * 2), -16384);
        }
        var mixed = WavCodec.Decode(stereo)!;
        Assert.Equal(2, mixed.Channels);
        Assert.All(mixed.Samples, s => Assert.Equal(0f, s, 3));
    }

    /// <summary>Test: Resample to 16k keeps duration.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Resample_to_16k_keeps_duration()
    {
        Assert.Equal(16000, AudioDecoder.Resample(new float[48000], 48000).Length);
        Assert.Equal(16000, AudioDecoder.Resample(new float[22050], 22050).Length);
        var same = new float[100];
        Assert.Same(same, AudioDecoder.Resample(same, 16000));
        var wav = WavCodec.Encode16BitMono(new float[44100], 44100);
        Assert.Equal(16000, AudioDecoder.TryDecode16kMono(wav, "x.wav")!.Length);
        Assert.Null(AudioDecoder.TryDecode16kMono("not audio at all"u8.ToArray(), "x.ogg"));
    }

    /// <summary>Test: Png encoder writes valid rgb image.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Png_encoder_writes_valid_rgb_image()
    {
        var px = new byte[4 * 3 * 3];
        px[0] = 255; px[4] = 255; px[8] = 255;   // red, green, blue first row
        var png = PngCodec.Encode(px, 4, 3, 3);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal(4, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Equal(3, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        // inflate IDAT: 3 rows of (1 filter byte + 12 bytes)
        var idatLen = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(33));
        using var z = new ZLibStream(new MemoryStream(png, 41, idatLen), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        Assert.Equal(3 * 13, raw.Length);
        Assert.Equal(255, raw.ToArray()[1]);
        Assert.Throws<ArgumentException>(() => PngCodec.Encode(px, 4, 3, 1));
    }

    /// <summary>Test: Archive extraction blocks path traversal.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Archive_extraction_blocks_path_traversal()
    {
        var archive = Path.Combine(_dir, "evil.tar.bz2");
        await using (var fs = File.Create(archive))
        await using (var bz = new BZip2OutputStream(fs))
        await using (var tar = new TarWriter(bz, TarEntryFormat.Pax, leaveOpen: true))
        {
            var e = new PaxTarEntry(TarEntryType.RegularFile, "../../escape.txt") { DataStream = new MemoryStream("x"u8.ToArray()) };
            await tar.WriteEntryAsync(e);
        }
        var dest = Path.Combine(_dir, "out");
        Directory.CreateDirectory(dest);
        await Assert.ThrowsAsync<InvalidDataException>(() => MediaModelManager.ExtractTarBz2Async(archive, dest, default));
        Assert.False(File.Exists(Path.Combine(_dir, "escape.txt")));
    }

    /// <summary>Test: Catalogue is pinned and uses allowed https hosts.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Catalogue_is_pinned_and_uses_allowed_https_hosts()
    {
        var hosts = new MediaOptions().ModelDownloadHosts;
        Assert.Equal(MediaModelCatalog.All.Count, MediaModelCatalog.All.Select(e => e.Id).Distinct().Count());
        foreach (var e in MediaModelCatalog.All)
        {
            Assert.Matches("^[0-9a-f]{64}$", e.Sha256);
            var u = new Uri(e.Url);
            Assert.Equal("https", u.Scheme);
            Assert.Contains(u.Host, hosts);
            Assert.True(e.SizeBytes > 1_000_000);
        }
        Assert.Contains(MediaModelCatalog.All, e => e.Kind == MediaModelKind.SpeechToText);
        Assert.Contains(MediaModelCatalog.All, e => e.Kind == MediaModelKind.TextToSpeech);
        // restricted-licence models are not offered for download
        Assert.DoesNotContain(MediaModelCatalog.All, e => e.Kind == MediaModelKind.Image);
        Assert.DoesNotContain(MediaModelCatalog.All, e => e.Id.Contains("hi-in") || e.Id.Contains("lessac") || e.Id.Contains("amy"));
    }

    /// <summary>Test: Import validates installs and detects tampered manifest.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Import_validates_installs_and_detects_tampered_manifest()
    {
        var mm = Manager();
        var admin = Principal(AccountType.OrgAdmin);
        var fake = "lmgg"u8.ToArray().Concat(new byte[2048]).ToArray();

        await Assert.ThrowsAsync<StudioException>(() => mm.ImportAsync(Principal(AccountType.User), MediaModelKind.SpeechToText, "m.bin", new MemoryStream(fake), null));
        await Assert.ThrowsAsync<StudioException>(() => mm.ImportAsync(admin, MediaModelKind.SpeechToText, "m.exe", new MemoryStream(fake), null));
        await Assert.ThrowsAsync<StudioException>(() => mm.ImportAsync(admin, MediaModelKind.SpeechToText, "m.bin", new MemoryStream(new byte[64]), null));
        await Assert.ThrowsAsync<StudioException>(() => mm.ImportAsync(admin, MediaModelKind.Image, "m.gguf", new MemoryStream(new byte[64]), null));

        var m = await mm.ImportAsync(admin, MediaModelKind.SpeechToText, "my-whisper.bin", new MemoryStream(fake), "My Whisper");
        Assert.Equal("import-my-whisper", m.Id);
        Assert.Equal(m.Id, mm.Resolve(MediaModelKind.SpeechToText)!.Id);
        Assert.Null(mm.Resolve(MediaModelKind.TextToSpeech));
        Assert.Null(mm.Resolve(MediaModelKind.SpeechToText, "some-other-id"));

        // edit the manifest on disk: the HMAC no longer matches, so the model is ignored
        var manifest = Path.Combine(m.Directory, "clms-model.json");
        var json = JsonNode.Parse(File.ReadAllText(manifest))!;
        json["Sha256"] = new string('0', 64);
        File.WriteAllText(manifest, json.ToJsonString());
        Assert.Empty(mm.Installed());

        // a different master key cannot read this install either
        var other = Manager(keys: new StudioKeyRing(Enumerable.Repeat((byte)7, 32).ToArray()));
        Assert.Empty(other.Installed());
    }

    /// <summary>Test: Models are stored encrypted and tampering is caught.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Models_are_stored_encrypted_and_tampering_is_caught()
    {
        var mm = Manager();
        var admin = Principal(AccountType.OrgAdmin);
        var bytes = "lmgg"u8.ToArray().Concat(new byte[100]).ToArray();
        var m = await mm.ImportAsync(admin, MediaModelKind.SpeechToText, "w.bin", new MemoryStream(bytes), null);
        await Assert.ThrowsAsync<StudioException>(() => mm.DeleteAsync(Principal(AccountType.User), m.Id));
        Assert.True(m.Encrypted);
        Assert.False(File.Exists(m.MainFile));                  // only the AES-256-GCM copy is on disk
        var enc = m.MainFile + ".enc";
        Assert.True(File.Exists(enc));
        var plain = await mm.PlainMainFileAsync(m);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(plain));
        mm.ReleaseAllPlain();
        var raw = await File.ReadAllBytesAsync(enc);
        raw[^5] ^= 0x55;                                         // flip one byte of ciphertext
        await File.WriteAllBytesAsync(enc, raw);
        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => mm.PlainMainFileAsync(m));
        await mm.DeleteAsync(admin, m.Id);
        Assert.Empty(mm.Installed());
    }

    /// <summary>Test: Install is admin only and respects switch and hosts.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Install_is_admin_only_and_respects_switch_and_hosts()
    {
        var admin = Principal(AccountType.OrgAdmin);
        Assert.Equal(403, Assert.Throws<StudioException>(() => Manager().StartInstall(Principal(AccountType.User), "whisper-tiny-en")).StatusCode);
        Assert.Equal(403, Assert.Throws<StudioException>(() => Manager(new MediaOptions { ModelDownloadsEnabled = false }).StartInstall(admin, "whisper-tiny-en")).StatusCode);
        Assert.Equal(403, Assert.Throws<StudioException>(() => Manager(new MediaOptions { ModelDownloadHosts = new() { "example.com" } }).StartInstall(admin, "whisper-tiny-en")).StatusCode);
        Assert.Equal(404, Assert.Throws<StudioException>(() => Manager().StartInstall(admin, "no-such-model")).StatusCode);
    }

    /// <summary>
    /// Real engines, run only when CLMS_TEST_MEDIA_MODELS points at a folder holding ggml-tiny.en.bin and
    /// vits-piper-en_US-ljspeech-medium.tar.bz2 (CI without models skips the work and passes).
    /// </summary>
    [Fact]
    public async Task Piper_voice_round_trips_through_whisper_when_models_present()
    {
        var src = BlackchamberX.Domain.Common.Env.Get("TEST_MEDIA_MODELS");
        if (string.IsNullOrEmpty(src) || !File.Exists(Path.Combine(src, "ggml-tiny.en.bin"))) return;
        var mm = Manager();
        var admin = Principal(AccountType.OrgAdmin);
        await using (var f = File.OpenRead(Path.Combine(src, "ggml-tiny.en.bin")))
            Assert.Equal("whisper-tiny-en", (await mm.ImportAsync(admin, MediaModelKind.SpeechToText, "ggml-tiny.en.bin", f, null)).Id);
        await using (var f = File.OpenRead(Path.Combine(src, "vits-piper-en_US-ljspeech-medium.tar.bz2")))
            Assert.Equal("piper-en-us-ljspeech-medium", (await mm.ImportAsync(admin, MediaModelKind.TextToSpeech, "vits-piper-en_US-ljspeech-medium.tar.bz2", f, null)).Id);

        var tts = new SpeechSynthesisService(new MediaOptions(), mm);
        var (wav, engine) = await tts.SynthesizeAsync(new SpeechRequest("The quick brown fox jumps over the lazy dog."));
        Assert.StartsWith("piper:", engine);
        var stt = new WhisperTranscriber(new MediaOptions(), mm);
        var result = await stt.TryTranscribeAsync(wav, "speech.wav");
        Assert.NotNull(result);
        var text = string.Join(" ", result!.Segments.Select(s => s.Text)).ToLowerInvariant();
        Assert.Contains("fox", text);
        Assert.Contains("dog", text);
    }
}
