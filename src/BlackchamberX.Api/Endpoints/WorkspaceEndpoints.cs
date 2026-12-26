using BlackchamberX.Domain.Workspace;
using BlackchamberX.Infrastructure.Knowledge;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Services;
using BlackchamberX.Infrastructure.Workspace;

namespace BlackchamberX.Api.Endpoints;

public sealed record SeoAuditDto(string Html, string? FocusKeyword, string? SiteHost);
public sealed record ShareDto(int? Hours);
public sealed record OpenAiSpeechDto(string? Model, string Input, string? Voice, double? Speed, string? Response_Format);
public sealed record OpenAiImageDto(string Prompt, string? Model, int? N, string? Size, string? Negative_Prompt, int? Steps, long? Seed);

/// <summary>
/// Workspace modules converted to .NET from the reference repos: OpenProject (projects / work
/// packages), cal.diy (event types, slots, bookings, .ics), open-seo (SEO audit), VoiceStudio (TTS),
/// open-higgsfield (image studio), openwhispr + Cap (recordings, transcripts, share links), plus
/// OpenAI-compatible audio / image endpoints.
/// </summary>
public static class WorkspaceEndpoints
{
    /// <summary>Maps workspace endpoints: projects, scheduling, SEO, voice, images, recordings, media and OpenAI audio/image APIs.</summary>
    /// <remarks>How it works: Registers minimal-API routes over the workspace services. Purpose: Daily work tools inside the same security boundary.</remarks>
    public static void MapWorkspaceEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/studio");

        // ------------------------------------------------------------ bot protection
        g.MapGet("/bot/challenge", (BotProtectionService bots) =>
        {
            var (challenge, difficulty, expires) = bots.IssueChallenge();
            return Results.Json(new { challenge, difficulty, expires, required = bots.Options.RequireProofOfWork, header = "X-BCX-PoW", format = "{challenge}:{nonce}" });
        });

        // ------------------------------------------------------------ projects (OpenProject)
        g.MapGet("/projects", async (HttpContext ctx, ProjectService s) =>
            Results.Json(await s.ListProjectsAsync(ctx.Principal(), ctx.RequestAborted)));
        g.MapPost("/projects", async (HttpContext ctx, ProjectSpec dto, ProjectService s) =>
            Results.Json(await s.CreateProjectAsync(ctx.Principal(), dto, ctx.RequestAborted)));
        g.MapGet("/projects/{id}", async (HttpContext ctx, string id, ProjectService s) =>
        {
            var sum = await s.SummaryAsync(ctx.Principal(), id, ctx.RequestAborted);
            return Results.Json(new { project = sum.Project, sum.Total, sum.Open, sum.Closed, sum.Overdue, sum.EstimatedHours, sum.SpentHours, sum.PercentDone });
        });
        g.MapGet("/projects/{id}/work-packages", async (HttpContext ctx, string id, WorkPackageStatus? status, string? assignee, ProjectService s) =>
            Results.Json(await s.ListWorkPackagesAsync(ctx.Principal(), id, status, assignee, ctx.RequestAborted)));
        g.MapPost("/projects/{id}/work-packages", async (HttpContext ctx, string id, WorkPackageSpec dto, ProjectService s) =>
            Results.Json(await s.CreateWorkPackageAsync(ctx.Principal(), id, dto, ctx.RequestAborted)));
        g.MapPatch("/work-packages/{id}", async (HttpContext ctx, string id, WorkPackagePatch dto, ProjectService s) =>
            Results.Json(await s.UpdateWorkPackageAsync(ctx.Principal(), id, dto, ctx.RequestAborted)));
        g.MapDelete("/work-packages/{id}", async (HttpContext ctx, string id, ProjectService s) =>
        {
            await s.DeleteWorkPackageAsync(ctx.Principal(), id, ctx.RequestAborted);
            return Results.NoContent();
        });

