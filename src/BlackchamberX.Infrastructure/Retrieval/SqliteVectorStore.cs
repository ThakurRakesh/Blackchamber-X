using BlackchamberX.Application.Abstractions;
using BlackchamberX.Application.Retrieval;
using BlackchamberX.Domain.Agents;
using BlackchamberX.Domain.Knowledge;
using BlackchamberX.Domain.Security;
using BlackchamberX.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Infrastructure.Retrieval;

/// <summary>
/// SQLite-backed knowledge store with vector, keyword (BM25) and hybrid search. The classification
/// filter runs in SQL (chunks above the ceiling are never loaded) and compartments are checked in
/// memory before scoring.
///
/// Hybrid ranking (rag-from-scratch "hybrid search"): BM25 and cosine rankings are fused with
/// reciprocal-rank fusion. The returned Score is an absolute relevance measure —
/// max(cosine, bm25 / (bm25 + 4)) when keyword hits exist, or requiring a higher cosine floor (>= 0.45)
/// when no keyword hits exist to prevent weak hashing-embedder false positives from leaking into evidence.
/// Brute force is fine for per-collection corpora up to ~100k chunks; swap in an ANN index behind
/// IVectorStore beyond that.
/// </summary>
public sealed class SqliteVectorStore : IVectorStore
{
    private const double Bm25Saturation = 4.0;
    private const double HybridZeroKeywordCosineFloor = 0.45;
    private readonly StudioDbContext _db;
    /// <summary>Creates the sqlite vector store.</summary>
    /// <remarks>How it works: Stores its dependencies (db). Purpose: Created by dependency injection or by its owner.</remarks>
    public SqliteVectorStore(StudioDbContext db) => _db = db;

    /// <summary>Stores knowledge chunks.</summary>
    /// <remarks>How it works: Adds the rows and saves. Purpose: Indexing.</remarks>
    public async Task UpsertAsync(IEnumerable<KnowledgeChunk> chunks, CancellationToken ct = default)
    {
        await _db.Chunks.AddRangeAsync(chunks, ct);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Finds the chunks that answer a query.</summary>
    /// <remarks>How it works: Hybrid BM25 and cosine ranking over the active collection version, filtered by the caller's label. Purpose: Grounded answers within clearance.</remarks>
    public async Task<IReadOnlyList<RetrievedChunk>> SearchAsync(RetrievalQuery q, CancellationToken ct = default)
    {
        var activeVersion = await _db.Collections.Where(c => c.Id == q.CollectionId)
            .Select(c => (int?)c.ActiveVersion).FirstOrDefaultAsync(ct) ?? 0;

        var candidates = (await _db.Chunks.AsNoTracking()
                .Where(c => c.CollectionId == q.CollectionId
                            && c.Classification <= q.MaxLabel.Level
                            && (activeVersion == 0 || c.KnowledgeVersion <= activeVersion))
                .ToListAsync(ct))
            .Where(c => MandatoryAccess.CanRead(q.MaxLabel, c.Label))
            .ToList();
        if (candidates.Count == 0) return Array.Empty<RetrievedChunk>();

        var cosine = candidates.Select(c => VectorMath.Cosine(q.Embedding, c.Embedding)).ToArray();
        var bm25 = q.Mode == RetrievalMode.Vector ? new double[candidates.Count] : new Bm25(candidates.Select(c => c.Text)).Score(q.Text);
        var keyword = bm25.Select(s => s / (s + Bm25Saturation)).ToArray();

        IEnumerable<int> order = q.Mode switch
        {
            RetrievalMode.Vector => Enumerable.Range(0, candidates.Count).OrderByDescending(i => cosine[i]),
            RetrievalMode.Keyword => Enumerable.Range(0, candidates.Count).Where(i => bm25[i] > 0).OrderByDescending(i => bm25[i]),
            _ => Fusion.ReciprocalRank(new[]
                {
                    (IReadOnlyList<int>)Enumerable.Range(0, candidates.Count).OrderByDescending(i => cosine[i]).ToList(),
                    Enumerable.Range(0, candidates.Count).Where(i => bm25[i] > 0).OrderByDescending(i => bm25[i]).ToList()
                })
                .OrderByDescending(kv => kv.Value).Select(kv => kv.Key)
        };

        return order.Take(q.TopK).Select(i =>
        {
            var c = candidates[i];
            var score = q.Mode switch
            {
                RetrievalMode.Vector => cosine[i],
                RetrievalMode.Keyword => keyword[i],
                _ => bm25[i] > 0
                    ? Math.Max(cosine[i], keyword[i])
                    : (cosine[i] >= HybridZeroKeywordCosineFloor ? cosine[i] : 0.0)
            };
            return new RetrievedChunk(c.DocumentId, c.SourceUri, c.Text, score, c.Label, c.Embedding);
        }).ToList();
    }

    /// <summary>Deletes a document's chunks.</summary>
    /// <remarks>How it works: Bulk delete by document id. Purpose: Re-indexing and removal.</remarks>
    public async Task DeleteDocumentAsync(string documentId, CancellationToken ct = default)
        => await _db.Chunks.Where(c => c.DocumentId == documentId).ExecuteDeleteAsync(ct);
}
