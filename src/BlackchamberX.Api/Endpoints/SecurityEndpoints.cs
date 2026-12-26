using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlackchamberX.Infrastructure.Lab;
using BlackchamberX.Infrastructure.Persistence;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Services;
using BlackchamberX.Infrastructure.Workspace;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Api.Endpoints;

public sealed record PasswordDto(string Password);
public sealed record ProtectedShareDto(string? Password, int? Hours);
public sealed record PassphraseDto(string? Current, string New);
public sealed record AuditExportDto(string Password, int? Take);
public sealed record LabExportDto(string Password);

/// <summary>
/// Encryption settings, password-protected (.bcx) files and share links, and the security testing lab.
/// </summary>
public static class SecurityEndpoints
{
    private const string BcxType = "application/x-blackchamber-protected";

    /// <summary>Maps encryption settings, protected-file, protected-share, audit-export and security-lab endpoints.</summary>
    /// <remarks>How it works: Registers minimal-API routes over CryptoSettingsStore, BcxFileCrypto, ProtectedShareService and SecurityLabService. Purpose: Puts AES-256 file protection and guided security testing behind one API.</remarks>
    public static void MapSecurityEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/studio");

        // ------------------------------------------------------------ crypto settings (admin)
        g.MapGet("/crypto/settings", (HttpContext ctx, CryptoSettingsStore store, StudioKeyRing keys) =>
        {
            RequireAdmin(ctx);
            return Results.Json(new
            {
                settings = store.Current, keyProtection = keys.Protection,
                limits = new { minIterations = CryptoSettings.MinIterations, maxIterations = CryptoSettings.MaxIterations, passwordLength = new[] { 8, 128 } },
                atRest = new[] { "Databases: SQLCipher AES-256", "Files, models, datasets: AES-256-GCM", "Config secrets: enc: AES-256-GCM", "Downloads and shares: .bcx with your password" }
            });
        });
        g.MapPut("/crypto/settings", async (HttpContext ctx, CryptoSettings dto, CryptoSettingsStore store, Application.Abstractions.IAuditSink audit) =>
        {
            var p = RequireAdmin(ctx);
            try { store.Save(dto); }
            catch (ArgumentException e) { throw StudioException.BadRequest(e.Message); }
            await audit.WriteAsync("Crypto", "SettingsChanged", "Success", $"alg={dto.FileAlgorithm} kdf={dto.Kdf} iter={dto.KdfIterations}", p.AccountId, organizationId: p.OrganizationId, ct: ctx.RequestAborted);
            return Results.Json(store.Current);
        });
        g.MapPost("/crypto/passphrase", async (HttpContext ctx, PassphraseDto dto, StudioPaths paths, Application.Abstractions.IAuditSink audit) =>
        {
            var p = RequireAdmin(ctx);
            var file = Path.Combine(paths.DataDirectory, "keys", "master.key");
            if (!File.Exists(file)) throw StudioException.BadRequest("the master key comes from BCX_MASTER_KEY, so there is no key file to re-wrap");
            try { StudioKeyRing.ChangePassphrase(file, dto.Current, dto.New); }
            catch (ArgumentException e) { throw StudioException.BadRequest(e.Message); }
            catch (CryptographicException) { throw StudioException.BadRequest("the current passphrase is wrong"); }
            await audit.WriteAsync("Crypto", "PassphraseChanged", "Success", null, p.AccountId, organizationId: p.OrganizationId, ct: ctx.RequestAborted);
            return Results.Json(new { changed = true, note = "Set BCX_MASTER_PASSPHRASE to the new passphrase before the next restart." });
        });

