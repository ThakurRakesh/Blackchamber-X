using System.Security.Cryptography;
using System.Text;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Application.Guardrails;
using BlackchamberX.Domain.Knowledge;

namespace BlackchamberX.Infrastructure.Knowledge;

public sealed class IngestionOptions
{
    public int ChunkChars { get; set; } = 900;
    public int OverlapChars { get; set; } = 150;
    public int MaxDocumentChars { get; set; } = 5_000_000;
    /// <summary>Documents that look like injection payloads are quarantined instead of indexed.</summary>
    public bool QuarantineSuspectedInjection { get; set; } = true;
}

/// <summary>
/// Normalizes text, hashes it (SHA-384) for dedup/integrity, screens it for embedded
/// prompt-injection, splits it on paragraph/sentence boundaries, embeds each chunk, and stores the
/// chunks with the document's security label. A document is only marked Processed once its chunks
/// are stored. Ingestion updates searchable knowledge only — it never changes model weights.
/// </summary>
public sealed class IngestionPipeline : IIngestionPipeline
{
    private readonly IEmbeddingProvider _embedder;
    private readonly IVectorStore _vectors;
    private readonly PromptInjectionDetector _injection;
    private readonly IngestionOptions _options;

    /// <summary>Creates the ingestion pipeline.</summary>
    /// <remarks>How it works: Stores its dependencies (embedder, vectors, injection, options). Purpose: Created by dependency injection or by its owner.</remarks>
    public IngestionPipeline(IEmbeddingProvider embedder, IVectorStore vectors, PromptInjectionDetector injection, IngestionOptions options)
    {
        _embedder = embedder;
        _vectors = vectors;
        _injection = injection;
        _options = options;
    }

    /// <summary>Ingests a document into a collection.</summary>
    /// <remarks>How it works: Normalises text, scans for injection and secrets, chunks, embeds and stores it with its label. Purpose: Clean, labelled knowledge.</remarks>
    public async Task<Document> IngestAsync(IngestionRequest request, CancellationToken ct = default)
    {
        var normalized = request.Text.Replace("\r\n", "\n").Replace('\0', ' ').Trim();
        var doc = new Document
        {
            OrganizationId = request.OrganizationId,
            CollectionId = request.CollectionId,
            SourceUri = request.SourceUri,
            ContentSha384 = Convert.ToHexString(SHA384.HashData(Encoding.UTF8.GetBytes(normalized))),
            Classification = request.Label.Level,
            Compartments = request.Label.Compartments.ToList(),
            KnowledgeVersion = request.KnowledgeVersion,
            Status = DocumentStatus.Pending
        };

        if (normalized.Length == 0) return Fail(doc, DocumentStatus.Failed, "empty document");
        if (normalized.Length > _options.MaxDocumentChars) return Fail(doc, DocumentStatus.Failed, "document exceeds size limit");

        var verdict = _injection.Inspect(normalized);
        if (_options.QuarantineSuspectedInjection && verdict.IsInjection)
            return Fail(doc, DocumentStatus.Quarantined, $"suspected prompt injection: {string.Join(',', verdict.Signals)}");

        var chunks = new List<KnowledgeChunk>();
        var ordinal = 0;
        foreach (var slice in Chunk(normalized, _options.ChunkChars, _options.OverlapChars))
        {
            chunks.Add(new KnowledgeChunk
            {
                OrganizationId = request.OrganizationId,
                CollectionId = request.CollectionId,
                DocumentId = doc.Id,
                SourceUri = request.SourceUri,
                Ordinal = ordinal++,
                Text = slice,
                Embedding = await _embedder.EmbedAsync(slice, ct),
                KnowledgeVersion = request.KnowledgeVersion,
                Classification = request.Label.Level,
                Compartments = request.Label.Compartments.ToList()
            });
        }

        await _vectors.UpsertAsync(chunks, ct);
        doc.ChunkCount = chunks.Count;
        doc.Status = DocumentStatus.Processed;
        return doc;
    }

    /// <summary>Marks a document as failed.</summary>
    /// <remarks>How it works: Sets the status and reason. Purpose: Visible ingestion errors.</remarks>
    private static Document Fail(Document doc, DocumentStatus status, string reason)
    {
        doc.Status = status;
        doc.StatusReason = reason;
        return doc;
    }

    /// <summary>Greedy packing of paragraphs/sentences into chunks of ~maxChars with a character overlap.</summary>
    public static IEnumerable<string> Chunk(string text, int maxChars, int overlap)
    {
        var units = text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(p => p.Length <= maxChars ? new[] { p } : SplitSentences(p, maxChars));
        var current = new StringBuilder();
        foreach (var unit in units)
        {
            if (current.Length > 0 && current.Length + unit.Length + 1 > maxChars)
            {
                var done = current.ToString();
                yield return done;
                current.Clear();
                if (overlap > 0) current.Append(done[Math.Max(0, done.Length - overlap)..]).Append(' ');
            }
            current.Append(unit).Append('\n');
        }
        if (current.ToString().Trim().Length > 0) yield return current.ToString().Trim();
    }

    /// <summary>Splits a paragraph into sentence-sized pieces.</summary>
    /// <remarks>How it works: Splits on sentence ends and caps piece length. Purpose: Chunking.</remarks>
    private static IEnumerable<string> SplitSentences(string paragraph, int maxChars)
    {
        var sentences = System.Text.RegularExpressions.Regex.Split(paragraph, @"(?<=[.!?])\s+");
        foreach (var s in sentences)
        {
            if (s.Length <= maxChars) { yield return s; continue; }
            for (var i = 0; i < s.Length; i += maxChars) yield return s.Substring(i, Math.Min(maxChars, s.Length - i));
        }
    }
}
