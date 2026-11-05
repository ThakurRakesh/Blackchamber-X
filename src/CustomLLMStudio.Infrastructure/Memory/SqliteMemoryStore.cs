using CustomLLMStudio.Application.Abstractions;
using CustomLLMStudio.Domain.Memory;
using CustomLLMStudio.Domain.Security;
using CustomLLMStudio.Infrastructure.Persistence;
using CustomLLMStudio.Infrastructure.Retrieval;
using Microsoft.EntityFrameworkCore;

namespace CustomLLMStudio.Infrastructure.Memory;

/// <summary>Durable per-agent, per-account memory with embedding recall and label filtering.</summary>
public sealed class SqliteMemoryStore : IMemoryStore
{
    private readonly StudioDbContext _db;
    public SqliteMemoryStore(StudioDbContext db) => _db = db;

    public async Task AddAsync(MemoryRecord record, CancellationToken ct = default)
    {
        await _db.Memories.AddAsync(record, ct);
        await _db.SaveChangesAsync(ct);
    }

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
