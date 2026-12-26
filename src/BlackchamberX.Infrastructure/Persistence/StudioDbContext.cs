using System.Text.Json;
using BlackchamberX.Domain.Agents;
using BlackchamberX.Domain.Audit;
using BlackchamberX.Domain.Data;
using BlackchamberX.Domain.Identity;
using BlackchamberX.Domain.Inbox;
using BlackchamberX.Domain.Knowledge;
using BlackchamberX.Domain.Memory;
using BlackchamberX.Domain.Models;
using BlackchamberX.Domain.Operations;
using BlackchamberX.Domain.Pipelines;
using BlackchamberX.Domain.Training;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BlackchamberX.Infrastructure.Persistence;

public sealed class StudioDbContext : DbContext
{
    /// <summary>Creates the studio db context.</summary>
    /// <remarks>How it works: Stores its dependencies (options, options). Purpose: Created by dependency injection or by its owner.</remarks>
    public StudioDbContext(DbContextOptions<StudioDbContext> options) : base(options) { }

    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<ModelArtifact> ModelArtifacts => Set<ModelArtifact>();
    public DbSet<ModelVersion> ModelVersions => Set<ModelVersion>();
    public DbSet<Agent> Agents => Set<Agent>();
    public DbSet<AgentVersion> AgentVersions => Set<AgentVersion>();
    public DbSet<KnowledgeCollection> Collections => Set<KnowledgeCollection>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<KnowledgeChunk> Chunks => Set<KnowledgeChunk>();
    public DbSet<MemoryRecord> Memories => Set<MemoryRecord>();
    public DbSet<TrainingDataset> Datasets => Set<TrainingDataset>();
    public DbSet<TrainingJob> TrainingJobs => Set<TrainingJob>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<Approval> Approvals => Set<Approval>();
    public DbSet<DatabaseConnection> DatabaseConnections => Set<DatabaseConnection>();
    public DbSet<QueryTemplate> QueryTemplates => Set<QueryTemplate>();
    public DbSet<Pipeline> Pipelines => Set<Pipeline>();
    public DbSet<InferenceRecord> InferenceRecords => Set<InferenceRecord>();
    public DbSet<EvaluationRun> EvaluationRuns => Set<EvaluationRun>();
    public DbSet<CodeSymbol> CodeSymbols => Set<CodeSymbol>();
    public DbSet<CodeEdge> CodeEdges => Set<CodeEdge>();
    public DbSet<CodeIndexedFile> CodeIndexedFiles => Set<CodeIndexedFile>();
    public DbSet<PersonaTemplate> Personas => Set<PersonaTemplate>();
    public DbSet<ConversationSession> ConversationSessions => Set<ConversationSession>();
    public DbSet<ConversationMessage> ConversationMessages => Set<ConversationMessage>();