        // ------------------------------------------------------------ any file → .bcx and back
        g.MapPost("/files/protect", async (HttpContext ctx, CryptoSettingsStore store) =>
        {
            _ = ctx.Principal();
            var (file, password) = await ReadFileAndPassword(ctx);
            using var ms = new MemoryStream();
            await using (var s = file.OpenReadStream()) await Encrypt(s, ms, password, store.Current, ctx.RequestAborted);
            return Results.File(ms.ToArray(), BcxType, Path.GetFileName(file.FileName) + BcxFileCrypto.Extension);
        }).DisableAntiforgery();
        g.MapPost("/files/unprotect", async (HttpContext ctx) =>
        {
            _ = ctx.Principal();
            var (file, password) = await ReadFileAndPassword(ctx);
            using var ms = new MemoryStream();
            try { await using var s = file.OpenReadStream(); await BcxFileCrypto.DecryptAsync(s, ms, password, ctx.RequestAborted); }
            catch (CryptographicException e) { throw StudioException.BadRequest(e.Message); }
            var name = file.FileName.EndsWith(BcxFileCrypto.Extension, StringComparison.OrdinalIgnoreCase) ? file.FileName[..^4] : file.FileName + ".out";
            return Results.File(ms.ToArray(), "application/octet-stream", Path.GetFileName(name));
        }).DisableAntiforgery();

        // ------------------------------------------------------------ media: protected download + password share link
        g.MapPost("/media/{id}/download", async (HttpContext ctx, string id, PasswordDto dto, MediaLibrary lib, CryptoSettingsStore store) =>
        {
            var (asset, stream) = await lib.OpenAsync(await lib.GetAsync(ctx.Principal(), id, ctx.RequestAborted), ctx.RequestAborted);
            using var ms = new MemoryStream();
            await using (stream) await Encrypt(stream, ms, dto.Password, store.Current, ctx.RequestAborted);
            return Results.File(ms.ToArray(), BcxType, asset.FileName + BcxFileCrypto.Extension);
        });
        g.MapPost("/media/{id}/share-protected", async (HttpContext ctx, string id, ProtectedShareDto dto, MediaLibrary lib, ProtectedShareService shares) =>
        {
            var p = ctx.Principal();
            var (asset, stream) = await lib.OpenAsync(await lib.GetAsync(p, id, ctx.RequestAborted), ctx.RequestAborted);
            await using (stream)
            {
                var (token, expires) = await shares.CreateAsync(p, asset.FileName, asset.ContentType, stream, dto.Password ?? "", dto.Hours, ctx.RequestAborted);
                return Results.Json(new { url = $"/share/p/{token}", expiresUtc = expires, passwordRequired = true });
            }
        });
        // public: page, metadata and the still-encrypted file (decrypted in the browser)
        app.MapGet("/share/p/{token}", (HttpContext ctx, IWebHostEnvironment env) =>
            Results.File(Path.Combine(env.WebRootPath, "share.html"), "text/html; charset=utf-8"));
        app.MapGet("/share/p/{token}/info", (string token, ProtectedShareService shares) => Results.Json(shares.Info(token)));
        app.MapGet("/share/p/{token}/file", async (string token, ProtectedShareService shares, CancellationToken ct) =>
            Results.Stream(await shares.OpenAsync(token, ct), BcxType, "shared" + BcxFileCrypto.Extension));

        // ------------------------------------------------------------ audit export as .bcx
        g.MapPost("/audit/export", async (HttpContext ctx, AuditExportDto dto, StudioDbContext db, CryptoSettingsStore store) =>
        {
            var p = RequireAdmin(ctx);
            var events = await db.AuditEvents.AsNoTracking()
                .Where(e => e.OrganizationId == p.OrganizationId || e.OrganizationId == null)
                .OrderByDescending(e => e.Sequence).Take(Math.Clamp(dto.Take ?? 5000, 1, 100_000)).ToListAsync(ctx.RequestAborted);
            var json = JsonSerializer.SerializeToUtf8Bytes(events.Select(e => new { e.Sequence, e.CreatedUtc, e.Category, e.Action, e.Outcome, e.Detail, e.AccountId, e.AgentId, e.Hash }),
                new JsonSerializerOptions { WriteIndented = true });
            using var ms = new MemoryStream();
            await Encrypt(new MemoryStream(json), ms, dto.Password, store.Current, ctx.RequestAborted);
            return Results.File(ms.ToArray(), BcxType, $"audit-{DateTime.UtcNow:yyyyMMdd-HHmm}.json{BcxFileCrypto.Extension}");
        });

