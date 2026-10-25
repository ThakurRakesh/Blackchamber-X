using System.Security.Cryptography;
using System.Text;
using CustomLLMStudio.Application.Abstractions;
using CustomLLMStudio.Domain.Audit;
using CustomLLMStudio.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CustomLLMStudio.Infrastructure.Audit;

/// <summary>
/// Tamper-evident audit log. Each event's Hash = SHA-384(PrevHash || canonical event), so any edit,
/// deletion or insertion breaks the chain at that point. Writes are serialized through one lock and
/// use their own DbContext scope so audit records are committed even when the caller's work fails.
/// </summary>
public sealed class EfAuditSink : IAuditSink
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly IServiceScopeFactory _scopes;

    public EfAuditSink(IServiceScopeFactory scopes) => _scopes = scopes;

    public async Task WriteAsync(string category, string action, string outcome, string? detail = null,
        string? accountId = null, string? agentId = null, string? organizationId = null, CancellationToken ct = default)
    {
        await Gate.WaitAsync(CancellationToken.None);
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<StudioDbContext>();
            var last = await db.AuditEvents.AsNoTracking().OrderByDescending(e => e.Sequence).FirstOrDefaultAsync(CancellationToken.None);
            var ev = new AuditEvent
            {
                Sequence = (last?.Sequence ?? 0) + 1,
                OrganizationId = organizationId,
                AccountId = accountId,
                AgentId = agentId,
                Category = category,
                Action = action,
                Outcome = outcome,
                Detail = Truncate(detail, 2000),
                PrevHash = last?.Hash ?? new string('0', 96)
            };
            ev.Hash = ComputeHash(ev);
            db.AuditEvents.Add(ev);
            await db.SaveChangesAsync(CancellationToken.None);
        }
        finally
        {
            Gate.Release();
        }
    }

    public static string ComputeHash(AuditEvent ev)
        => Convert.ToHexString(SHA384.HashData(Encoding.UTF8.GetBytes(ev.PrevHash + "\u001e" + ev.Canonical())));

    private static string? Truncate(string? s, int max) => s is null || s.Length <= max ? s : s[..max];
}

public sealed record AuditVerification(bool Intact, long EventsChecked, long? FirstBrokenSequence, string Message);

public static class AuditVerifier
{
    /// <summary>Re-walks the hash chain from the first event.</summary>
    public static async Task<AuditVerification> VerifyAsync(StudioDbContext db, CancellationToken ct = default)
    {
        var prev = new string('0', 96);
        long expected = 1, count = 0;
        await foreach (var ev in db.AuditEvents.AsNoTracking().OrderBy(e => e.Sequence).AsAsyncEnumerable().WithCancellation(ct))
        {
            count++;
            if (ev.Sequence != expected)
                return new AuditVerification(false, count, ev.Sequence, $"gap: expected sequence {expected}, found {ev.Sequence}");
            if (ev.PrevHash != prev)
                return new AuditVerification(false, count, ev.Sequence, "previous-hash link broken");
            if (EfAuditSink.ComputeHash(ev) != ev.Hash)
                return new AuditVerification(false, count, ev.Sequence, "event content was modified");
            prev = ev.Hash;
            expected++;
        }
        return new AuditVerification(true, count, null, count == 0 ? "empty log" : "chain intact");
    }
}
