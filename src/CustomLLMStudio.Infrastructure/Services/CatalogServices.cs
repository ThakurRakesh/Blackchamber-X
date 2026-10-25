using System.Security.Cryptography;
using CustomLLMStudio.Application.Abstractions;
using CustomLLMStudio.Domain.Data;
using CustomLLMStudio.Domain.Knowledge;
using CustomLLMStudio.Domain.Models;
using CustomLLMStudio.Domain.Security;
using CustomLLMStudio.Infrastructure.Persistence;
using CustomLLMStudio.Infrastructure.Tools;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CustomLLMStudio.Infrastructure.Services;

/// <summary>Knowledge collections and document ingestion, with label checks on every write.</summary>
public sealed class KnowledgeService
{
    private readonly StudioDbContext _db;
    private readonly IIngestionPipeline _pipeline;
    private readonly IVectorStore _vectors;
    private readonly IAuditSink _audit;

    public KnowledgeService(StudioDbContext db, IIngestionPipeline pipeline, IVectorStore vectors, IAuditSink audit)
    {
        _db = db;
        _pipeline = pipeline;
        _vectors = vectors;
        _audit = audit;
    }

    public async Task<KnowledgeCollection> CreateCollectionAsync(StudioPrincipal caller, string name, ClassificationLevel level,
        List<string>? compartments, CancellationToken ct = default)
    {
        if (!caller.Account.CanAuthorAgents) throw StudioException.Forbidden("this account cannot create collections");
        var label = SecurityLabel.Of(level, compartments);
        if (!caller.Clearance.Dominates(label)) throw StudioException.Forbidden("collection label exceeds your clearance");
        var c = new KnowledgeCollection
        {
            OrganizationId = caller.OrganizationId,
            OwnerAccountId = caller.AccountId,
            Name = name.Trim(),
            Classification = label.Level,
            Compartments = label.Compartments.ToList(),
            ActiveVersion = 1
        };
        _db.Collections.Add(c);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Data", "CollectionCreate", "Success", $"{c.Name} {label.Marking}", caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        return c;
    }

    public async Task<IReadOnlyList<KnowledgeCollection>> ListAsync(StudioPrincipal caller, CancellationToken ct = default)
        => (await _db.Collections.AsNoTracking().Where(c => c.OrganizationId == caller.OrganizationId).ToListAsync(ct))
            .Where(c => MandatoryAccess.CanRead(caller.Clearance, c.Label)).ToList();

    /// <summary>Adds a document. Its label must be dominated by both the collection and the uploader's clearance.</summary>
    public async Task<Document> AddDocumentAsync(StudioPrincipal caller, string collectionId, string sourceName, string text,
        ClassificationLevel? level, List<string>? compartments, CancellationToken ct = default)
    {
        var collection = await _db.Collections.FirstOrDefaultAsync(c => c.Id == collectionId && c.OrganizationId == caller.OrganizationId, ct)
                         ?? throw StudioException.NotFound("collection not found");
        if (!MandatoryAccess.CanRead(caller.Clearance, collection.Label)) throw StudioException.NotFound("collection not found");
        if (collection.OwnerAccountId != caller.AccountId && !caller.IsPrivileged) throw StudioException.Forbidden("not the collection owner");

        var label = SecurityLabel.Of(level ?? collection.Classification, compartments ?? collection.Compartments);
        if (!collection.Label.Dominates(label)) throw StudioException.BadRequest($"document label {label.Marking} exceeds collection label {collection.Label.Marking}");
        if (!caller.Clearance.Dominates(label)) throw StudioException.Forbidden("document label exceeds your clearance");

        var doc = await _pipeline.IngestAsync(new IngestionRequest(collection.Id, caller.OrganizationId, sourceName, text, label, collection.ActiveVersion), ct);
        if (await _db.Documents.AnyAsync(d => d.CollectionId == collection.Id && d.ContentSha384 == doc.ContentSha384, ct))
        {
            if (doc.Status == DocumentStatus.Processed) await _vectors.DeleteDocumentAsync(doc.Id, ct);
            throw StudioException.BadRequest("an identical document is already in this collection");
        }
        _db.Documents.Add(doc);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Data", "DocumentIngest", doc.Status == DocumentStatus.Processed ? "Success" : "Failure",
            $"{sourceName} {label.Marking} chunks={doc.ChunkCount} status={doc.Status} {doc.StatusReason}",
            caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        return doc;
    }