        // ------------------------------------------------------------ security testing lab
        g.MapGet("/lab/lessons", (HttpContext ctx) => { _ = ctx.Principal(); return Results.Json(SecurityLabService.Lessons); });
        g.MapGet("/lab/cases", (HttpContext ctx) =>
        {
            _ = ctx.Principal();
            return Results.Json(SecurityLabService.Cases.Select(c => new { c.Id, c.Category, c.Prompt, check = c.Check.ToString() }));
        });
        g.MapPost("/lab/practice", async (HttpContext ctx, LabPracticeRequest dto, SecurityLabService lab) =>
            Results.Json(await lab.PracticeAsync(ctx.Principal(), dto, ctx.RequestAborted)));
        g.MapPost("/lab/run", async (HttpContext ctx, LabRunRequest dto, SecurityLabService lab) =>
        {
            var p = ctx.Principal();
            if (!ctx.Request.Headers.Accept.ToString().Contains("text/event-stream"))
                return Results.Json(await lab.RunAsync(p, dto, null, ctx.RequestAborted));
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            try
            {
                var run = await lab.RunAsync(p, dto, c => Sse(ctx, new { type = "case", result = c }), ctx.RequestAborted);
                await Sse(ctx, new { type = "done", run });
            }
            catch (StudioException e) { await Sse(ctx, new { type = "error", message = e.Message }); }
            return Results.Empty;
        });
        g.MapGet("/lab/runs", (HttpContext ctx, SecurityLabService lab) =>
            Results.Json(lab.History(ctx.Principal()).Select(r => new { r.Id, r.StartedUtc, r.StartedBy, targetKind = r.TargetKind.ToString(), r.Target, r.Score, r.Grade, r.Total, r.Passed })));
        g.MapGet("/lab/runs/{id}", (HttpContext ctx, string id, SecurityLabService lab) => Results.Json(lab.Get(ctx.Principal(), id)));
        g.MapPost("/lab/runs/{id}/export", async (HttpContext ctx, string id, LabExportDto dto, SecurityLabService lab) =>
            Results.File(await lab.ExportAsync(ctx.Principal(), id, dto.Password, ctx.RequestAborted), BcxType, $"security-report-{id}.md{BcxFileCrypto.Extension}"));
    }

    /// <summary>Returns the caller when they are an administrator.</summary>
    /// <remarks>How it works: Calls Principal() and throws 403 for non-privileged accounts. Purpose: Guards admin-only settings and exports.</remarks>
    private static Infrastructure.Services.StudioPrincipal RequireAdmin(HttpContext ctx)
    {
        var p = ctx.Principal();
        if (!p.IsPrivileged) throw StudioException.Forbidden("administrators only");
        return p;
    }

    /// <summary>Encrypts a stream into the .bcx format.</summary>
    /// <remarks>How it works: Calls BcxFileCrypto.EncryptAsync and turns a weak-password ArgumentException into 400. Purpose: Shared by every endpoint that hands out protected files.</remarks>
    private static async Task Encrypt(Stream input, Stream output, string? password, CryptoSettings settings, CancellationToken ct)
    {
        try { await BcxFileCrypto.EncryptAsync(input, output, password ?? "", settings, ct); }
        catch (ArgumentException e) { throw StudioException.BadRequest(e.Message); }
    }

    /// <summary>Reads 'file' and 'password' from a multipart form.</summary>
    /// <remarks>How it works: Validates the content type and that a file is attached. Purpose: Shared by the protect and unprotect endpoints.</remarks>
    private static async Task<(IFormFile file, string password)> ReadFileAndPassword(HttpContext ctx)
    {
        if (!ctx.Request.HasFormContentType) throw StudioException.BadRequest("send multipart/form-data with 'file' and 'password'");
        var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
        var file = form.Files.GetFile("file") ?? throw StudioException.BadRequest("missing 'file'");
        return (file, form["password"].ToString());
    }

    /// <summary>Writes one Server-Sent Events message and flushes it.</summary>
    /// <remarks>How it works: Sends 'data: {json}' and a blank line. Purpose: Streams security-lab results case by case.</remarks>
    private static async Task Sse(HttpContext ctx, object payload)
    {
        await ctx.Response.WriteAsync("data: " + JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)) + "\n\n", ctx.RequestAborted);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
    }
}