        // ------------------------------------------------------------ scheduling (cal.diy)
        g.MapGet("/scheduling/event-types", async (HttpContext ctx, SchedulingService s) =>
            Results.Json((await s.ListEventTypesAsync(ctx.Principal(), ctx.RequestAborted)).Select(e => new { e.Id, e.Title, e.Slug, e.Description, e.DurationMinutes, e.BufferMinutes, e.MinimumNoticeMinutes, e.TimeZone, e.Availability, e.Location, e.Active, bookingUrl = $"/book/{e.Id}" })));
        g.MapPost("/scheduling/event-types", async (HttpContext ctx, EventTypeSpec dto, SchedulingService s) =>
        {
            var e = await s.CreateEventTypeAsync(ctx.Principal(), dto, ctx.RequestAborted);
            return Results.Json(new { e.Id, e.Title, e.Slug, e.DurationMinutes, e.TimeZone, e.Availability, bookingUrl = $"/book/{e.Id}" });
        });
        g.MapGet("/scheduling/bookings", async (HttpContext ctx, bool? includeCancelled, SchedulingService s) =>
            Results.Json(await s.ListBookingsAsync(ctx.Principal(), includeCancelled ?? false, ctx.RequestAborted)));
        g.MapPost("/scheduling/bookings/{id}/cancel", async (HttpContext ctx, string id, SchedulingService s) =>
            Results.Json(await s.CancelAsync(ctx.Principal(), id, ctx.RequestAborted)));
        g.MapGet("/scheduling/bookings/{id}/ics", async (HttpContext ctx, string id, SchedulingService s) =>
            Results.File(System.Text.Encoding.UTF8.GetBytes(await s.ToIcsAsync(ctx.Principal(), id, ctx.RequestAborted)), "text/calendar", $"booking-{id}.ics"));

        // public booking page API (anonymous; bot-protected "public" tier)
        var book = app.MapGroup("/book");
        book.MapGet("/{eventTypeId}", async (string eventTypeId, SchedulingService s, CancellationToken ct) =>
        {
            var e = await s.GetPublicEventTypeAsync(eventTypeId, ct);
            return Results.Json(new { e.Id, e.Title, e.Description, e.DurationMinutes, e.TimeZone, e.Location });
        });
        book.MapGet("/{eventTypeId}/slots", async (string eventTypeId, DateOnly? from, int? days, SchedulingService s, CancellationToken ct) =>
            Results.Json(await s.GetSlotsAsync(eventTypeId, from ?? DateOnly.FromDateTime(DateTime.UtcNow), days ?? 7, ct)));
        book.MapPost("/{eventTypeId}", async (string eventTypeId, BookingRequest dto, SchedulingService s, CancellationToken ct) =>
        {
            var b = await s.BookAsync(eventTypeId, dto, ct);
            return Results.Json(new { b.Id, b.Uid, b.StartUtc, b.EndUtc, status = b.Status.ToString() });
        });

        // ------------------------------------------------------------ SEO (open-seo)
        g.MapPost("/seo/audit", (HttpContext ctx, SeoAuditDto dto) =>
        {
            _ = ctx.Principal();
            if (string.IsNullOrWhiteSpace(dto.Html)) throw StudioException.BadRequest("html is required");
            if (dto.Html.Length > 5_000_000) throw StudioException.BadRequest("html is limited to 5 MB");
            return Results.Json(SeoAnalyzer.Analyze(dto.Html, dto.FocusKeyword, dto.SiteHost));
        });

