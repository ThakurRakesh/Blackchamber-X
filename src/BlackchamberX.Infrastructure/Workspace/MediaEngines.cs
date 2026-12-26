using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using BlackchamberX.Infrastructure.Knowledge;
using BlackchamberX.Infrastructure.Services;
using SherpaOnnx;
using StableDiffusion.NET;
using Whisper.net;

namespace BlackchamberX.Infrastructure.Workspace;

/// <summary>
/// In-process media engines, so nothing has to be installed next to the Studio:
/// whisper.cpp (Whisper.net), Piper VITS voices (sherpa-onnx) and stable-diffusion.cpp
/// (StableDiffusion.NET). Native libraries ship inside the NuGet packages for Windows, Linux and
/// macOS. Loaded models are cached per file and evicted when a model is removed.
/// </summary>
public static class MediaEngines
{
    private static readonly ConcurrentDictionary<string, Lazy<WhisperFactory>> Whispers = new();
    private static readonly ConcurrentDictionary<string, Lazy<OfflineTts>> Voices = new();
    private static readonly ConcurrentDictionary<string, Lazy<DiffusionModel>> Diffusers = new();
    private static readonly SemaphoreSlim WhisperGate = new(Math.Max(1, Environment.ProcessorCount / 2));
    private static readonly SemaphoreSlim VoiceGate = new(Math.Max(1, Environment.ProcessorCount / 2));
    private static readonly SemaphoreSlim DiffusionGate = new(1, 1);   // one image at a time: it uses every core

    /// <summary>Releases a cached speech engine.</summary>
    /// <remarks>How it works: Removes and disposes it. Purpose: Free memory when a model is removed.</remarks>
    public static void Evict(string modelFile)
    {
        if (Whispers.TryRemove(modelFile, out var w) && w.IsValueCreated) w.Value.Dispose();
        if (Voices.TryRemove(modelFile, out var v) && v.IsValueCreated) v.Value.Dispose();
        if (Diffusers.TryRemove(modelFile, out var d) && d.IsValueCreated)
        {
            DiffusionGate.Wait();
            try { d.Value.Dispose(); } finally { DiffusionGate.Release(); }
        }
    }

    // ------------------------------------------------------------------ speech-to-text (whisper.cpp)

    /// <summary>Transcribes audio with the built-in whisper.cpp.</summary>
    /// <remarks>How it works: Uses a cached Whisper factory and returns timed segments. Purpose: Speech-to-text without installs.</remarks>
    public static async Task<AudioTranscriptionResult> TranscribeAsync(InstalledMediaModel model, float[] samples16k, string? language, CancellationToken ct)
    {
        var factory = Whispers.GetOrAdd(model.MainFile, f => new Lazy<WhisperFactory>(() => WhisperFactory.FromPath(f))).Value;
        await WhisperGate.WaitAsync(ct);
        try
        {
            var builder = factory.CreateBuilder().WithThreads(Math.Max(1, Environment.ProcessorCount / 2));
            builder = string.IsNullOrWhiteSpace(language) || language == "auto"
                ? (model.Language == "en" ? builder.WithLanguage("en") : builder.WithLanguageDetection())
                : builder.WithLanguage(language);
            await using var proc = builder.Build();
            var segments = new List<AudioSegment>();
            await foreach (var s in proc.ProcessAsync(samples16k, ct))
            {
                var text = s.Text.Trim();
                if (text.Length > 0) segments.Add(new AudioSegment(s.Start, s.End, text));
            }
            var full = string.Join("\n", segments.Select(s => $"[{s.Start:hh\\:mm\\:ss} - {s.End:hh\\:mm\\:ss}] {s.Text}"));
            return new AudioTranscriptionResult(full, segments, TimeSpan.FromSeconds(samples16k.Length / 16000.0));
        }
        finally { WhisperGate.Release(); }
    }

    // ------------------------------------------------------------------ text-to-speech (Piper via sherpa-onnx)

    /// <summary>Speaks text with a built-in Piper voice.</summary>
    /// <remarks>How it works: Uses a cached sherpa-onnx engine and returns a WAV. Purpose: Text-to-speech without installs.</remarks>
    public static async Task<byte[]> SpeakAsync(InstalledMediaModel voice, string text, double speed, int speakerId, CancellationToken ct)
    {
        var tts = Voices.GetOrAdd(voice.MainFile, f => new Lazy<OfflineTts>(() =>
        {
            var dir = Path.GetDirectoryName(f)!;
            var cfg = new OfflineTtsConfig();
            cfg.Model.Vits.Model = f;
            cfg.Model.Vits.Tokens = Path.Combine(dir, "tokens.txt");
            var espeak = Path.Combine(dir, "espeak-ng-data");
            if (Directory.Exists(espeak)) cfg.Model.Vits.DataDir = espeak;
            var lexicon = Path.Combine(dir, "lexicon.txt");
            if (File.Exists(lexicon)) cfg.Model.Vits.Lexicon = lexicon;
            cfg.Model.Vits.NoiseScale = 0.667f;
            cfg.Model.Vits.NoiseScaleW = 0.8f;
            cfg.Model.Vits.LengthScale = 1f;
            cfg.Model.NumThreads = Math.Max(1, Environment.ProcessorCount / 2);
            cfg.Model.Provider = "cpu";
            cfg.MaxNumSentences = 2;
            return new OfflineTts(cfg);
        })).Value;
        await VoiceGate.WaitAsync(ct);
        try
        {
            return await Task.Run(() =>
            {
                var audio = tts.Generate(text, (float)Math.Clamp(speed, 0.5, 2.0), Math.Clamp(speakerId, 0, Math.Max(0, tts.NumSpeakers - 1)));
                try
                {
                    if (audio.NumSamples == 0) throw new StudioException(422, "the voice produced no audio for that text (wrong language for this voice?)");
                    return WavCodec.Encode16BitMono(audio.Samples, audio.SampleRate);
                }
                finally { audio.Dispose(); }
            }, ct);
        }
        finally { VoiceGate.Release(); }
    }

