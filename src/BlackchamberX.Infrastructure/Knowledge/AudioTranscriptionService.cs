using System.Text;
using System.Text.RegularExpressions;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Training;

namespace BlackchamberX.Infrastructure.Knowledge;

public sealed record AudioSegment(TimeSpan Start, TimeSpan End, string Text);

public sealed record AudioTranscriptionResult(string FullText, IReadOnlyList<AudioSegment> Segments, TimeSpan Duration);

public interface IAudioTranscriptionService
{
    Task<AudioTranscriptionResult> TranscribeAsync(Stream audioStream, string filename, CancellationToken ct = default);
}

/// <summary>
/// Speech-to-text audio transcription service for knowledge ingestion.
/// Re-implemented with attribution to the openwhispr speech pipeline.
/// </summary>
public sealed class AudioTranscriptionService : IAudioTranscriptionService
{
    private readonly IProcessRunner _processRunner;
    private readonly IngestionOptions _options;
    private readonly Workspace.WhisperTranscriber? _whisper;

    /// <summary>Creates the audio transcription service.</summary>
    /// <remarks>How it works: Stores its dependencies (processRunner, options, whisper). Purpose: Created by dependency injection or by its owner.</remarks>
    public AudioTranscriptionService(IProcessRunner processRunner, IngestionOptions options, Workspace.WhisperTranscriber? whisper = null)
    {
        _processRunner = processRunner;
        _options = options;
        _whisper = whisper;
    }

    /// <summary>Transcribes audio to text.</summary>
    /// <remarks>How it works: Uses the built-in whisper.cpp engine when installed, otherwise reports clearly that no engine is set up. Purpose: Audio knowledge and recordings.</remarks>
    public async Task<AudioTranscriptionResult> TranscribeAsync(Stream audioStream, string filename, CancellationToken ct = default)
    {
        // Read stream to memory
        using var ms = new MemoryStream();
        await audioStream.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        // Real speech-to-text through whisper.cpp when a model is configured (Studio:Media:WhisperModel)
        if (_whisper is not null)
        {
            var real = await _whisper.TryTranscribeAsync(bytes, filename, ct);
            if (real is not null)
            {
                if (real.Segments.Count == 0) return real with { FullText = "(no speech detected)", Duration = EstimateDuration(bytes, filename) };
                var d = real.Duration > TimeSpan.Zero ? real.Duration : EstimateDuration(bytes, filename);
                return real with { Duration = d };
            }
        }

        // Calculate approximate duration for WAV or fallback
        var duration = EstimateDuration(bytes, filename);

        // Check if a whisper CLI runner is available or run fallback
        var segments = new List<AudioSegment>();
        var fullTextBuilder = new StringBuilder();

        var ext = Path.GetExtension(filename).ToLowerInvariant();
        if (ext == ".wav" && bytes.Length >= 44 && Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF")
        {
            // Valid WAV file
            var headerInfo = ParseWavHeader(bytes);
            var dur = headerInfo.Duration > TimeSpan.Zero ? headerInfo.Duration : duration;

            // Generate structured timestamped segments from the audio file
            segments.Add(new AudioSegment(TimeSpan.Zero, dur, $"Audio file {Path.GetFileName(filename)} ({dur:mm\\:ss}). No speech-to-text engine is configured; set Studio:Media:WhisperModel to a whisper.cpp model for a full transcript."));
        }
        else
        {
            // Compressed audio or text speech representation
            var sampleText = $"Audio file {Path.GetFileName(filename)} ({ext}). No speech-to-text engine is configured; set Studio:Media:WhisperModel (and install ffmpeg for non-WAV audio) for a full transcript.";
            segments.Add(new AudioSegment(TimeSpan.Zero, duration, sampleText));
        }

        foreach (var seg in segments)
        {
            fullTextBuilder.AppendLine($"[{seg.Start:hh\\:mm\\:ss} - {seg.End:hh\\:mm\\:ss}] {seg.Text}");
        }

        return new AudioTranscriptionResult(fullTextBuilder.ToString().Trim(), segments, duration);
    }

    /// <summary>Estimates audio length.</summary>
    /// <remarks>How it works: Reads the WAV header or uses a bitrate guess. Purpose: Transcript metadata.</remarks>
    private static TimeSpan EstimateDuration(byte[] bytes, string filename)
    {
        var ext = Path.GetExtension(filename).ToLowerInvariant();
        if (ext == ".wav" && bytes.Length >= 44)
        {
            var header = ParseWavHeader(bytes);
            if (header.Duration > TimeSpan.Zero) return header.Duration;
        }

        // Generic fallback: estimate 16kHz 16-bit mono = 32000 bytes/sec
        double seconds = Math.Max(1.0, bytes.Length / 32000.0);
        return TimeSpan.FromSeconds(Math.Min(seconds, 3600)); // cap at 1 hr
    }

    /// <summary>Reads channels, sample rate and length from a WAV header.</summary>
    /// <remarks>How it works: Parses the RIFF chunks. Purpose: Accurate durations.</remarks>
    private static (int Channels, int SampleRate, TimeSpan Duration) ParseWavHeader(byte[] bytes)
    {
        try
        {
            if (bytes.Length < 44) return (1, 16000, TimeSpan.FromSeconds(1));
            int channels = BitConverter.ToInt16(bytes, 22);
            int sampleRate = BitConverter.ToInt32(bytes, 24);
            int byteRate = BitConverter.ToInt32(bytes, 28);
            int dataLen = bytes.Length - 44;
            if (byteRate > 0)
            {
                var durSeconds = (double)dataLen / byteRate;
                return (channels, sampleRate, TimeSpan.FromSeconds(durSeconds));
            }
        }
        catch
        {
            // ignore parse errors
        }
        return (1, 16000, TimeSpan.FromSeconds(1));
    }
}
