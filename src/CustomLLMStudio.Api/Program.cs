using System.Text.Json;
using System.Text.Json.Serialization;
using CustomLLMStudio.Api.Endpoints;
using CustomLLMStudio.Infrastructure;
using CustomLLMStudio.Infrastructure.Security;
using CustomLLMStudio.Infrastructure.Services;

// ---- anti-tamper: refuse to run if a signed release has been modified (never deletes anything)
var integrityKey = Environment.GetEnvironmentVariable("CLMS_INTEGRITY_PUBLIC_KEY");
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
    h["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    h["Cache-Control"] = "no-store";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseStudioAuthentication();
app.MapCompatEndpoints();
app.MapStudioEndpoints();
app.MapMcpEndpoints();
app.MapGet("/api", () => Results.Text("Custom LLM Studio is running"));

app.Run();

public partial class Program;