        // ------------------------------------------------------------ built-in media models (whisper.cpp / Piper / stable-diffusion.cpp)
        g.MapGet("/media-models", (HttpContext ctx, MediaModelManager mm, MediaOptions o) =>
        {
            _ = ctx.Principal();
            var installed = mm.Installed();
            var jobs = mm.Jobs().ToDictionary(j => j.Id, StringComparer.OrdinalIgnoreCase);
            return Results.Json(new
            {
                downloadsEnabled = o.ModelDownloadsEnabled,
                installed = installed.Select(m => new { m.Id, kind = m.Kind.ToString(), m.Name, m.Language, m.SizeBytes, m.Sha256, m.Source, m.InstalledUtc }),
                catalogue = MediaModelCatalog.All.Select(e => new
                {
                    e.Id, kind = e.Kind.ToString(), e.Name, e.Description, e.Language, e.SizeBytes, e.Sha256,
                    installed = installed.Any(m => m.Id == e.Id),
                    job = jobs.TryGetValue(e.Id, out var j) ? new { j.State, j.BytesDone, j.BytesTotal, j.Percent, j.Error } : null
                })
            });
        });
        g.MapPost("/media-models/{id}/install", (HttpContext ctx, string id, MediaModelManager mm) =>
        {
            var j = mm.StartInstall(ctx.Principal(), id);
            return Results.Json(new { j.Id, j.State, j.BytesDone, j.BytesTotal, j.Percent });
        });
        g.MapPost("/media-models/{id}/cancel", (HttpContext ctx, string id, MediaModelManager mm) =>
        {
            if (!ctx.Principal().IsPrivileged) throw StudioException.Forbidden("administrators only");
            mm.Cancel(id);
            return Results.NoContent();
        });
        g.MapDelete("/media-models/{id}", async (HttpContext ctx, string id, MediaModelManager mm) =>
        {
            await mm.DeleteAsync(ctx.Principal(), id, ctx.RequestAborted);
            return Results.NoContent();
        });
        // raw upload so multi-GB models stream straight to disk: POST ?kind=Image&fileName=model.gguf
        g.MapPost("/media-models/import", async (HttpContext ctx, MediaModelKind kind, string fileName, string? name, MediaModelManager mm) =>
        {
            var p = ctx.Principal();
            if (!p.IsPrivileged) throw StudioException.Forbidden("only an administrator can import models");
            if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = 16L * 1024 * 1024 * 1024;
            var m = await mm.ImportAsync(p, kind, fileName, ctx.Request.Body, name, ctx.RequestAborted);
            return Results.Json(new { m.Id, kind = m.Kind.ToString(), m.Name, m.SizeBytes, m.Sha256 });
        });

        // ------------------------------------------------------------ voice (VoiceStudio)
        g.MapPost("/voice/tts", async (HttpContext ctx, SpeechRequest dto, SpeechSynthesisService tts, MediaLibrary lib, bool? save) =>
        {
            var p = ctx.Principal();
            var (wav, engine) = await tts.SynthesizeAsync(dto, ctx.RequestAborted);
            if (save == true)
            {
                var title = dto.Text.Length > 60 ? dto.Text[..60] + "…" : dto.Text;
                var a = await lib.SaveAsync(p, MediaKind.Speech, title, "speech.wav", "audio/wav", wav, engine, prompt: dto.Text, ct: ctx.RequestAborted);
                ctx.Response.Headers["X-BCX-Media-Id"] = a.Id;
            }
            ctx.Response.Headers["X-BCX-TTS-Engine"] = engine;
            return Results.File(wav, "audio/wav", "speech.wav");
        });

        // ------------------------------------------------------------ images (open-higgsfield)
        g.MapGet("/images/status", async (HttpContext ctx, ImageGenerationService img, MediaOptions o) =>
        {
            _ = ctx.Principal();
            var builtIn = img.BuiltInModel();
            return Results.Json(new { available = await img.IsAvailableAsync(ctx.RequestAborted), builtInModel = builtIn?.Name, server = builtIn is null ? o.StableDiffusionUrl : null });
        });
        g.MapPost("/images/generate", async (HttpContext ctx, ImageRequest dto, ImageGenerationService img, MediaLibrary lib) =>
        {
            var p = ctx.Principal();
            var (images, seed) = await img.GenerateAsync(dto, ctx.RequestAborted);
            var saved = new List<object>();
            foreach (var png in images)
            {
                var a = await lib.SaveAsync(p, MediaKind.Image, dto.Prompt.Length > 60 ? dto.Prompt[..60] + "…" : dto.Prompt, "image.png", "image/png", png,
                    img.BuiltInModel(dto.Model)?.Id is { } mid ? "sd.cpp:" + mid : "stable-diffusion-server", prompt: dto.Prompt, ct: ctx.RequestAborted);
                saved.Add(new { a.Id, a.Title, a.SizeBytes, url = $"/studio/media/{a.Id}/content" });
            }
            return Results.Json(new { seed, images = saved });
        });

