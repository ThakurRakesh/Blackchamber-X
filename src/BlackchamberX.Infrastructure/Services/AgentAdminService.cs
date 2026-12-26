using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Agents;
using BlackchamberX.Domain.Identity;
using BlackchamberX.Domain.Models;
using BlackchamberX.Domain.Security;
using BlackchamberX.Infrastructure.Persistence;
using BlackchamberX.Infrastructure.Tools;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Infrastructure.Services;

public sealed record AgentSpec(
    string Name,
    string Description,
    string ModelVersionId,
    string Instructions,
    ScopeMode ScopeMode = ScopeMode.EvidenceOnly,
    int MaxOutputTokens = 512,
    double Temperature = 0.2,
    List<string>? AllowedTools = null,
    List<string>? KnowledgeCollectionIds = null,
    List<string>? AllowedDatabaseConnectionIds = null,
    List<string>? AllowedTopics = null,
    List<string>? BlockedTopics = null,
    double MinEvidenceScore = 0.25,
    ClassificationLevel ClassificationCeiling = ClassificationLevel.Unclassified,
    List<string>? Compartments = null,
    int RateLimitPerMinute = 30,
    RetrievalMode RetrievalMode = RetrievalMode.Hybrid,
    bool RewriteQueries = true,
    List<string>? Acronyms = null,
    int ContextTokenBudget = 1500,
    double MmrLambda = 0.75,
    bool EnableReAct = false,
    int MaxToolSteps = 4,
    string? OutputSchemaJson = null,
    int StructuredOutputRetries = 2);

public sealed record ResolvedAgent(Agent Agent, AgentVersion Version, ModelVersion Model);

/// <summary>Agent authoring. Every new version is checked against what its author may grant.</summary>
public sealed class AgentAdminService
{
    private readonly StudioDbContext _db;
    private readonly IAuditSink _audit;
    private readonly IEnumerable<BlackchamberX.Application.Skills.ITool> _tools;

    /// <summary>Creates the agent admin service.</summary>
    /// <remarks>How it works: Stores its dependencies (db, audit, tools). Purpose: Created by dependency injection or by its owner.</remarks>
    public AgentAdminService(StudioDbContext db, IAuditSink audit, IEnumerable<BlackchamberX.Application.Skills.ITool> tools)
    {
        _db = db;
        _audit = audit;
        _tools = tools;
    }

    /// <summary>Creates an agent and its first version.</summary>
    /// <remarks>How it works: Checks the author's rights and builds the version with scope, tools and knowledge. Purpose: Agent builder.</remarks>
    public async Task<ResolvedAgent> CreateAsync(StudioPrincipal caller, AgentSpec spec, CancellationToken ct = default)
    {
        if (!caller.Account.CanAuthorAgents) throw StudioException.Forbidden("this account cannot author agents");
        var slug = Agent.ToSlug(spec.Name);
        if (string.IsNullOrEmpty(slug)) throw StudioException.BadRequest("agent name is required");
        if (await _db.Agents.AnyAsync(a => a.OrganizationId == caller.OrganizationId && a.Slug == slug, ct))
            throw StudioException.BadRequest($"an agent named '{slug}' already exists");

        var agent = new Agent
        {
            OrganizationId = caller.OrganizationId,
            Name = spec.Name.Trim(),
            Slug = slug,
            Description = spec.Description,
            OwnerAccountId = caller.AccountId
        };
        _db.Agents.Add(agent);
        var version = await BuildVersionAsync(caller, agent, spec, 1, ct);
        agent.CurrentVersionId = version.Id;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Agent", "Create", "Success", $"{slug} v1 ceiling={version.Ceiling.Marking}", caller.AccountId, agent.Id, caller.OrganizationId, ct);
        return new ResolvedAgent(agent, version, await _db.ModelVersions.FirstAsync(m => m.Id == version.ModelVersionId, ct));
    }

    /// <summary>Edits create a new immutable version; the old one stays for audit and rollback.</summary>
    public async Task<ResolvedAgent> UpdateAsync(StudioPrincipal caller, string agentId, AgentSpec spec, CancellationToken ct = default)
    {
        var agent = await GetOwnedAsync(caller, agentId, ct);
        var next = await _db.AgentVersions.Where(v => v.AgentId == agent.Id).MaxAsync(v => v.VersionNo, ct) + 1;
        var version = await BuildVersionAsync(caller, agent, spec, next, ct);
        agent.CurrentVersionId = version.Id;
        agent.Description = spec.Description;
        agent.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Agent", "NewVersion", "Success", $"{agent.Slug} v{next}", caller.AccountId, agent.Id, caller.OrganizationId, ct);
        return new ResolvedAgent(agent, version, await _db.ModelVersions.FirstAsync(m => m.Id == version.ModelVersionId, ct));
    }

