using System.Text.Json;
using System.Text.Json.Serialization;
using BlackchamberX.Api.Endpoints;
using BlackchamberX.Infrastructure;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Services;

// ---- anti-tamper: refuse to run if a signed release has been modified (never deletes anything)
var integrityKey = BlackchamberX.Domain.Common.Env.Get("INTEGRITY_PUBLIC_KEY");
var integrity = IntegrityGuard.Verify(AppContext.BaseDirectory, integrityKey);
if (!integrity.Ok)
{
    Console.Error.WriteLine($"Integrity check failed: {integrity.Message}");
    foreach (var p in integrity.Problems) Console.Error.WriteLine("  - " + p);
    Console.Error.WriteLine("Refusing to start. Reinstall the application from a trusted package.");
    Environment.Exit(3);
}

var builder = WebApplication.CreateBuilder(args);

// ---- decrypt enc: config values (key from CLMS_CONFIG_KEY; never committed)
ConfigProtector.DecryptInPlace(builder.Configuration);

builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
    k.Limits.MaxRequestBodySize = 64L * 1024 * 1024;
});
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.PropertyNameCaseInsensitive = true;
});
builder.Services.AddStudio(builder.Configuration, o =>
{
    o.UseOllamaEmbeddings = builder.Configuration.GetValue("Studio:UseOllamaEmbeddings", false);
    o.RunTrainingWorker = builder.Configuration.GetValue("Studio:RunTrainingWorker", true);
    var db = builder.Configuration["Studio:DatabasePath"];
    if (!string.IsNullOrWhiteSpace(db)) o.DatabasePath = db;
});

var app = builder.Build();
app.Logger.LogInformation("{Integrity}", integrity.Message);
await app.Services.InitializeStudioAsync();

// ---- errors → JSON {"error": "..."} (the shape Ollama and OpenAI clients read)
app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (StudioException ex) when (!ctx.Response.HasStarted)
    {
        ctx.Response.StatusCode = ex.StatusCode;
        await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (BadHttpRequestException ex) when (!ctx.Response.HasStarted)
    {
        ctx.Response.StatusCode = 400;
        await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (JsonException) when (!ctx.Response.HasStarted)
    {
        ctx.Response.StatusCode = 400;
        await ctx.Response.WriteAsJsonAsync(new { error = "invalid JSON body" });
    }
    catch (Exception ex) when (!ctx.Response.HasStarted && ex is not OperationCanceledException)
    {
        app.Logger.LogError(ex, "unhandled error on {Path}", ctx.Request.Path);
        ctx.Response.StatusCode = 500;
        await ctx.Response.WriteAsJsonAsync(new { error = "internal error" });   // no stack traces to callers
    }
});

// ---- security headers
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Cross-Origin-Opener-Policy"] = "same-origin";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    h["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; media-src 'self' blob:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    h["Cache-Control"] = "no-store";
    await next();
});

// ---- bot-interference protection: scanner UAs, honeypots, per-IP rate limits, optional proof-of-work
app.Use(async (ctx, next) =>
{
    var bots = ctx.RequestServices.GetRequiredService<BotProtectionService>();
    var path = ctx.Request.Path.Value ?? "/";
    var tier = path.StartsWith("/studio/auth", StringComparison.OrdinalIgnoreCase)
               || (path.StartsWith("/studio/accounts", StringComparison.OrdinalIgnoreCase) && HttpMethods.IsPost(ctx.Request.Method))
        ? BotProtectionService.Tier.Auth
        : path.StartsWith("/book", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/share", StringComparison.OrdinalIgnoreCase)
            ? BotProtectionService.Tier.Public
            : BotProtectionService.Tier.General;
    // proof-of-work only gates state-changing anonymous calls (login, booking), never reads
    var powTier = tier != BotProtectionService.Tier.General && HttpMethods.IsGet(ctx.Request.Method) ? BotProtectionService.Tier.General : tier;
    var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    var verdict = bots.Evaluate(ip, path, ctx.Request.Headers.UserAgent.ToString(), powTier, (ctx.Request.Headers["X-BCX-PoW"].FirstOrDefault() ?? ctx.Request.Headers["X-CLMS-PoW"].FirstOrDefault()), out var retry);
    if (verdict == BotVerdict.Allow) { await next(); return; }
    if (retry > 0) ctx.Response.Headers.RetryAfter = retry.ToString();
    ctx.Response.StatusCode = verdict switch
    {
        BotVerdict.RateLimited => StatusCodes.Status429TooManyRequests,
        BotVerdict.Honeypot => StatusCodes.Status404NotFound,
        BotVerdict.ProofOfWorkRequired => StatusCodes.Status428PreconditionRequired,
        _ => StatusCodes.Status403Forbidden
    };
    await ctx.Response.WriteAsJsonAsync(new
    {
        error = verdict switch
        {
            BotVerdict.RateLimited => "too many requests; slow down",
            BotVerdict.Honeypot => "not found",
            BotVerdict.ProofOfWorkRequired => "proof-of-work required: GET /studio/bot/challenge and send X-BCX-PoW",
            _ => "request blocked by bot protection"
        }
    });
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseStudioAuthentication();
app.MapCompatEndpoints();
app.MapStudioEndpoints();
app.MapMcpEndpoints();
app.MapWorkspaceEndpoints();
app.MapLocalModelEndpoints();
app.MapSecurityEndpoints();
app.MapGet("/api", () => Results.Text("Blackchamber-X is running"));

app.Run();

public partial class Program;