        // ------------------------------------------------------------ media library + recordings (Cap)
        g.MapGet("/media", async (HttpContext ctx, MediaKind? kind, MediaLibrary lib) =>
            Results.Json((await lib.ListAsync(ctx.Principal(), kind, ctx.RequestAborted)).Select(MediaView)));
        g.MapGet("/media/{id}", async (HttpContext ctx, string id, MediaLibrary lib) =>
            Results.Json(MediaView(await lib.GetAsync(ctx.Principal(), id, ctx.RequestAborted))));
        g.MapGet("/media/{id}/content", async (HttpContext ctx, string id, MediaLibrary lib) =>
        {
            var (asset, stream) = await lib.OpenAsync(await lib.GetAsync(ctx.Principal(), id, ctx.RequestAborted), ctx.RequestAborted);
            return Results.Stream(stream, asset.ContentType, asset.FileName, enableRangeProcessing: true);
        });
        g.MapDelete("/media/{id}", async (HttpContext ctx, string id, MediaLibrary lib) =>
        {
            await lib.DeleteAsync(ctx.Principal(), id, ctx.RequestAborted);
            return Results.NoContent();
        });
        g.MapPost("/media/{id}/share", async (HttpContext ctx, string id, ShareDto? dto, MediaLibrary lib, MediaOptions o, CryptoSettingsStore crypto) =>
        {
            if (crypto.Current.ShareLinksRequirePassword)
                throw StudioException.BadRequest("share links need a password: use /studio/media/{id}/share-protected (or turn off ShareLinksRequirePassword in Encryption settings)");
            var a = await lib.GetAsync(ctx.Principal(), id, ctx.RequestAborted);
            var token = lib.CreateShareToken(a, dto?.Hours);
            return Results.Json(new { url = $"/share/{token}", expiresInHours = Math.Clamp(dto?.Hours ?? o.ShareLinkHours, 1, 24 * 30) });
        });
        g.MapPost("/recordings", async (HttpContext ctx, MediaLibrary lib, IAudioTranscriptionService stt, MediaOptions o) =>
        {
            var p = ctx.Principal();
            if (!ctx.Request.HasFormContentType) throw StudioException.BadRequest("upload the recording as multipart/form-data with a 'file' field");
            var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var file = form.Files.GetFile("file") ?? throw StudioException.BadRequest("missing 'file'");
            if (file.Length == 0) throw StudioException.BadRequest("empty file");
            if (file.Length > o.MaxRecordingBytes) throw StudioException.BadRequest($"recordings are limited to {o.MaxRecordingBytes / (1024 * 1024)} MB");
            var contentType = string.IsNullOrWhiteSpace(file.ContentType) || file.ContentType == "application/octet-stream"
                ? (new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider().TryGetContentType(file.FileName, out var guessed) ? guessed : "application/octet-stream")
                : file.ContentType;
            if (!(contentType.StartsWith("video/") || contentType.StartsWith("audio/") || contentType.StartsWith("image/")))
                throw StudioException.BadRequest("recordings must be video, audio or image files");
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ctx.RequestAborted);
            var bytes = ms.ToArray();
            string transcript = string.Empty;
            double seconds = 0;
            if (!contentType.StartsWith("image/") && form["transcribe"] != "false")
            {
                var t = await stt.TranscribeAsync(new MemoryStream(bytes), file.FileName, ctx.RequestAborted);
                transcript = t.FullText;
                seconds = t.Duration.TotalSeconds;
            }
            var a = await lib.SaveAsync(p, MediaKind.Recording, form["title"].ToString(), file.FileName, contentType, bytes, "upload",
                transcript: transcript, durationSeconds: seconds, ct: ctx.RequestAborted);
            return Results.Json(MediaView(a));
        }).DisableAntiforgery();

        // public share link (HMAC-signed, expiring)
        app.MapGet("/share/{token}", async (string token, MediaLibrary lib, CancellationToken ct) =>
        {
            var asset = await lib.ResolveShareTokenAsync(token, ct);
            var (_, stream) = await lib.OpenAsync(asset, ct);
            return Results.Stream(stream, asset.ContentType, asset.FileName, enableRangeProcessing: true);
        });

        // ------------------------------------------------------------ OpenAI-compatible audio & images
        app.MapPost("/v1/audio/speech", async (HttpContext ctx, OpenAiSpeechDto dto, SpeechSynthesisService tts) =>
        {
            _ = ctx.Principal();
            var (wav, engine) = await tts.SynthesizeAsync(new SpeechRequest(dto.Input, dto.Voice is "alloy" or "echo" or "fable" or "onyx" or "nova" or "shimmer" ? null : dto.Voice, dto.Speed ?? 1.0), ctx.RequestAborted);
            ctx.Response.Headers["X-BCX-TTS-Engine"] = engine;
            return Results.File(wav, "audio/wav", "speech.wav");
        });
        app.MapPost("/v1/audio/transcriptions", async (HttpContext ctx, IAudioTranscriptionService stt) =>
        {
            _ = ctx.Principal();
            if (!ctx.Request.HasFormContentType) throw StudioException.BadRequest("multipart/form-data with a 'file' field is required");
            var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var file = form.Files.GetFile("file") ?? throw StudioException.BadRequest("missing 'file'");
            await using var s = file.OpenReadStream();
            var t = await stt.TranscribeAsync(s, file.FileName, ctx.RequestAborted);
            var plain = string.Join(" ", t.Segments.Select(x => x.Text));
            return form["response_format"] == "verbose_json"
                ? Results.Json(new { text = plain, duration = t.Duration.TotalSeconds, segments = t.Segments.Select((x, i) => new { id = i, start = x.Start.TotalSeconds, end = x.End.TotalSeconds, text = x.Text }) })
                : form["response_format"] == "text" ? Results.Text(plain) : Results.Json(new { text = plain });
        }).DisableAntiforgery();
        app.MapPost("/v1/images/generations", async (HttpContext ctx, OpenAiImageDto dto, ImageGenerationService img) =>
        {
            _ = ctx.Principal();
            int w = 768, h = 768;
            if (dto.Size?.Split('x') is [var ws, var hs] && int.TryParse(ws, out var pw) && int.TryParse(hs, out var ph)) { w = pw; h = ph; }
            var data = new List<object>();
            var n = Math.Clamp(dto.N ?? 1, 1, 4);
            for (var i = 0; i < n; i++)
            {
                var (images, _) = await img.GenerateAsync(new ImageRequest(dto.Prompt, dto.Negative_Prompt, w, h, dto.Steps ?? 25, 7, dto.Seed ?? -1, dto.Model), ctx.RequestAborted);
                data.AddRange(images.Select(b => new { b64_json = Convert.ToBase64String(b), revised_prompt = dto.Prompt }));
            }
            return Results.Json(new { created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), data });
        });
    }

    /// <summary>Shapes a media asset for API output.</summary>
    /// <remarks>How it works: Projects metadata and the authenticated content URL. Purpose: Used by media and recordings lists.</remarks>
    private static object MediaView(MediaAsset a) => new
    {
        a.Id, kind = a.Kind.ToString(), a.Title, a.FileName, a.ContentType, a.SizeBytes, a.Sha384, a.Prompt, a.Transcript,
        a.DurationSeconds, a.Generator, a.CreatedUtc, contentUrl = $"/studio/media/{a.Id}/content"
    };
}