    /// <summary>Publishes or unpublishes an agent.</summary>
    /// <remarks>How it works: Owned by the caller's organisation; audited. Purpose: Release control.</remarks>
    public async Task PublishAsync(StudioPrincipal caller, string agentId, bool publish, CancellationToken ct = default)
    {
        var agent = await GetOwnedAsync(caller, agentId, ct);
        var version = await _db.AgentVersions.FirstAsync(v => v.Id == agent.CurrentVersionId, ct);
        var model = await _db.ModelVersions.FirstAsync(m => m.Id == version.ModelVersionId, ct);
        if (publish && !model.Promoted) throw StudioException.BadRequest("the agent's model version has not been promoted");
        version.IsPublished = publish;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Agent", publish ? "Publish" : "Unpublish", "Success", agent.Slug, caller.AccountId, agent.Id, caller.OrganizationId, ct);
    }

    /// <summary>Enables or disables an agent.</summary>
    /// <remarks>How it works: Owned by the caller's organisation; audited. Purpose: Kill switch.</remarks>
    public async Task SetDisabledAsync(StudioPrincipal caller, string agentId, bool disabled, CancellationToken ct = default)
    {
        var agent = await GetOwnedAsync(caller, agentId, ct);
        agent.Disabled = disabled;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Agent", disabled ? "Disable" : "Enable", "Success", agent.Slug, caller.AccountId, agent.Id, caller.OrganizationId, ct);
    }

    /// <summary>
    /// Resolves an agent by slug or id for chat. The owner and admins may use drafts; everyone else
    /// only published, enabled agents. API keys restricted to certain agents are honoured.
    /// </summary>
    public async Task<ResolvedAgent> ResolveForChatAsync(StudioPrincipal caller, string nameOrId, CancellationToken ct = default)
    {
        var key = nameOrId.Trim();
        var slug = key.EndsWith(":latest", StringComparison.OrdinalIgnoreCase) ? key[..^7] : key;
        var agent = await _db.Agents.AsNoTracking().FirstOrDefaultAsync(
                        a => a.OrganizationId == caller.OrganizationId && (a.Slug == slug || a.Id == slug), ct)
                    ?? throw StudioException.NotFound($"model '{nameOrId}' not found");

        if (caller.ApiKey is { AgentIds.Count: > 0 } k && !k.AgentIds.Contains(agent.Id))
            throw StudioException.Forbidden("this API key is not authorized for that agent");
        if (agent.Disabled) throw StudioException.Forbidden("agent is disabled");

        var version = await _db.AgentVersions.AsNoTracking().FirstAsync(v => v.Id == agent.CurrentVersionId, ct);
        var isOwner = agent.OwnerAccountId == caller.AccountId || caller.IsPrivileged;
        if (!version.IsPublished && !isOwner) throw StudioException.NotFound($"model '{nameOrId}' not found");
        if (caller.Account.AccountType == AccountType.Guest && version.ClassificationCeiling > ClassificationLevel.Unclassified)
            throw StudioException.Forbidden("guests may only use unclassified agents");

        var model = await _db.ModelVersions.AsNoTracking().FirstAsync(m => m.Id == version.ModelVersionId, ct);
        return new ResolvedAgent(agent, version, model);
    }

    /// <summary>Agents the caller may chat with (exposed as models on /api/tags and /v1/models).</summary>
    public async Task<IReadOnlyList<ResolvedAgent>> ListUsableAsync(StudioPrincipal caller, CancellationToken ct = default)
    {
        var agents = await _db.Agents.AsNoTracking().Where(a => a.OrganizationId == caller.OrganizationId && !a.Disabled).ToListAsync(ct);
        var result = new List<ResolvedAgent>();
        foreach (var a in agents)
        {
            try { result.Add(await ResolveForChatAsync(caller, a.Id, ct)); }
            catch (StudioException) { /* not usable by this caller */ }
        }
        return result;
    }

    /// <summary>Loads an agent owned by the caller's organisation.</summary>
    /// <remarks>How it works: 404 when not found. Purpose: Tenant isolation.</remarks>
    private async Task<Agent> GetOwnedAsync(StudioPrincipal caller, string agentId, CancellationToken ct)
    {
        var agent = await _db.Agents.FirstOrDefaultAsync(a => a.Id == agentId && a.OrganizationId == caller.OrganizationId, ct)
                    ?? throw StudioException.NotFound("agent not found");
        if (agent.OwnerAccountId != caller.AccountId && !caller.IsPrivileged) throw StudioException.Forbidden("not the agent owner");
        return agent;
    }