    public async Task<IReadOnlyList<Document>> ListDocumentsAsync(StudioPrincipal caller, string collectionId, CancellationToken ct = default)
        => (await _db.Documents.AsNoTracking().Where(d => d.CollectionId == collectionId && d.OrganizationId == caller.OrganizationId).ToListAsync(ct))
            .Where(d => MandatoryAccess.CanRead(caller.Clearance, d.Label)).ToList();

    public async Task DeleteDocumentAsync(StudioPrincipal caller, string documentId, CancellationToken ct = default)
    {
        var doc = await _db.Documents.FirstOrDefaultAsync(d => d.Id == documentId && d.OrganizationId == caller.OrganizationId, ct)
                  ?? throw StudioException.NotFound("document not found");
        var collection = await _db.Collections.FirstAsync(c => c.Id == doc.CollectionId, ct);
        if (collection.OwnerAccountId != caller.AccountId && !caller.IsPrivileged) throw StudioException.Forbidden("not the collection owner");
        await _vectors.DeleteDocumentAsync(doc.Id, ct);
        _db.Documents.Remove(doc);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Data", "DocumentDelete", "Success", doc.SourceUri, caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
    }
}

/// <summary>Model registry: Ollama tags, imported files and trained outputs.</summary>
public sealed class ModelService
{
    private readonly StudioDbContext _db;
    private readonly IModelValidator _validator;
    private readonly IAuditSink _audit;

    public ModelService(StudioDbContext db, IModelValidator validator, IAuditSink audit)
    {
        _db = db;
        _validator = validator;
        _audit = audit;
    }

    public async Task<IReadOnlyList<(ModelArtifact Artifact, ModelVersion Version)>> ListAsync(StudioPrincipal caller, CancellationToken ct = default)
    {
        var artifacts = await _db.ModelArtifacts.AsNoTracking().Where(a => a.OrganizationId == caller.OrganizationId).ToListAsync(ct);
        var versions = await _db.ModelVersions.AsNoTracking().Where(v => v.OrganizationId == caller.OrganizationId).ToListAsync(ct);
        return versions.Where(v => MandatoryAccess.CanRead(caller.Clearance, v.Label))
            .Select(v => (artifacts.First(a => a.Id == v.ModelArtifactId), v)).ToList();
    }

    /// <summary>Registers a model already pulled into the local Ollama server (e.g. "llama3.2:3b").</summary>
    public async Task<ModelVersion> RegisterOllamaAsync(StudioPrincipal caller, string tag, string purpose, CancellationToken ct = default)
    {
        if (!caller.IsPrivileged) throw StudioException.Forbidden("only administrators register base models");
        if (string.IsNullOrWhiteSpace(tag) || tag.Any(char.IsWhiteSpace)) throw StudioException.BadRequest("invalid Ollama tag");
        var (artifact, version) = NewVersion(caller, tag, purpose, RuntimeNames.Ollama, ModelFormat.OllamaTag, tag);
        version.ValidationStatus = ValidationStatus.Valid;
        version.Promoted = true;
        _db.ModelArtifacts.Add(artifact);
        _db.ModelVersions.Add(version);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Model", "RegisterOllama", "Success", tag, caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        return version;
    }

    /// <summary>Imports a model file from disk after validation (format sniffing + SHA-512). Promotion is a separate step.</summary>
    public async Task<ModelVersion> ImportFileAsync(StudioPrincipal caller, string path, string name, string purpose, CancellationToken ct = default)
    {
        if (!caller.IsPrivileged) throw StudioException.Forbidden("only administrators import models");
        var validated = await _validator.ValidateAsync(path, caller.OrganizationId, ct);
        var runtime = validated.Format == ModelFormat.NativeGpt ? RuntimeNames.Native : RuntimeNames.Ollama;
        var (artifact, version) = NewVersion(caller, name, purpose, runtime, validated.Format, path);
        version.Sha512 = validated.Sha512;
        version.FileSizeBytes = validated.FileSizeBytes;
        version.EstimatedRamBytes = validated.EstimatedRamBytes;
        version.ValidationStatus = validated.ValidationStatus;
        version.ValidationError = validated.ValidationError;
        _db.ModelArtifacts.Add(artifact);
        _db.ModelVersions.Add(version);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Model", "Import", validated.ValidationStatus == ValidationStatus.Valid ? "Success" : "Failure",
            $"{name} {validated.Format} {validated.ValidationError}", caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        return version;
    }

