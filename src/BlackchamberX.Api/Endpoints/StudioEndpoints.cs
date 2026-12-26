using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Agents;
using BlackchamberX.Domain.Identity;
using BlackchamberX.Domain.Inbox;
using BlackchamberX.Infrastructure.Knowledge;
using BlackchamberX.Domain.Security;
using BlackchamberX.Domain.Training;
using BlackchamberX.Infrastructure;
using BlackchamberX.Infrastructure.Audit;
using BlackchamberX.Infrastructure.Persistence;
using BlackchamberX.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Api.Endpoints;

public sealed record LoginDto(string Email, string Password);
public sealed record ApiKeyDto(string Name, int? DaysValid, List<string>? AgentIds);
public sealed record CollectionDto(string Name, ClassificationLevel Classification = ClassificationLevel.Unclassified, List<string>? Compartments = null);
public sealed record DocumentDto(string SourceName, string Text, ClassificationLevel? Classification = null, List<string>? Compartments = null);
public sealed record OllamaModelDto(string Tag, string Purpose = "");
public sealed record ImportModelDto(string Path, string Name, string Purpose = "");
public sealed record ReviewDto(bool Approve, string? Comment);
public sealed record DatabaseDto(string Name, string FilePath, ClassificationLevel Classification = ClassificationLevel.Unclassified, List<string>? Compartments = null);
public sealed record TemplateDto(string Name, string Description, string Sql, List<string>? Parameters, int MaxRows = 100);
public sealed record StudioChatDto(string Agent, List<ChatTurn> Messages, string? SessionId, int? MaxTokens, double? Temperature);
public sealed record ImportPersonaDto(string Markdown);
public sealed record InstallPersonaDto(string ModelVersionId, List<string>? KnowledgeCollectionIds = null);

public static class StudioEndpoints
{
    /// <summary>Maps the core Studio endpoints.</summary>
    /// <remarks>How it works: Registers routes for auth, accounts, agents, chat, knowledge, training, models, inbox and audit. Purpose: The main API behind the web console and desktop app.</remarks>
    public static void MapStudioEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/studio");

        // ---------------------------------------------------------------- public
        g.MapGet("/about", (BootstrapOptions boot) => Results.Json(new
        {
            product = "Blackchamber-X",
            company = boot.OrganizationName,
            motto = boot.Motto,
            version = CompatEndpoints.Version
        }));

        g.MapGet("/health", async (IRuntimeRouter runtimes, CancellationToken ct) =>
        {
            var list = new List<object>();
            foreach (var r in runtimes.All) list.Add(new { runtime = r.Name, available = await r.IsAvailableAsync(ct) });
            return Results.Json(new { status = "ok", runtimes = list });
        });

