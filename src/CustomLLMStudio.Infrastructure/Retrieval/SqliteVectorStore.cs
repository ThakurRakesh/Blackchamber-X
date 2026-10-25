using CustomLLMStudio.Application.Abstractions;
using CustomLLMStudio.Domain.Knowledge;
using CustomLLMStudio.Domain.Security;
using CustomLLMStudio.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CustomLLMStudio.Infrastructure.Retrieval;

/// <summary>
/// SQLite-backed vector store: single-file, offline. The classification filter is applied in the
/// SQL query (chunks above the ceiling are never even loaded) and compartments are checked in
/// memory before scoring. Brute-force cosine is fine for per-collection corpora up to ~100k chunks;
/// swap in an ANN index behind IVectorStore beyond that.
/// </summary>
public sealed class SqliteVectorStore : IVectorStore
{
    private readonly StudioDbContext _db;
    public SqliteVectorStore(StudioDbContext db) => _db = db;

    public async Task UpsertAsync(IEnumerable<KnowledgeChunk> chunks, CancellationToken ct = default)
    {
        await _db.Chunks.AddRangeAsync(chunks, ct);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<RetrievedChunk>> SearchAsync(
        string collectionId, float[] queryEmbedding, int topK, SecurityLabel maxLabel, CancellationToken ct = default)
    {
        var activeVersion = await _db.Collections.Where(c => c.Id == collectionId)
            .Select(c => (int?)c.ActiveVersion).FirstOrDefaultAsync(ct) ?? 0;

        var candidates = await _db.Chunks.AsNoTracking()
            .Where(c => c.CollectionId == collectionId
                        && c.Classification <= maxLabel.Level
                        && (activeVersion == 0 || c.KnowledgeVersion <= activeVersion))
            .ToListAsync(ct);

        return candidates
            .Where(c => MandatoryAccess.CanRead(maxLabel, c.Label))
            .Select(c => new RetrievedChunk(c.DocumentId, c.SourceUri, c.Text, VectorMath.Cosine(queryEmbedding, c.Embedding), c.Label))
            .OrderByDescending(r => r.Score)
            .Take(topK)
            .ToList();
    }

    public async Task DeleteDocumentAsync(string documentId, CancellationToken ct = default)
        => await _db.Chunks.Where(c => c.DocumentId == documentId).ExecuteDeleteAsync(ct);
}