    public async Task PromoteImportedAsync(StudioPrincipal caller, string versionId, CancellationToken ct = default)
    {
        if (!caller.IsPrivileged) throw StudioException.Forbidden("only administrators promote models");
        var v = await _db.ModelVersions.FirstOrDefaultAsync(m => m.Id == versionId && m.OrganizationId == caller.OrganizationId, ct)
                ?? throw StudioException.NotFound("model version not found");
        var artifact = await _db.ModelArtifacts.FirstAsync(a => a.Id == v.ModelArtifactId, ct);
        if (artifact.IsTrained) throw StudioException.BadRequest("trained models are promoted through training-job approval (two-person rule)");
        if (v.ValidationStatus != ValidationStatus.Valid) throw StudioException.BadRequest("only valid models can be promoted");
        v.Promoted = true;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Model", "Promote", "Success", artifact.Name, caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
    }

    internal static (ModelArtifact, ModelVersion) NewVersion(StudioPrincipal caller, string name, string purpose, string runtime, ModelFormat format, string reference)
    {
        var artifact = new ModelArtifact { OrganizationId = caller.OrganizationId, Name = name, Purpose = purpose };
        var version = new ModelVersion
        {
            OrganizationId = caller.OrganizationId,
            ModelArtifactId = artifact.Id,
            VersionNo = 1,
            Runtime = runtime,
            Format = format,
            FilePath = reference
        };
        return (artifact, version);
    }
}

/// <summary>Read-only database connections and approved query templates.</summary>
public sealed class DatabaseService
{
    private readonly StudioDbContext _db;
    private readonly ISecretProtector _secrets;
    private readonly IAuditSink _audit;

    public DatabaseService(StudioDbContext db, ISecretProtector secrets, IAuditSink audit)
    {
        _db = db;
        _secrets = secrets;
        _audit = audit;
    }

    public async Task<DatabaseConnection> RegisterSqliteAsync(StudioPrincipal caller, string name, string filePath,
        ClassificationLevel level, List<string>? compartments, CancellationToken ct = default)
    {
        if (!caller.IsPrivileged) throw StudioException.Forbidden("only administrators register databases");
        var label = SecurityLabel.Of(level, compartments);
        if (!caller.Clearance.Dominates(label)) throw StudioException.Forbidden("database label exceeds your clearance");
        if (!File.Exists(filePath)) throw StudioException.BadRequest("database file not found");

        var cs = new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(filePath), Mode = SqliteOpenMode.ReadOnly }.ToString();
        await using (var probe = new SqliteConnection(cs)) await probe.OpenAsync(ct);   // validate it opens read-only

        var conn = new DatabaseConnection
        {
            OrganizationId = caller.OrganizationId,
            OwnerAccountId = caller.AccountId,
            Name = name,
            Provider = DatabaseProvider.Sqlite,
            ProtectedConnectionString = _secrets.Protect(cs),
            Classification = label.Level,
            Compartments = label.Compartments.ToList()
        };
        _db.DatabaseConnections.Add(conn);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Data", "DatabaseRegister", "Success", $"{name} {label.Marking}", caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        return conn;
    }

    public async Task<QueryTemplate> AddTemplateAsync(StudioPrincipal caller, string connectionId, string name, string description,
        string sql, List<string>? parameters, int maxRows, CancellationToken ct = default)
    {
        if (!caller.IsPrivileged) throw StudioException.Forbidden("only administrators approve query templates");
        _ = await _db.DatabaseConnections.FirstOrDefaultAsync(c => c.Id == connectionId && c.OrganizationId == caller.OrganizationId, ct)
            ?? throw StudioException.NotFound("connection not found");
        if (!SqlTemplateTool.IsSafeSelect(sql)) throw StudioException.BadRequest("templates must be a single read-only SELECT");
        var ps = parameters ?? new List<string>();
        foreach (var p in ps)
            if (!sql.Contains("$" + p, StringComparison.Ordinal)) throw StudioException.BadRequest($"parameter ${p} is not used in the SQL");
        var t = new QueryTemplate
        {
            OrganizationId = caller.OrganizationId,
            ConnectionId = connectionId,
            Name = name.Trim().Replace(' ', '_').ToLowerInvariant(),
            Description = description,
            Sql = sql,
            Parameters = ps,
            MaxRows = Math.Clamp(maxRows, 1, 1000)
        };
        _db.QueryTemplates.Add(t);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Data", "TemplateApprove", "Success", t.Name, caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        return t;
    }

    public async Task<IReadOnlyList<DatabaseConnection>> ListAsync(StudioPrincipal caller, CancellationToken ct = default)
        => (await _db.DatabaseConnections.AsNoTracking().Where(c => c.OrganizationId == caller.OrganizationId).ToListAsync(ct))
            .Where(c => MandatoryAccess.CanRead(caller.Clearance, c.Label)).ToList();
}

internal static class FileHash
{
    public static async Task<string> Sha384Async(string path, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA384.HashDataAsync(fs, ct));
    }
}
