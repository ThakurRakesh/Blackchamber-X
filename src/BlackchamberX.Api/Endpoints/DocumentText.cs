using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BlackchamberX.Infrastructure.Knowledge;
using BlackchamberX.Infrastructure.Services;

namespace BlackchamberX.Api.Endpoints;

/// <summary>
/// Text extraction for uploads. Plain-text formats are read directly; DOCX is parsed from its XML;
/// Audio formats (.wav, .mp3, .m4a, etc.) are transcribed via IAudioTranscriptionService (openwhispr).
/// Other formats are rejected.
/// </summary>
public static class DocumentText
{
    private static readonly string[] PlainText = { ".txt", ".md", ".markdown", ".csv", ".json", ".jsonl", ".xml", ".log", ".yaml", ".yml", ".html", ".htm" };
    private static readonly string[] AudioFormats = { ".wav", ".mp3", ".m4a", ".ogg", ".flac" };

    /// <summary>Extracts plain text from an uploaded file.</summary>
    /// <remarks>How it works: Chooses a reader by extension (text, HTML, PDF, DOCX, audio via transcription) and returns the text. Purpose: Feeds knowledge collections from whatever file a user uploads.</remarks>
    public static async Task<string> ExtractAsync(IFormFile file, IAudioTranscriptionService? audioTranscriber, CancellationToken ct)
    {
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        await using var s = file.OpenReadStream();
        if (PlainText.Contains(ext))
        {
            using var reader = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var text = await reader.ReadToEndAsync(ct);
            return ext is ".html" or ".htm" ? Regex.Replace(Regex.Replace(text, "<(script|style)[^>]*>[\\s\\S]*?</\\1>", " ", RegexOptions.IgnoreCase), "<[^>]+>", " ") : text;
        }
        if (ext == ".docx")
        {
            using var ms = new MemoryStream();
            await s.CopyToAsync(ms, ct);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            var entry = zip.GetEntry("word/document.xml") ?? throw StudioException.BadRequest("not a valid .docx");
            if (entry.Length > 50 * 1024 * 1024) throw StudioException.BadRequest("document too large");
            await using var es = entry.Open();
            var xml = await XDocument.LoadAsync(es, LoadOptions.None, ct);   // .NET XDocument doesn't resolve external entities
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            return string.Join("\n\n", xml.Descendants(w + "p")
                .Select(p => string.Concat(p.Descendants(w + "t").Select(t => t.Value)))
                .Where(p => p.Length > 0));
        }
        if (AudioFormats.Contains(ext))
        {
            if (audioTranscriber == null) throw StudioException.BadRequest("Audio transcription is not configured.");
            var res = await audioTranscriber.TranscribeAsync(s, file.FileName, ct);
            return res.FullText;
        }
        throw new StudioException(415, $"unsupported document type '{ext}'. Supported: {string.Join(' ', PlainText)} {string.Join(' ', AudioFormats)} .docx (convert PDFs to text first)");
    }
}