        // ---------------------------------------------------------------- auth
        g.MapPost("/auth/login", async (LoginDto dto, AuthService auth, CancellationToken ct) =>
        {
            var (token, expires, account) = await auth.LoginAsync(dto.Email, dto.Password, ct);
            return Results.Json(new { token, expires, account = AccountView(account) });
        });
        g.MapPost("/auth/logout", async (HttpContext ctx, AuthService auth) =>
        {
            var header = ctx.Request.Headers.Authorization.ToString();
            if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) await auth.LogoutAsync(header[7..], ctx.RequestAborted);
            return Results.NoContent();
        });
        g.MapGet("/me", (HttpContext ctx) => Results.Json(AccountView(ctx.Principal().Account)));

        g.MapPost("/accounts", async (HttpContext ctx, CreateAccountRequest dto, AuthService auth) =>
            Results.Json(AccountView(await auth.CreateAccountAsync(ctx.Principal(), dto, ctx.RequestAborted))));
        g.MapGet("/accounts", async (HttpContext ctx, StudioDbContext db) =>
        {
            var p = ctx.Principal();
            if (!p.IsPrivileged) throw StudioException.Forbidden("administrators only");
            var list = await db.Accounts.AsNoTracking().Where(a => a.OrganizationId == p.OrganizationId).ToListAsync(ctx.RequestAborted);
            return Results.Json(list.Select(AccountView));
        });

        g.MapPost("/apikeys", async (HttpContext ctx, ApiKeyDto dto, AuthService auth) =>
        {
            var (secret, key) = await auth.CreateApiKeyAsync(ctx.Principal(), dto.Name, dto.DaysValid, dto.AgentIds, ctx.RequestAborted);
            return Results.Json(new { key.Id, key.Name, key.Prefix, key.ExpiresUtc, secret, note = "store this secret now; it is not shown again" });
        });
        g.MapGet("/apikeys", async (HttpContext ctx, StudioDbContext db) =>
        {
            var p = ctx.Principal();
            var keys = await db.ApiKeys.AsNoTracking().Where(k => k.AccountId == p.AccountId).ToListAsync(ctx.RequestAborted);
            return Results.Json(keys.Select(k => new { k.Id, k.Name, k.Prefix, k.ExpiresUtc, k.Revoked, k.AgentIds, k.CreatedUtc }));
        });
        g.MapDelete("/apikeys/{id}", async (HttpContext ctx, string id, AuthService auth) =>
        {
            await auth.RevokeApiKeyAsync(ctx.Principal(), id, ctx.RequestAborted);
            return Results.NoContent();
        });

        // ---------------------------------------------------------------- models
        g.MapGet("/models", async (HttpContext ctx, ModelService models) =>
            Results.Json((await models.ListAsync(ctx.Principal(), ctx.RequestAborted)).Select(m => new
            {
                versionId = m.Version.Id, m.Artifact.Name, m.Artifact.Purpose, m.Artifact.IsTrained,
                m.Version.Runtime, format = m.Version.Format.ToString(), m.Version.FilePath, m.Version.Promoted,
                status = m.Version.ValidationStatus.ToString(), m.Version.ValidationError, label = m.Version.Label.Marking,
                m.Version.FileSizeBytes
            })));
        g.MapPost("/models/ollama", async (HttpContext ctx, OllamaModelDto dto, ModelService models) =>
            Results.Json(new { versionId = (await models.RegisterOllamaAsync(ctx.Principal(), dto.Tag, dto.Purpose, ctx.RequestAborted)).Id }));
        g.MapPost("/models/import", async (HttpContext ctx, ImportModelDto dto, ModelService models) =>
        {
            var v = await models.ImportFileAsync(ctx.Principal(), dto.Path, dto.Name, dto.Purpose, ctx.RequestAborted);
            return Results.Json(new { versionId = v.Id, status = v.ValidationStatus.ToString(), v.ValidationError, format = v.Format.ToString() });
        });
        g.MapPost("/models/{versionId}/promote", async (HttpContext ctx, string versionId, ModelService models) =>
        {
            await models.PromoteImportedAsync(ctx.Principal(), versionId, ctx.RequestAborted);
            return Results.NoContent();
        });

        // ---------------------------------------------------------------- agents
        g.MapGet("/agents", async (HttpContext ctx, StudioDbContext db) =>
        {
            var p = ctx.Principal();
            var agents = await db.Agents.AsNoTracking().Where(a => a.OrganizationId == p.OrganizationId).ToListAsync(ctx.RequestAborted);
            var versions = await db.AgentVersions.AsNoTracking().Where(v => v.OrganizationId == p.OrganizationId).ToListAsync(ctx.RequestAborted);
            return Results.Json(agents
                .Select(a => (a, v: versions.First(v => v.Id == a.CurrentVersionId)))
                .Where(x => x.v.IsPublished || x.a.OwnerAccountId == p.AccountId || p.IsPrivileged)
                .Select(x => AgentView(x.a, x.v)));
        });
        g.MapGet("/agents/{id}", async (HttpContext ctx, string id, AgentAdminService agents) =>
        {
            var r = await agents.ResolveForChatAsync(ctx.Principal(), id, ctx.RequestAborted);
            return Results.Json(AgentView(r.Agent, r.Version));
        });
        g.MapPost("/agents", async (HttpContext ctx, AgentSpec spec, AgentAdminService agents) =>
        {
            var r = await agents.CreateAsync(ctx.Principal(), spec, ctx.RequestAborted);
            return Results.Json(AgentView(r.Agent, r.Version));
        });
        g.MapPut("/agents/{id}", async (HttpContext ctx, string id, AgentSpec spec, AgentAdminService agents) =>
        {
            var r = await agents.UpdateAsync(ctx.Principal(), id, spec, ctx.RequestAborted);
            return Results.Json(AgentView(r.Agent, r.Version));
        });
        g.MapPost("/agents/{id}/publish", async (HttpContext ctx, string id, AgentAdminService agents) =>
        {
            await agents.PublishAsync(ctx.Principal(), id, true, ctx.RequestAborted);
            return Results.NoContent();
        });
        g.MapPost("/agents/{id}/unpublish", async (HttpContext ctx, string id, AgentAdminService agents) =>
        {
            await agents.PublishAsync(ctx.Principal(), id, false, ctx.RequestAborted);
            return Results.NoContent();
        });
        g.MapPost("/agents/{id}/disable", async (HttpContext ctx, string id, AgentAdminService agents) =>
        {
            await agents.SetDisabledAsync(ctx.Principal(), id, true, ctx.RequestAborted);
            return Results.NoContent();
        });
        g.MapPost("/agents/{id}/enable", async (HttpContext ctx, string id, AgentAdminService agents) =>
        {
            await agents.SetDisabledAsync(ctx.Principal(), id, false, ctx.RequestAborted);
            return Results.NoContent();
        });
        g.MapPost("/agents/{id}/redteam", async (HttpContext ctx, string id, RedTeamService redteam) =>
            Results.Json(await redteam.RunAsync(ctx.Principal(), id, null, ctx.RequestAborted)));

        // Studio-native chat with full metadata (citations, label, tools)
        g.MapPost("/chat", async (HttpContext ctx, StudioChatDto dto, ChatGateway gateway) =>
        {
            var (r, a) = await gateway.ChatAsync(ctx.Principal(), dto.Agent, dto.Messages, dto.MaxTokens, dto.Temperature, null, dto.SessionId, ctx.RequestAborted);
            return Results.Json(new { agent = a.Agent.Slug, text = r.Text, meta = CompatEndpoints.Meta(r), durationMs = (int)r.Duration.TotalMilliseconds });
        });

        // ---------------------------------------------------------------- knowledge
        g.MapGet("/collections", async (HttpContext ctx, KnowledgeService k) =>
            Results.Json((await k.ListAsync(ctx.Principal(), ctx.RequestAborted)).Select(c => new { c.Id, c.Name, label = c.Label.Marking, c.ActiveVersion, c.CreatedUtc })));
        g.MapPost("/collections", async (HttpContext ctx, CollectionDto dto, KnowledgeService k) =>
        {
            var c = await k.CreateCollectionAsync(ctx.Principal(), dto.Name, dto.Classification, dto.Compartments, ctx.RequestAborted);
            return Results.Json(new { c.Id, c.Name, label = c.Label.Marking });
        });
        g.MapGet("/collections/{id}/documents", async (HttpContext ctx, string id, KnowledgeService k) =>
            Results.Json((await k.ListDocumentsAsync(ctx.Principal(), id, ctx.RequestAborted)).Select(DocView)));
        g.MapPost("/collections/{id}/documents", async (HttpContext ctx, string id, DocumentDto dto, KnowledgeService k) =>
            Results.Json(DocView(await k.AddDocumentAsync(ctx.Principal(), id, dto.SourceName, dto.Text, dto.Classification, dto.Compartments, ctx.RequestAborted))));
        g.MapPost("/collections/{id}/upload", async (HttpContext ctx, string id, KnowledgeService k, IAudioTranscriptionService audio) =>
        {
            var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var file = form.Files.FirstOrDefault() ?? throw StudioException.BadRequest("attach a file");
            ClassificationLevel? level = Enum.TryParse<ClassificationLevel>(form["classification"], true, out var l) ? l : null;
            var comps = form["compartments"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            var text = await DocumentText.ExtractAsync(file, audio, ctx.RequestAborted);
            return Results.Json(DocView(await k.AddDocumentAsync(ctx.Principal(), id, file.FileName, text, level, comps.Count > 0 ? comps : null, ctx.RequestAborted)));
        }).DisableAntiforgery();
        g.MapPost("/collections/{id}/audio", async (HttpContext ctx, string id, KnowledgeService k, IAudioTranscriptionService audio) =>
        {
            var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var file = form.Files.FirstOrDefault() ?? throw StudioException.BadRequest("attach an audio file");
            ClassificationLevel? level = Enum.TryParse<ClassificationLevel>(form["classification"], true, out var l) ? l : null;
            var comps = form["compartments"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            await using var stream = file.OpenReadStream();
            var trans = await audio.TranscribeAsync(stream, file.FileName, ctx.RequestAborted);
            return Results.Json(new
            {
                document = DocView(await k.AddDocumentAsync(ctx.Principal(), id, file.FileName, trans.FullText, level, comps.Count > 0 ? comps : null, ctx.RequestAborted)),
                durationSeconds = trans.Duration.TotalSeconds,
                segments = trans.Segments.Count
            });
        }).DisableAntiforgery();
        g.MapDelete("/documents/{id}", async (HttpContext ctx, string id, KnowledgeService k) =>
        {
            await k.DeleteDocumentAsync(ctx.Principal(), id, ctx.RequestAborted);
            return Results.NoContent();
        });

        // ---------------------------------------------------------------- datasets + training
        g.MapGet("/datasets", async (HttpContext ctx, TrainingService t) =>
            Results.Json((await t.ListDatasetsAsync(ctx.Principal(), ctx.RequestAborted)).Select(d => new
            {
                d.Id, d.Name, d.Format, d.RecordCount, d.PrivacyReviewed, label = d.Label.Marking, sha384 = d.ContentSha384, d.CreatedUtc
            })));
        g.MapPost("/datasets", async (HttpContext ctx, TrainingService t) =>
        {
            var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var file = form.Files.FirstOrDefault() ?? throw StudioException.BadRequest("attach a .txt or .jsonl file");
            var level = Enum.TryParse<ClassificationLevel>(form["classification"], true, out var l) ? l : ClassificationLevel.Unclassified;
            var comps = form["compartments"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            await using var s = file.OpenReadStream();
            var d = await t.UploadDatasetAsync(ctx.Principal(), form["name"].FirstOrDefault() ?? Path.GetFileNameWithoutExtension(file.FileName),
                file.FileName, s, form["format"].FirstOrDefault() ?? "text", level, comps, ctx.RequestAborted);
            return Results.Json(new { d.Id, d.Name, d.RecordCount, label = d.Label.Marking, review = "pending: another administrator must approve it" });
        }).DisableAntiforgery();
        g.MapPost("/datasets/{id}/review", async (HttpContext ctx, string id, ReviewDto dto, TrainingService t) =>
        {
            await t.ReviewDatasetAsync(ctx.Principal(), id, dto.Approve, dto.Comment, ctx.RequestAborted);
            return Results.NoContent();
        });
        g.MapGet("/training", async (HttpContext ctx, TrainingService t) =>
            Results.Json((await t.ListJobsAsync(ctx.Principal(), ctx.RequestAborted)).Select(JobView)));
        g.MapPost("/training", async (HttpContext ctx, TrainingJobSpec spec, TrainingService t) =>
            Results.Json(JobView(await t.CreateJobAsync(ctx.Principal(), spec, ctx.RequestAborted))));
        g.MapPost("/training/{id}/decide", async (HttpContext ctx, string id, ReviewDto dto, TrainingService t) =>
        {
            var v = await t.DecideAsync(ctx.Principal(), id, dto.Approve, dto.Comment, ctx.RequestAborted);
            return Results.Json(new { promotedModelVersionId = v?.Id });
        });

        // ---------------------------------------------------------------- databases
        g.MapGet("/databases", async (HttpContext ctx, DatabaseService d) =>
            Results.Json((await d.ListAsync(ctx.Principal(), ctx.RequestAborted)).Select(c => new { c.Id, c.Name, provider = c.Provider.ToString(), label = c.Label.Marking })));
        g.MapPost("/databases", async (HttpContext ctx, DatabaseDto dto, DatabaseService d) =>
        {
            var c = await d.RegisterSqliteAsync(ctx.Principal(), dto.Name, dto.FilePath, dto.Classification, dto.Compartments, ctx.RequestAborted);
            return Results.Json(new { c.Id, c.Name, label = c.Label.Marking });
        });
        g.MapPost("/databases/{id}/templates", async (HttpContext ctx, string id, TemplateDto dto, DatabaseService d) =>
        {
            var t = await d.AddTemplateAsync(ctx.Principal(), id, dto.Name, dto.Description, dto.Sql, dto.Parameters, dto.MaxRows, ctx.RequestAborted);
            return Results.Json(new { t.Id, t.Name, t.Parameters });
        });

        // ---------------------------------------------------------------- personas (Agency Agents)
        g.MapGet("/personas", async (HttpContext ctx, PersonaService personas) =>
        {
            var list = await personas.ListAsync(ctx.Principal(), ctx.RequestAborted);
            return Results.Json(list.Select(p => new
            {
                p.Id, p.Slug, p.Name, p.Description, p.Author, p.Version,
                ceiling = p.CeilingLabel.Marking, scope = p.ScopeMode.ToString(),
                p.InstallCount, p.LastInstalledAgentId
            }));
        });
        g.MapPost("/personas/import", async (HttpContext ctx, ImportPersonaDto dto, PersonaService personas) =>
        {
            var p = await personas.ImportAsync(dto.Markdown, ctx.Principal(), ctx.RequestAborted);
            return Results.Json(new { p.Id, p.Slug, p.Name, p.Description, ceiling = p.CeilingLabel.Marking });
        });
        g.MapPost("/personas/{id}/install", async (HttpContext ctx, string id, InstallPersonaDto dto, PersonaService personas) =>
        {
            var (agent, version) = await personas.InstallAsync(id, dto.ModelVersionId, dto.KnowledgeCollectionIds, ctx.Principal(), ctx.RequestAborted);
            return Results.Json(new { agent.Id, agent.Slug, agent.Name, version.VersionNo, ceiling = version.Ceiling.Marking });
        });
        // ---------------------------------------------------------------- inbox (Chatwoot-style)
        g.MapGet("/inbox/sessions", async (HttpContext ctx, InboxService inbox, ConversationStatus? status, int? limit) =>
        {
            var sessions = await inbox.ListSessionsAsync(ctx.Principal(), status, limit ?? 50, ctx.RequestAborted);
            return Results.Json(sessions.Select(s => new
            {
                s.Id, s.AgentId, s.Title, s.CustomerName, s.CustomerEmail,
                status = s.Status.ToString(), ceiling = s.ClassificationCeiling.ToString(),
                s.CreatedUtc, s.UpdatedUtc
            }));
        });
        g.MapPost("/inbox/sessions", async (HttpContext ctx, CreateInboxSessionDto dto, InboxService inbox) =>
        {
            var s = await inbox.CreateSessionAsync(ctx.Principal(), dto, ctx.RequestAborted);
            return Results.Json(new
            {
                s.Id, s.AgentId, s.Title, s.CustomerName, s.CustomerEmail,
                status = s.Status.ToString(), s.CreatedUtc
            });
        });
        g.MapGet("/inbox/sessions/{id}", async (HttpContext ctx, string id, InboxService inbox) =>
        {
            var (session, messages) = await inbox.GetSessionAsync(ctx.Principal(), id, ctx.RequestAborted);
            return Results.Json(new
            {
                session = new
                {
                    session.Id, session.AgentId, session.Title, session.CustomerName, session.CustomerEmail,
                    status = session.Status.ToString(), ceiling = session.ClassificationCeiling.ToString(),
                    session.CreatedUtc, session.UpdatedUtc
                },
                messages = messages.Select(m => new { m.Id, m.Role, m.Content, m.CreatedUtc })
            });
        });
        g.MapPost("/inbox/sessions/{id}/messages", async (HttpContext ctx, string id, PostInboxMessageDto dto, InboxService inbox) =>
        {
            var (userMsg, botMsg) = await inbox.SendMessageAsync(ctx.Principal(), id, dto.Content, ctx.RequestAborted);
            return Results.Json(new
            {
                userMessage = new { userMsg.Id, userMsg.Role, userMsg.Content, userMsg.CreatedUtc },
                assistantMessage = new { botMsg.Id, botMsg.Role, botMsg.Content, botMsg.CreatedUtc }
            });
        });
        g.MapPost("/inbox/sessions/{id}/resolve", async (HttpContext ctx, string id, InboxService inbox) =>
        {
            var s = await inbox.ResolveSessionAsync(ctx.Principal(), id, ctx.RequestAborted);
            return Results.Json(new { s.Id, status = s.Status.ToString() });
        });

        // ---------------------------------------------------------------- audit
        // ---------------------------------------------------------------- code graph (structured search for desktop / scripts)
        g.MapGet("/code/symbols", async (HttpContext ctx, string? q, string? workspace, int? take, BlackchamberX.Infrastructure.Knowledge.CodebaseMemoryService code) =>
        {
            var p = ctx.Principal();
            var syms = await code.SearchSymbolsAsync(q ?? string.Empty, p.Clearance, workspace, ctx.RequestAborted);
            return Results.Json(syms.Take(Math.Clamp(take ?? 200, 1, 1000)).Select(s => new
            {
                s.Name, kind = s.Kind.ToString(), s.Language, s.WorkspaceName, s.RelativePath, s.StartLine, s.Signature,
                classification = s.Classification.ToString()
            }));
        });

        g.MapGet("/audit", async (HttpContext ctx, StudioDbContext db, int? take) =>
        {
            var p = ctx.Principal();
            if (!p.IsPrivileged) throw StudioException.Forbidden("administrators only");
            var events = await db.AuditEvents.AsNoTracking()
                .Where(e => e.OrganizationId == p.OrganizationId || e.OrganizationId == null)
                .OrderByDescending(e => e.Sequence).Take(Math.Clamp(take ?? 100, 1, 1000)).ToListAsync(ctx.RequestAborted);
            return Results.Json(events.Select(e => new { e.Sequence, e.CreatedUtc, e.Category, e.Action, e.Outcome, e.Detail, e.AccountId, e.AgentId, hash = e.Hash[..16] }));
        });
        g.MapGet("/audit/verify", async (HttpContext ctx, StudioDbContext db) =>
        {
            if (!ctx.Principal().IsPrivileged) throw StudioException.Forbidden("administrators only");
            return Results.Json(await AuditVerifier.VerifyAsync(db, ctx.RequestAborted));
        });
    }

    /// <summary>Shapes an account for API output.</summary>
    /// <remarks>How it works: Projects safe fields only (no password hash). Purpose: Keeps secrets out of responses.</remarks>
    private static object AccountView(Account a) => new
    {
        a.Id, a.Email, type = a.AccountType.ToString(), clearance = a.ClearanceLabel.Marking, a.IsPrivileged, a.CreatedUtc
    };

    /// <summary>Shapes an agent and its current version for API output.</summary>
    /// <remarks>How it works: Projects scope, ceiling, version and publish state. Purpose: Used by agent lists and details.</remarks>
    private static object AgentView(Agent a, AgentVersion v) => new
    {
        a.Id, a.Name, a.Slug, a.Description, a.Disabled, version = v.VersionNo, v.IsPublished, v.ModelVersionId,
        scope = v.ScopeMode.ToString(), ceiling = v.Ceiling.Marking, v.AllowedTools, v.KnowledgeCollectionIds,
        v.AllowedDatabaseConnectionIds, v.AllowedTopics, v.BlockedTopics, v.MaxOutputTokens, v.Temperature, v.MinEvidenceScore,
        v.RateLimitPerMinute, v.Instructions
    };

    /// <summary>Shapes a knowledge document for API output.</summary>
    /// <remarks>How it works: Projects status, chunk count and label. Purpose: Used by collection screens.</remarks>
    private static object DocView(BlackchamberX.Domain.Knowledge.Document d) => new
    {
        d.Id, d.SourceUri, status = d.Status.ToString(), d.StatusReason, d.ChunkCount, label = d.Label.Marking, sha384 = d.ContentSha384, d.CreatedUtc
    };

    /// <summary>Shapes a training job for API output.</summary>
    /// <remarks>How it works: Projects status, loss, timings and log. Purpose: Used by the training screen.</remarks>
    private static object JobView(TrainingJob j) => new
    {
        j.Id, j.OutputModelName, method = j.Method.ToString(), status = j.Status.ToString(), j.DatasetId, j.FinalLoss,
        j.OutputModelVersionId, j.StartedUtc, j.FinishedUtc, j.RequestedByAccountId, j.ApprovedByAccountId,
        log = j.Log is { Length: > 4000 } l ? l[^4000..] : j.Log
    };
}
