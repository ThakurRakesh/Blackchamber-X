using CustomLLMStudio.Domain.Common;

namespace CustomLLMStudio.Domain.Workspace;

// ---------------------------------------------------------------------------------------------
// Project management — re-implemented in .NET with attribution to OpenProject's
// project / work-package model (status, type, priority, assignee, dates, progress).
// ---------------------------------------------------------------------------------------------

public enum WorkPackageType { Task = 0, Feature = 1, Bug = 2, Milestone = 3, Epic = 4 }
public enum WorkPackageStatus { New = 0, InProgress = 1, OnHold = 2, Review = 3, Done = 4, Rejected = 5 }
public enum WorkPackagePriority { Low = 0, Normal = 1, High = 2, Immediate = 3 }

public sealed class Project : TenantEntity
{
    public string Name { get; set; } = string.Empty;
    public string Identifier { get; set; } = string.Empty;   // url-safe slug, unique per org
    public string Description { get; set; } = string.Empty;
    public string OwnerAccountId { get; set; } = string.Empty;
    public bool Archived { get; set; }
}

public sealed class WorkPackage : TenantEntity
{
    public string ProjectId { get; set; } = string.Empty;
    public int Number { get; set; }                           // #1, #2 … per project
    public string Subject { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public WorkPackageType Type { get; set; } = WorkPackageType.Task;
    public WorkPackageStatus Status { get; set; } = WorkPackageStatus.New;
    public WorkPackagePriority Priority { get; set; } = WorkPackagePriority.Normal;
    public string? AssigneeAccountId { get; set; }
    public string? ParentId { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public double EstimatedHours { get; set; }
    public double SpentHours { get; set; }
    public int PercentDone { get; set; }
    public bool IsClosed => Status is WorkPackageStatus.Done or WorkPackageStatus.Rejected;
}

// ---------------------------------------------------------------------------------------------
// Scheduling — re-implemented in .NET with attribution to cal.diy / Cal.com's event-type,
// availability and booking model.
// ---------------------------------------------------------------------------------------------

public sealed class EventType : TenantEntity
{
    public string HostAccountId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int DurationMinutes { get; set; } = 30;
    public int BufferMinutes { get; set; }
    public int MinimumNoticeMinutes { get; set; } = 60;
    /// <summary>IANA or Windows time-zone id used to interpret the availability windows.</summary>
    public string TimeZone { get; set; } = "UTC";
    /// <summary>Weekly windows, e.g. "Mon 09:00-17:00".</summary>
    public List<string> Availability { get; set; } = new() { "Mon 09:00-17:00", "Tue 09:00-17:00", "Wed 09:00-17:00", "Thu 09:00-17:00", "Fri 09:00-17:00" };
    public string Location { get; set; } = "Online";
    public bool Active { get; set; } = true;
}

public enum BookingStatus { Confirmed = 0, Cancelled = 1 }

public sealed class Booking : TenantEntity
{
    public string EventTypeId { get; set; } = string.Empty;
    public string HostAccountId { get; set; } = string.Empty;
    public string AttendeeName { get; set; } = string.Empty;
    public string AttendeeEmail { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public BookingStatus Status { get; set; } = BookingStatus.Confirmed;
    public string Uid { get; set; } = Guid.NewGuid().ToString("N") + "@clms";
}

// ---------------------------------------------------------------------------------------------
// Media library — speech (VoiceStudio), generated images (open-higgsfield) and screen / audio
// recordings (Cap). Binary content lives AES-256-GCM encrypted in IArtifactStorage.
// ---------------------------------------------------------------------------------------------

public enum MediaKind { Speech = 0, Image = 1, Recording = 2 }

public sealed class MediaAsset : TenantEntity
{
    public string OwnerAccountId { get; set; } = string.Empty;
    public MediaKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public string FileName { get; set; } = string.Empty;
    public string StoragePath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha384 { get; set; } = string.Empty;
    /// <summary>Prompt used for generated media, or the transcript for recordings.</summary>
    public string Prompt { get; set; } = string.Empty;
    public string Transcript { get; set; } = string.Empty;
    public double DurationSeconds { get; set; }
    public string Generator { get; set; } = string.Empty;
}