    // ------------------------------------------------------------------ images (stable-diffusion.cpp)

    /// <summary>Generates an image with built-in stable-diffusion.cpp.</summary>
    /// <remarks>How it works: Loads the model, runs the sampler and returns a PNG. Purpose: Image generation without a server.</remarks>
    public static async Task<(byte[] Png, long Seed)> GenerateImageAsync(InstalledMediaModel model, ImageRequest req, CancellationToken ct)
    {
        var turbo = model.Id.Contains("turbo", StringComparison.OrdinalIgnoreCase) || model.Name.Contains("turbo", StringComparison.OrdinalIgnoreCase);
        var diffusion = Diffusers.GetOrAdd(model.MainFile, f => new Lazy<DiffusionModel>(() =>
        {
            var p = DiffusionModelParameter.Create();
            p.ModelPath = f;
            p.ThreadCount = Math.Max(1, Environment.ProcessorCount);
            p.VaeTiling = true;     // keeps memory flat for larger images
            return new DiffusionModel(p);
        })).Value;

        static int Snap(int v) => Math.Clamp(v / 64 * 64, 256, 1024);
        var seed = req.Seed >= 0 ? req.Seed : Random.Shared.NextInt64(0, int.MaxValue);
        var g = ImageGenerationParameter.TextToImage(req.Prompt);
        g.NegativePrompt = req.NegativePrompt ?? "blurry, low quality, watermark, text";
        g.Width = Snap(req.Width);
        g.Height = Snap(req.Height);
        g.Seed = seed;
        g.SampleParameter.SampleSteps = turbo ? Math.Clamp(req.Steps, 1, 8) : Math.Clamp(req.Steps, 1, 80);
        g.SampleParameter.Guidance.TxtCfg = turbo ? 1f : (float)Math.Clamp(req.CfgScale, 1, 20);
        if (turbo) g.SampleParameter.SampleMethod = Sampler.Euler_A;

        await DiffusionGate.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            var img = await Task.Run(() => diffusion.GenerateImage(g), ct)
                      ?? throw new StudioException(500, "the image model returned no image");
            var bpp = img.SizeInBytes / Math.Max(1, img.Width * img.Height);
            return (PngCodec.Encode(img.ToRawArray(), img.Width, img.Height, bpp), seed);
        }
        finally { DiffusionGate.Release(); }
    }
}

/// <summary>Pure .NET audio decoding to 16 kHz mono float samples (WAV and MP3 in-process).</summary>
public static class AudioDecoder
{
    /// <summary>Decodes audio to 16 kHz mono samples.</summary>
    /// <remarks>How it works: WAV and MP3 in-process; null for other formats. Purpose: Whisper input.</remarks>
    public static float[]? TryDecode16kMono(byte[] data, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (data.Length > 12 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            return WavCodec.Decode(data) is { } wav ? Resample(wav.Samples, wav.SampleRate) : null;
        if (ext == ".mp3" || (data.Length > 3 && (data.AsSpan(0, 3).SequenceEqual("ID3"u8) || (data[0] == 0xFF && (data[1] & 0xE0) == 0xE0))))
        {
            try
            {
                using var mp3 = new NLayer.MpegFile(new MemoryStream(data, false));
                var channels = Math.Max(1, mp3.Channels);
                var all = new List<float>(mp3.SampleRate * 60);
                var buf = new float[8192 * channels];
                int n;
                while ((n = mp3.ReadSamples(buf, 0, buf.Length)) > 0)
                    for (var i = 0; i + channels <= n; i += channels)
                    {
                        float s = 0;
                        for (var c = 0; c < channels; c++) s += buf[i + c];
                        all.Add(s / channels);
                    }
                return all.Count == 0 ? null : Resample(all.ToArray(), mp3.SampleRate);
            }
            catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException or EndOfStreamException) { return null; }
        }
        return null;
    }

