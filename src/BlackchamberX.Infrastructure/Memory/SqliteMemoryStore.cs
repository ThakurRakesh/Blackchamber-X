using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Memory;
using BlackchamberX.Domain.Security;
using BlackchamberX.Infrastructure.Persistence;
using BlackchamberX.Infrastructure.Retrieval;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Infrastructure.Memory;

/// <summary>Durable per-agent, per-account memory with embedding recall and label filtering.</summary>
public sealed class SqliteMemoryStore : IMemoryStore
{
    private readonly StudioDbContext _db;
    /// <summary>Creates the sqlite memory store.</summary>
    /// <remarks>How it works: Stores its dependencies (db). Purpose: Created by dependency injection or by its owner.</remarks>
    public SqliteMemoryStore(StudioDbContext db) => _db = db;

    /// <summary>Saves a memory.</summary>
    /// <remarks>How it works: Adds the row and saves. Purpose: Agent long-term memory.</remarks>
    public async Task AddAsync(MemoryRecord record, CancellationToken ct = default)
    {
        await _db.Memories.AddAsync(record, ct);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Updates a memory's text and embedding.</summary>
    /// <remarks>How it works: Finds the row and saves the new values. Purpose: Memory consolidation.</remarks>
    public async Task UpdateAsync(string id, string content, float[] embedding, CancellationToken ct = default)
    {
        var m = await _db.Memories.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return;
        m.Content = content;
        m.Embedding = embedding;
        m.Revision++;
        m.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Deletes a memory.</summary>
    /// <remarks>How it works: Removes the row if it exists. Purpose: Forget on request.</remarks>
    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        var m = await _db.Memories.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return;
        m.Deleted = true;   // soft delete keeps the audit trail; content is cleared
        m.Content = string.Empty;
        m.Embedding = Array.Empty<float>();
        m.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Finds memories similar to a query.</summary>
    /// <remarks>How it works: Filters by agent, account and label, ranks by cosine similarity. Purpose: Recall within clearance.</remarks>
    public async Task<IReadOnlyList<RecalledMemory>> SearchAsync(
        string agentId, string? accountId, float[] queryEmbedding, int topK, SecurityLabel maxLabel, CancellationToken ct = default)
    {
        var candidates = await _db.Memories.AsNoTracking()
            .Where(m => m.AgentId == agentId && m.AccountId == accountId && !m.Deleted && m.Classification <= maxLabel.Level)
            .ToListAsync(ct);

        return candidates
            .Where(m => MandatoryAccess.CanRead(maxLabel, m.Label))
            .Select(m => new RecalledMemory(m.Id, m.Content, m.Kind, VectorMath.Cosine(queryEmbedding, m.Embedding)))
            .OrderByDescending(r => r.Score)
            .Take(topK)
            .ToList();
    }
}
