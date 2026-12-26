using System.Globalization;
using System.Net.Mail;
using System.Text;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Workspace;
using BlackchamberX.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Infrastructure.Workspace;

public sealed record EventTypeSpec(
    string Title,
    string? Slug = null,
    string? Description = null,
    int DurationMinutes = 30,
    int BufferMinutes = 0,
    int MinimumNoticeMinutes = 60,
    string TimeZone = "UTC",
    List<string>? Availability = null,
    string Location = "Online");
public sealed record BookingRequest(DateTime StartUtc, string Name, string Email, string? Notes);
public sealed record AvailabilityWindow(DayOfWeek Day, TimeOnly From, TimeOnly To);

/// <summary>
/// cal.diy / Cal.com-style scheduling: event types with weekly availability, slot computation that
/// honours duration, buffers, minimum notice and existing bookings, conflict-safe booking and
/// RFC 5545 (.ics) export so bookings open in Outlook, Google Calendar or Apple Calendar.
/// </summary>
public sealed class SchedulingService(WorkspaceDbContext db, IAuditSink audit, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private static readonly SemaphoreSlim BookingLock = new(1, 1);

    /// <summary>Parses an availability window.</summary>
    /// <remarks>How it works: 'Mon-Fri 09:00-17:00' style text. Purpose: Event type availability.</remarks>
    public static AvailabilityWindow ParseWindow(string text)
    {
        // "Mon 09:00-17:00"
        var parts = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) throw StudioException.BadRequest($"availability '{text}' must look like 'Mon 09:00-17:00'");
        var day = parts[0][..Math.Min(3, parts[0].Length)].ToLowerInvariant() switch
        {
            "sun" => DayOfWeek.Sunday, "mon" => DayOfWeek.Monday, "tue" => DayOfWeek.Tuesday, "wed" => DayOfWeek.Wednesday,
            "thu" => DayOfWeek.Thursday, "fri" => DayOfWeek.Friday, "sat" => DayOfWeek.Saturday,
            _ => throw StudioException.BadRequest($"unknown day in '{text}'")
        };
        var range = parts[1].Split('-', 2);
        if (range.Length != 2
            || !TimeOnly.TryParseExact(range[0].Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !TimeOnly.TryParseExact(range[1].Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || to <= from)
            throw StudioException.BadRequest($"invalid time range in '{text}'");
        return new AvailabilityWindow(day, from, to);
    }

    /// <summary>Finds a time zone.</summary>
    /// <remarks>How it works: System lookup, UTC fallback. Purpose: Correct slot times.</remarks>
    public static TimeZoneInfo ResolveZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception) { return TimeZoneInfo.Utc; }
    }

    /// <summary>Creates an event type.</summary>
    /// <remarks>How it works: Validates duration, buffers, notice and availability. Purpose: Booking pages.</remarks>
    public async Task<EventType> CreateEventTypeAsync(StudioPrincipal p, EventTypeSpec spec, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(spec.Title)) throw StudioException.BadRequest("title is required");
        if (spec.DurationMinutes is < 5 or > 480) throw StudioException.BadRequest("duration must be 5-480 minutes");
        var availability = spec.Availability is { Count: > 0 } a ? a : new EventType().Availability;
        foreach (var w in availability) ParseWindow(w);   // validate
        var slug = ProjectService.Slugify(string.IsNullOrWhiteSpace(spec.Slug) ? spec.Title : spec.Slug);
        if (await db.EventTypes.AnyAsync(e => e.OrganizationId == p.OrganizationId && e.Slug == slug, ct))
            throw StudioException.BadRequest($"event type '{slug}' already exists");
        var et = new EventType
        {
            OrganizationId = p.OrganizationId,
            HostAccountId = p.AccountId,
            Title = spec.Title.Trim(),
            Slug = slug,
            Description = spec.Description?.Trim() ?? string.Empty,
            DurationMinutes = spec.DurationMinutes,
            BufferMinutes = Math.Clamp(spec.BufferMinutes, 0, 240),
            MinimumNoticeMinutes = Math.Clamp(spec.MinimumNoticeMinutes, 0, 60 * 24 * 30),
            TimeZone = ResolveZone(spec.TimeZone).Id,
            Availability = availability.Select(x => x.Trim()).ToList(),
            Location = string.IsNullOrWhiteSpace(spec.Location) ? "Online" : spec.Location.Trim()
        };
        db.EventTypes.Add(et);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("Workspace", "EventTypeCreated", "Success", $"slug={slug}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
        return et;
    }

    /// <summary>Lists event types.</summary>
    /// <remarks>How it works: Organisation filter. Purpose: Scheduling screen.</remarks>
    public Task<List<EventType>> ListEventTypesAsync(StudioPrincipal p, CancellationToken ct = default)
        => db.EventTypes.AsNoTracking().Where(e => e.OrganizationId == p.OrganizationId).OrderBy(e => e.Title).ToListAsync(ct);

    /// <summary>Gets an active event type for public booking.</summary>
    /// <remarks>How it works: 404 when inactive. Purpose: Public booking page.</remarks>
    public async Task<EventType> GetPublicEventTypeAsync(string id, CancellationToken ct = default)
        => await db.EventTypes.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.Active, ct)
           ?? throw StudioException.NotFound("event type not found");

    /// <summary>Free slot start times (UTC) between <paramref name="fromDate"/> and <paramref name="days"/> later.</summary>
    public async Task<List<DateTime>> GetSlotsAsync(string eventTypeId, DateOnly fromDate, int days, CancellationToken ct = default)
    {
        var et = await GetPublicEventTypeAsync(eventTypeId, ct);
        days = Math.Clamp(days, 1, 60);
        var zone = ResolveZone(et.TimeZone);
        var windows = et.Availability.Select(ParseWindow).ToList();
        var now = _clock.GetUtcNow().UtcDateTime;
        var earliest = now.AddMinutes(et.MinimumNoticeMinutes);

        var rangeStart = fromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddDays(-1);
        var rangeEnd = rangeStart.AddDays(days + 2);
        var busy = await db.Bookings.AsNoTracking()
            .Where(b => b.HostAccountId == et.HostAccountId && b.Status == BookingStatus.Confirmed && b.StartUtc < rangeEnd && b.EndUtc > rangeStart)
            .Select(b => new { b.StartUtc, b.EndUtc }).ToListAsync(ct);

        var slots = new List<DateTime>();
        var step = TimeSpan.FromMinutes(et.DurationMinutes + et.BufferMinutes);
        var buffer = TimeSpan.FromMinutes(et.BufferMinutes);
        for (var i = 0; i < days; i++)
        {
            var localDate = fromDate.AddDays(i);
            foreach (var w in windows.Where(w => w.Day == localDate.DayOfWeek))
            {
                var localStart = localDate.ToDateTime(w.From, DateTimeKind.Unspecified);
                var localEnd = localDate.ToDateTime(w.To, DateTimeKind.Unspecified);
                for (var t = localStart; t + TimeSpan.FromMinutes(et.DurationMinutes) <= localEnd; t += step)
                {
                    if (zone.IsInvalidTime(t)) continue;
                    var startUtc = TimeZoneInfo.ConvertTimeToUtc(t, zone);
                    var endUtc = startUtc.AddMinutes(et.DurationMinutes);
                    if (startUtc < earliest) continue;
                    if (busy.Any(b => startUtc < b.EndUtc + buffer && endUtc + buffer > b.StartUtc)) continue;
                    slots.Add(startUtc);
                }
            }
        }
        return slots.Distinct().OrderBy(s => s).ToList();
    }

    /// <summary>Books a slot.</summary>
    /// <remarks>How it works: Validates the request, re-checks the slot is free and stores the booking. Purpose: No double bookings.</remarks>
    public async Task<Booking> BookAsync(string eventTypeId, BookingRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name) || req.Name.Length > 200) throw StudioException.BadRequest("name is required");
        if (!MailAddress.TryCreate(req.Email?.Trim(), out var email)) throw StudioException.BadRequest("a valid email is required");
        var et = await GetPublicEventTypeAsync(eventTypeId, ct);
        var start = DateTime.SpecifyKind(req.StartUtc.Kind == DateTimeKind.Local ? req.StartUtc.ToUniversalTime() : req.StartUtc, DateTimeKind.Utc);

        await BookingLock.WaitAsync(ct);   // single-node serialisation; the slot re-check below is the real guard
        try
        {
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(start, ResolveZone(et.TimeZone)));
            var free = await GetSlotsAsync(eventTypeId, day, 1, ct);
            if (!free.Contains(start)) throw new StudioException(409, "that time is no longer available");
            var booking = new Booking
            {
                OrganizationId = et.OrganizationId,
                EventTypeId = et.Id,
                HostAccountId = et.HostAccountId,
                AttendeeName = req.Name.Trim(),
                AttendeeEmail = email!.Address,
                Notes = Truncate((req.Notes ?? string.Empty).Trim(), 2000),
                StartUtc = start,
                EndUtc = start.AddMinutes(et.DurationMinutes)
            };
            db.Bookings.Add(booking);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("Workspace", "BookingCreated", "Success", $"event={et.Slug} start={start:O}", organizationId: et.OrganizationId, ct: ct);
            return booking;
        }
        finally { BookingLock.Release(); }
    }

    /// <summary>Shortens a string.</summary>
    /// <remarks>How it works: Cuts to the limit. Purpose: Bounded fields.</remarks>
    private static string Truncate(string s, int max) => s.Length > max ? s[..max] : s;

    /// <summary>Lists bookings.</summary>
    /// <remarks>How it works: Organisation filter, optionally with cancelled ones. Purpose: Scheduling screen.</remarks>
    public Task<List<Booking>> ListBookingsAsync(StudioPrincipal p, bool includeCancelled, CancellationToken ct = default)
        => db.Bookings.AsNoTracking()
            .Where(b => b.OrganizationId == p.OrganizationId && (includeCancelled || b.Status == BookingStatus.Confirmed))
            .OrderBy(b => b.StartUtc).ToListAsync(ct);

    /// <summary>Cancels a booking.</summary>
    /// <remarks>How it works: Sets the cancelled flag. Purpose: Scheduling.</remarks>
    public async Task<Booking> CancelAsync(StudioPrincipal p, string id, CancellationToken ct = default)
    {
        var b = await db.Bookings.FirstOrDefaultAsync(x => x.Id == id && x.OrganizationId == p.OrganizationId, ct)
                ?? throw StudioException.NotFound("booking not found");
        b.Status = BookingStatus.Cancelled;
        b.UpdatedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return b;
    }

    /// <summary>Exports a booking as an .ics calendar file.</summary>
    /// <remarks>How it works: Loads the booking and event type, builds the iCalendar text. Purpose: Add to any calendar.</remarks>
    public async Task<string> ToIcsAsync(StudioPrincipal p, string bookingId, CancellationToken ct = default)
    {
        var b = await db.Bookings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == bookingId && x.OrganizationId == p.OrganizationId, ct)
                ?? throw StudioException.NotFound("booking not found");
        var et = await db.EventTypes.AsNoTracking().FirstAsync(e => e.Id == b.EventTypeId, ct);
        return BuildIcs(b, et);
    }

    /// <summary>Builds iCalendar text.</summary>
    /// <remarks>How it works: VEVENT with escaped fields. Purpose: Calendar export.</remarks>
    public static string BuildIcs(Booking b, EventType et)
    {
        static string Esc(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r", "").Replace("\n", "\\n");
        static string Dt(DateTime d) => d.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        void L(string line) => sb.Append(line).Append("\r\n");
        L("BEGIN:VCALENDAR");
        L("VERSION:2.0");
        L("PRODID:-//Blackchamber-X//EN");
        L("METHOD:PUBLISH");
        L("BEGIN:VEVENT");
        L($"UID:{b.Uid}");
        L($"DTSTAMP:{Dt(b.CreatedUtc)}");
        L($"DTSTART:{Dt(b.StartUtc)}");
        L($"DTEND:{Dt(b.EndUtc)}");
        L($"SUMMARY:{Esc(et.Title + " with " + b.AttendeeName)}");
        L($"DESCRIPTION:{Esc(b.Notes)}");
        L($"LOCATION:{Esc(et.Location)}");
        L($"ATTENDEE;CN={Esc(b.AttendeeName)}:mailto:{b.AttendeeEmail}");
        L($"STATUS:{(b.Status == BookingStatus.Cancelled ? "CANCELLED" : "CONFIRMED")}");
        L("END:VEVENT");
        L("END:VCALENDAR");
        return sb.ToString();
    }
}