    /// <summary>Linear-interpolation resample to 16 kHz with a simple box low-pass when downsampling.</summary>
    public static float[] Resample(float[] input, int sampleRate)
    {
        if (sampleRate == 16000 || input.Length == 0) return input;
        var ratio = (double)sampleRate / 16000;
        var len = (int)(input.Length / ratio);
        var output = new float[len];
        var window = Math.Max(1, (int)Math.Floor(ratio));
        for (var i = 0; i < len; i++)
        {
            var pos = i * ratio;
            var a = (int)pos;
            if (window > 1)
            {
                double sum = 0;
                var start = Math.Max(0, a - window / 2);
                var end = Math.Min(input.Length, start + window);
                for (var k = start; k < end; k++) sum += input[k];
                output[i] = (float)(sum / Math.Max(1, end - start));
            }
            else
            {
                var f = pos - a;
                var s0 = input[Math.Min(a, input.Length - 1)];
                var s1 = input[Math.Min(a + 1, input.Length - 1)];
                output[i] = (float)(s0 + (s1 - s0) * f);
            }
        }
        return output;
    }
}

public static class WavCodec
{
    public sealed record Wav(float[] Samples, int SampleRate, int Channels);

    /// <summary>Reads PCM 8/16/24/32-bit, IEEE float 32/64 and WAVE_FORMAT_EXTENSIBLE; mixes to mono.</summary>
    public static Wav? Decode(byte[] d)
    {
        int pos = 12, fmt = 0, channels = 0, rate = 0, bits = 0;
        while (pos + 8 <= d.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(d, pos, 4);
            var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(pos + 4)), (uint)(d.Length - pos - 8));
            var body = pos + 8;
            if (id == "fmt " && size >= 16)
            {
                fmt = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(body));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(body + 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(body + 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(body + 14));
                if (fmt == 0xFFFE && size >= 26) fmt = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(body + 24));
            }
            else if (id == "data" && channels > 0 && rate > 0 && bits > 0)
            {
                var bytesPer = bits / 8;
                var frames = size / (bytesPer * channels);
                var outS = new float[frames];
                for (var f = 0; f < frames; f++)
                {
                    double sum = 0;
                    for (var c = 0; c < channels; c++)
                    {
                        var o = body + (f * channels + c) * bytesPer;
                        sum += (fmt, bits) switch
                        {
                            (1, 8) => (d[o] - 128) / 128.0,
                            (1, 16) => BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(o)) / 32768.0,
                            (1, 24) => ((d[o] | (d[o + 1] << 8) | ((sbyte)d[o + 2] << 16))) / 8388608.0,
                            (1, 32) => BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o)) / 2147483648.0,
                            (3, 32) => BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(o)),
                            (3, 64) => BinaryPrimitives.ReadDoubleLittleEndian(d.AsSpan(o)),
                            _ => double.NaN
                        };
                    }
                    if (double.IsNaN(sum)) return null;
                    outS[f] = (float)(sum / channels);
                }
                return new Wav(outS, rate, channels);
            }
            pos = body + size + (size & 1);
        }
        return null;
    }

    /// <summary>Encodes samples as a 16-bit mono WAV.</summary>
    /// <remarks>How it works: Writes the RIFF header and PCM data. Purpose: Voice output.</remarks>
    public static byte[] Encode16BitMono(float[] samples, int sampleRate)
    {
        var data = samples.Length * 2;
        var b = new byte[44 + data];
        "RIFF"u8.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), 36 + data);
        "WAVEfmt "u8.CopyTo(b.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(28), sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(34), 16);
        "data"u8.CopyTo(b.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(40), data);
        for (var i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(44 + i * 2), (short)Math.Clamp(samples[i] * 32767f, -32768f, 32767f));
        return b;
    }
}

/// <summary>Minimal PNG encoder (RGB / RGBA, filter 0, zlib) so no imaging library is needed.</summary>
public static class PngCodec
{
    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    /// <summary>Computes a PNG chunk CRC.</summary>
    /// <remarks>How it works: CRC-32 over type and data. Purpose: PNG encoding.</remarks>
    private static uint Crc(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        var c = 0xFFFFFFFFu;
        foreach (var x in a) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        foreach (var x in b) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    /// <summary>Encodes raw pixels as PNG.</summary>
    /// <remarks>How it works: Filters rows, deflates and writes the chunks. Purpose: Image output without libraries.</remarks>
    public static byte[] Encode(byte[] pixels, int width, int height, int bytesPerPixel)
    {
        if (bytesPerPixel is not (3 or 4)) throw new ArgumentException("only RGB or RGBA images are supported", nameof(bytesPerPixel));
        if (pixels.Length < width * height * bytesPerPixel) throw new ArgumentException("pixel buffer too small", nameof(pixels));
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            var stride = width * bytesPerPixel;
            for (var y = 0; y < height; y++)
            {
                z.WriteByte(0);
                z.Write(pixels, y * stride, stride);
            }
        }
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8;
        ihdr[9] = (byte)(bytesPerPixel == 4 ? 6 : 2);
        Chunk(png, "IHDR"u8, ihdr);
        Chunk(png, "IDAT"u8, raw.ToArray());
        Chunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    /// <summary>Writes one PNG chunk.</summary>
    /// <remarks>How it works: Length, type, data and CRC. Purpose: PNG encoding.</remarks>
    private static void Chunk(Stream s, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        s.Write(type);
        s.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(len, Crc(type, data));
        s.Write(len);
    }
}
