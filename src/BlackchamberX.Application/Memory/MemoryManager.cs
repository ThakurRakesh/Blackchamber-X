using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Memory;
using BlackchamberX.Domain.Security;

namespace BlackchamberX.Application.Memory;

public sealed record MemoryDecision(MemoryOperation Operation, string Fact, string? TargetId, double Similarity);

/// <summary>
/// Long-term memory pipeline modelled on mem0 (github.com/mem0ai/mem0, Apache-2.0): after each turn
/// it (1) extracts candidate facts from the user's message, (2) retrieves the most similar existing
/// memories, and (3) decides ADD / UPDATE / DELETE / NONE for each fact so memory stays deduplicated
/// and current instead of growing with every message. This port is fully offline and deterministic:
/// fact extraction and the update decision use rules plus embedding similarity rather than an LLM call.
///
/// Every record is scoped to (agent, account) and labelled at the request's effective label, so
/// memory can never move information to a lower classification (no write-down).
/// </summary>
public sealed class MemoryManager
{
    public const double DuplicateThreshold = 0.92;
    public const double UpdateThreshold = 0.70;
    public const double DeleteThreshold = 0.55;

    private static readonly Regex FactCue = new(
        @"^(my|our|i am|i'm|i work|i use|i prefer|i like|i need|we are|we use|we have|we prefer|please remember|remember that|remember|note that|for the record|call me|the [\w\s]{1,40} (is|are|was|uses|has))\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NegationCue = new(
        @"\b(no longer|not anymore|don't|do not|doesn't|isn't|aren't|stopped|forget that|never mind|changed from)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly IMemoryStore _store;
    private readonly IEmbeddingProvider _embedder;

    /// <summary>Creates the memory manager.</summary>
    /// <remarks>How it works: Stores its dependencies (store, embedder). Purpose: Created by dependency injection or by its owner.</remarks>
    public MemoryManager(IMemoryStore store, IEmbeddingProvider embedder)
    {
        _store = store;
        _embedder = embedder;
    }

    /// <summary>mem0 step 1: pull durable, user-stated facts out of a message. Questions and chit-chat are ignored.</summary>
    public static IReadOnlyList<string> ExtractFacts(string userMessage)
    {
        if (string.IsNullOrWhiteSpace(userMessage)) return Array.Empty<string>();
        return Regex.Split(userMessage, @"(?<=[.!?\n])\s+")
            .Select(s => s.Trim().TrimEnd('.', '!'))
            .Where(s => s.Length is >= 8 and <= 300)
            .Where(s => !s.EndsWith('?'))
            .Select(s => Regex.Replace(s, @"^(please remember( that)?|remember( that)?|note that|for the record),?\s*", "", RegexOptions.IgnoreCase))
            .Where(s => FactCue.IsMatch(s) || NegationCue.IsMatch(s) && FactCue.IsMatch(s.Replace("no longer", "").Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>mem0 step 3: choose the operation for one fact given its nearest existing memory.</summary>
    public static MemoryDecision Decide(string fact, RecalledMemory? nearest)
    {
        if (nearest is null) return new MemoryDecision(MemoryOperation.Add, fact, null, 0);

        var sim = nearest.Score;
        var negates = NegationCue.IsMatch(fact) && !NegationCue.IsMatch(nearest.Content);

        if (negates && sim >= DeleteThreshold)
            return new MemoryDecision(MemoryOperation.Delete, fact, nearest.Id, sim);
        if (sim >= DuplicateThreshold)
            return new MemoryDecision(MemoryOperation.None, fact, nearest.Id, sim);
        if (sim >= UpdateThreshold)
            return new MemoryDecision(MemoryOperation.Update, fact, nearest.Id, sim);
        return new MemoryDecision(MemoryOperation.Add, fact, null, sim);
    }

    /// <summary>Run extraction + decision + application for one finished turn.</summary>
    public async Task<IReadOnlyList<MemoryDecision>> ProcessTurnAsync(
        string organizationId, string agentId, string? accountId, string? sessionId,
        string userMessage, SecurityLabel label, CancellationToken ct = default)
    {
        var decisions = new List<MemoryDecision>();
        foreach (var fact in ExtractFacts(userMessage))
        {
            var embedding = await _embedder.EmbedAsync(fact, ct);
            var nearest = (await _store.SearchAsync(agentId, accountId, embedding, 1, label, ct)).FirstOrDefault();
            var decision = Decide(fact, nearest);
            decisions.Add(decision);

            switch (decision.Operation)
            {
                case MemoryOperation.Add:
                    await _store.AddAsync(new MemoryRecord
                    {
                        OrganizationId = organizationId,
                        AgentId = agentId,
                        AccountId = accountId,
                        SessionId = sessionId,
                        Kind = MemoryKind.Fact,
                        Content = fact,
                        ContentSha256 = Sha256(fact),
                        Embedding = embedding,
                        Importance = 0.7,
                        Classification = label.Level,
                        Compartments = label.Compartments.ToList()
                    }, ct);
                    break;
                case MemoryOperation.Update:
                    await _store.UpdateAsync(decision.TargetId!, fact, embedding, ct);
                    break;
                case MemoryOperation.Delete:
                    await _store.DeleteAsync(decision.TargetId!, ct);
                    break;
            }
        }
        return decisions;
    }

    /// <summary>Recalls memories relevant to a query.</summary>
    /// <remarks>How it works: Searches the memory store by embedding within the caller's clearance and returns the top matches. Purpose: Gives agents long-term memory without leaking above clearance.</remarks>
    public async Task<IReadOnlyList<RecalledMemory>> RecallAsync(
        string agentId, string? accountId, float[] query, SecurityLabel label, int topK = 5, CancellationToken ct = default)
        => (await _store.SearchAsync(agentId, accountId, query, topK, label, ct))
            .Where(m => m.Score > 0.2)
            .ToList();

    /// <summary>Hashes a string with SHA-256.</summary>
    /// <remarks>How it works: Returns the hex digest. Purpose: Used to de-duplicate stored memories.</remarks>
    private static string Sha256(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
}