    /// <summary>Builds a new agent version from a spec.</summary>
    /// <remarks>How it works: Checks the model and collections are allowed and copies scope settings. Purpose: Versioned agents.</remarks>
    private async Task<AgentVersion> BuildVersionAsync(StudioPrincipal caller, Agent agent, AgentSpec spec, int versionNo, CancellationToken ct)
    {
        var model = await _db.ModelVersions.AsNoTracking()
                        .FirstOrDefaultAsync(m => m.Id == spec.ModelVersionId && m.OrganizationId == caller.OrganizationId, ct)
                    ?? throw StudioException.BadRequest("model version not found");
        if (model.ValidationStatus != ValidationStatus.Valid) throw StudioException.BadRequest("model version is not valid");

        var version = new AgentVersion
        {
            OrganizationId = caller.OrganizationId,
            AgentId = agent.Id,
            VersionNo = versionNo,
            ModelVersionId = model.Id,
            Instructions = spec.Instructions,
            ScopeMode = spec.ScopeMode,
            MaxOutputTokens = Math.Clamp(spec.MaxOutputTokens, 1, 8192),
            Temperature = Math.Clamp(spec.Temperature, 0, 2),
            AllowedTools = spec.AllowedTools ?? new(),
            KnowledgeCollectionIds = spec.KnowledgeCollectionIds ?? new(),
            AllowedDatabaseConnectionIds = spec.AllowedDatabaseConnectionIds ?? new(),
            AllowedTopics = spec.AllowedTopics ?? new(),
            BlockedTopics = spec.BlockedTopics ?? new(),
            MinEvidenceScore = Math.Clamp(spec.MinEvidenceScore, 0, 1),
            ClassificationCeiling = spec.ClassificationCeiling,
            Compartments = SecurityLabel.Normalize(spec.Compartments).ToList(),
            RateLimitPerMinute = Math.Clamp(spec.RateLimitPerMinute, 1, 10_000),
            RetrievalMode = spec.RetrievalMode,
            RewriteQueries = spec.RewriteQueries,
            Acronyms = spec.Acronyms ?? new(),
            ContextTokenBudget = Math.Clamp(spec.ContextTokenBudget, 64, 32_000),
            MmrLambda = Math.Clamp(spec.MmrLambda, 0, 1),
            EnableReAct = spec.EnableReAct,
            MaxToolSteps = Math.Clamp(spec.MaxToolSteps, 1, 10),
            OutputSchemaJson = string.IsNullOrWhiteSpace(spec.OutputSchemaJson) ? null : spec.OutputSchemaJson,
            StructuredOutputRetries = Math.Clamp(spec.StructuredOutputRetries, 0, 5)
        };
        if (version.OutputSchemaJson is not null)
        {
            try { _ = System.Text.Json.Nodes.JsonNode.Parse(version.OutputSchemaJson); }
            catch (System.Text.Json.JsonException) { throw StudioException.BadRequest("OutputSchemaJson is not valid JSON"); }
        }

        // what may this author grant? tools: all built-ins for privileged, non-SQL for users;
        // knowledge/connections: those in the org that the author can read
        var installed = _tools.Select(t => t.Name).ToArray();
        var grantableTools = caller.IsPrivileged ? installed : installed.Where(t => !ToolNames.PrivilegedOnly.Contains(t)).ToArray();
        var collections = await _db.Collections.AsNoTracking().Where(c => c.OrganizationId == caller.OrganizationId).ToListAsync(ct);
        var connections = await _db.DatabaseConnections.AsNoTracking().Where(c => c.OrganizationId == caller.OrganizationId).ToListAsync(ct);
        var readableCollections = collections.Where(c => MandatoryAccess.CanRead(caller.Clearance, c.Label)).Select(c => c.Id).ToList();
        var readableConnections = connections.Where(c => MandatoryAccess.CanRead(caller.Clearance, c.Label)).Select(c => c.Id).ToList();

        var decision = AgentScopePolicy.ValidateAuthoredScope(version, grantableTools, readableCollections, readableConnections, caller.Clearance);
        if (!decision.Allowed)
        {
            await _audit.WriteAsync("Agent", "AuthorScope", "Denied", decision.Reason, caller.AccountId, agent.Id, caller.OrganizationId, ct);
            throw StudioException.Forbidden(decision.Reason);
        }
        if (!version.Ceiling.Dominates(model.Label))
            throw StudioException.BadRequest($"model label {model.Label.Marking} exceeds the agent ceiling {version.Ceiling.Marking}");
        if (version.ScopeMode == ScopeMode.EvidenceOnly && version.KnowledgeCollectionIds.Count == 0
            && version.AllowedTools.Count == 0)
            throw StudioException.BadRequest("an evidence-only agent needs at least one knowledge collection or tool");

        _db.AgentVersions.Add(version);
        return version;
    }
}