    /// <summary>Configures the database model.</summary>
    /// <remarks>How it works: Keys, indexes, converters (embeddings, lists, labels) and relationships. Purpose: EF Core schema.</remarks>
    protected override void OnModelCreating(ModelBuilder b)
    {
        var floats = new ValueConverter<float[], byte[]>(
            v => FloatsToBytes(v),
            v => BytesToFloats(v));
        var floatsCompare = new ValueComparer<float[]>(
            (a, c) => a!.SequenceEqual(c!), a => a.Length, a => a.ToArray());

        var strings = new ValueConverter<List<string>, string>(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>());
        var stringsCompare = new ValueComparer<List<string>>(
            (a, c) => a!.SequenceEqual(c!), a => a.Aggregate(0, (h, s) => HashCode.Combine(h, s.GetHashCode())), a => a.ToList());

        void StringList<T>(System.Linq.Expressions.Expression<Func<T, List<string>>> prop) where T : class
            => b.Entity<T>().Property(prop).HasConversion(strings, stringsCompare);

        b.Entity<Account>().HasIndex(a => a.Email).IsUnique();
        StringList<Account>(a => a.Compartments);
        b.Entity<Account>().Ignore(a => a.ClearanceLabel);

        b.Entity<ApiKey>().HasIndex(k => k.SecretSha384).IsUnique();
        StringList<ApiKey>(k => k.AgentIds);
        b.Entity<Session>().HasIndex(s => s.TokenSha384).IsUnique();

        b.Entity<ModelVersion>().HasIndex(m => m.Sha512);

        b.Entity<Agent>().HasIndex(a => new { a.OrganizationId, a.Slug }).IsUnique();
        StringList<AgentVersion>(a => a.AllowedTools);
        StringList<AgentVersion>(a => a.KnowledgeCollectionIds);
        StringList<AgentVersion>(a => a.AllowedDatabaseConnectionIds);
        StringList<AgentVersion>(a => a.AllowedTopics);
        StringList<AgentVersion>(a => a.BlockedTopics);
        StringList<AgentVersion>(a => a.Compartments);
        StringList<AgentVersion>(a => a.Acronyms);
        StringList<Pipeline>(p => p.AgentIds);
        StringList<Pipeline>(p => p.StepPrompts);
        b.Entity<Pipeline>().HasIndex(p => new { p.OrganizationId, p.Slug }).IsUnique();
        b.Entity<InferenceRecord>().HasIndex(r => new { r.OrganizationId, r.CreatedUtc });
        b.Entity<InferenceRecord>().HasIndex(r => r.AgentId);
        b.Entity<AgentVersion>().Ignore(a => a.Ceiling);
        b.Entity<AgentVersion>().Ignore(a => a.RestrictToScope);
        b.Entity<AgentVersion>().HasIndex(a => new { a.AgentId, a.VersionNo }).IsUnique();

        StringList<KnowledgeCollection>(c => c.Compartments);
        b.Entity<KnowledgeCollection>().Ignore(c => c.Label);
        StringList<Document>(d => d.Compartments);
        b.Entity<Document>().Ignore(d => d.Label);
        b.Entity<Document>().HasIndex(d => new { d.CollectionId, d.ContentSha384 }).IsUnique();

        b.Entity<KnowledgeChunk>().Property(c => c.Embedding).HasConversion(floats, floatsCompare);
        StringList<KnowledgeChunk>(c => c.Compartments);
        b.Entity<KnowledgeChunk>().Ignore(c => c.Label);
        b.Entity<KnowledgeChunk>().HasIndex(c => new { c.CollectionId, c.Classification });

        b.Entity<MemoryRecord>().Property(m => m.Embedding).HasConversion(floats, floatsCompare);
        StringList<MemoryRecord>(m => m.Compartments);
        b.Entity<MemoryRecord>().Ignore(m => m.Label);
        b.Entity<MemoryRecord>().HasIndex(m => new { m.AgentId, m.AccountId });

        StringList<TrainingDataset>(d => d.Compartments);
        b.Entity<TrainingDataset>().Ignore(d => d.Label);

        StringList<DatabaseConnection>(d => d.Compartments);
        b.Entity<DatabaseConnection>().Ignore(d => d.Label);
        StringList<QueryTemplate>(q => q.Parameters);

        b.Entity<AuditEvent>().HasIndex(e => e.Sequence).IsUnique();
        b.Entity<AuditEvent>().HasIndex(e => e.CreatedUtc);

        StringList<ModelVersion>(m => m.Compartments);
        b.Entity<ModelVersion>().Ignore(m => m.Label);
    }

    /// <summary>Packs floats into bytes.</summary>
    /// <remarks>How it works: Copies the float array. Purpose: Stores embeddings compactly.</remarks>
    private static byte[] FloatsToBytes(float[] v)
    {
        var bytes = new byte[v.Length * 4];
        Buffer.BlockCopy(v, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    /// <summary>Unpacks bytes into floats.</summary>
    /// <remarks>How it works: Copies back to a float array. Purpose: Reads embeddings.</remarks>
    private static float[] BytesToFloats(byte[] v)
    {
        var f = new float[v.Length / 4];
        Buffer.BlockCopy(v, 0, f, 0, v.Length);
        return f;
    }
}
