using System.Text.RegularExpressions;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Workspace;
using BlackchamberX.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Infrastructure.Workspace;

public sealed record ProjectSpec(string Name, string? Identifier, string? Description);
public sealed record WorkPackageSpec(
    string Subject,
    string? Description = null,
    WorkPackageType Type = WorkPackageType.Task,
    WorkPackagePriority Priority = WorkPackagePriority.Normal,
    string? AssigneeAccountId = null,
    string? ParentId = null,
    DateOnly? StartDate = null,
    DateOnly? DueDate = null,
    double EstimatedHours = 0);
public sealed record WorkPackagePatch(
    string? Subject = null,
    string? Description = null,
    WorkPackageStatus? Status = null,
    WorkPackagePriority? Priority = null,
    string? AssigneeAccountId = null,
    DateOnly? DueDate = null,
    int? PercentDone = null,
    double? SpentHours = null);
public sealed record ProjectSummary(Project Project, int Total, int Open, int Closed, int Overdue, double EstimatedHours, double SpentHours, int PercentDone);

/// <summary>OpenProject-style projects and work packages, tenant-isolated per organization.</summary>
public sealed partial class ProjectService(WorkspaceDbContext db, IAuditSink audit)
{
    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex NonSlug();

    /// <summary>Makes a URL slug.</summary>
    /// <remarks>How it works: Lower-case, dashes for other characters. Purpose: Project identifiers.</remarks>
    public static string Slugify(string s)
    {
        var slug = NonSlug().Replace(s.Trim().ToLowerInvariant(), "-").Trim('-');
        return slug.Length == 0 ? "project" : slug.Length > 60 ? slug[..60].Trim('-') : slug;
    }

    /// <summary>Creates a project.</summary>
    /// <remarks>How it works: Validates and stores it with a unique identifier. Purpose: Project tracking.</remarks>
    public async Task<Project> CreateProjectAsync(StudioPrincipal p, ProjectSpec spec, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(spec.Name)) throw StudioException.BadRequest("project name is required");
        var identifier = Slugify(string.IsNullOrWhiteSpace(spec.Identifier) ? spec.Name : spec.Identifier);
        if (await db.Projects.AnyAsync(x => x.OrganizationId == p.OrganizationId && x.Identifier == identifier, ct))
            throw StudioException.BadRequest($"project identifier '{identifier}' already exists");
        var project = new Project
        {
            OrganizationId = p.OrganizationId,
            Name = spec.Name.Trim(),
            Identifier = identifier,
            Description = spec.Description?.Trim() ?? string.Empty,
            OwnerAccountId = p.AccountId
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("Workspace", "ProjectCreated", "Success", $"project={identifier}", p.AccountId, organizationId: p.OrganizationId, ct: ct);
        return project;
    }

    /// <summary>Lists active projects.</summary>
    /// <remarks>How it works: Organisation filter, not archived. Purpose: Projects screen.</remarks>
    public Task<List<Project>> ListProjectsAsync(StudioPrincipal p, CancellationToken ct = default)
        => db.Projects.AsNoTracking().Where(x => x.OrganizationId == p.OrganizationId && !x.Archived)
            .OrderBy(x => x.Name).ToListAsync(ct);

    /// <summary>Gets a project by id or identifier.</summary>
    /// <remarks>How it works: Organisation filter or 404. Purpose: Project pages.</remarks>
    public async Task<Project> GetProjectAsync(StudioPrincipal p, string idOrIdentifier, CancellationToken ct = default)
        => await db.Projects.FirstOrDefaultAsync(x => x.OrganizationId == p.OrganizationId
               && (x.Id == idOrIdentifier || x.Identifier == idOrIdentifier), ct)
           ?? throw StudioException.NotFound("project not found");

    /// <summary>Creates a work package.</summary>
    /// <remarks>How it works: Validates, numbers it within the project, stores it. Purpose: Task tracking.</remarks>
    public async Task<WorkPackage> CreateWorkPackageAsync(StudioPrincipal p, string projectId, WorkPackageSpec spec, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(spec.Subject)) throw StudioException.BadRequest("subject is required");
        var project = await GetProjectAsync(p, projectId, ct);
        if (spec.ParentId is not null && !await db.WorkPackages.AnyAsync(w => w.Id == spec.ParentId && w.ProjectId == project.Id, ct))
            throw StudioException.BadRequest("parent work package not found in this project");
        if (spec.StartDate is { } s && spec.DueDate is { } d && d < s)
            throw StudioException.BadRequest("due date is before start date");
        var next = (await db.WorkPackages.Where(w => w.ProjectId == project.Id).MaxAsync(w => (int?)w.Number, ct) ?? 0) + 1;
        var wp = new WorkPackage
        {
            OrganizationId = p.OrganizationId,
            ProjectId = project.Id,
            Number = next,
            Subject = spec.Subject.Trim(),
            Description = spec.Description?.Trim() ?? string.Empty,
            Type = spec.Type,
            Priority = spec.Priority,
            AssigneeAccountId = spec.AssigneeAccountId,
            ParentId = spec.ParentId,
            StartDate = spec.StartDate,
            DueDate = spec.DueDate,
            EstimatedHours = Math.Max(0, spec.EstimatedHours)
        };
        db.WorkPackages.Add(wp);
        await db.SaveChangesAsync(ct);
        return wp;
    }

    /// <summary>Lists work packages.</summary>
    /// <remarks>How it works: Project, status and assignee filters. Purpose: Boards and lists.</remarks>
    public async Task<List<WorkPackage>> ListWorkPackagesAsync(StudioPrincipal p, string projectId, WorkPackageStatus? status, string? assignee, CancellationToken ct = default)
    {
        var project = await GetProjectAsync(p, projectId, ct);
        var q = db.WorkPackages.AsNoTracking().Where(w => w.ProjectId == project.Id);
        if (status is { } st) q = q.Where(w => w.Status == st);
        if (!string.IsNullOrWhiteSpace(assignee)) q = q.Where(w => w.AssigneeAccountId == assignee);
        return await q.OrderBy(w => w.Number).ToListAsync(ct);
    }

    /// <summary>Updates a work package.</summary>
    /// <remarks>How it works: Applies the changed fields. Purpose: Task tracking.</remarks>
    public async Task<WorkPackage> UpdateWorkPackageAsync(StudioPrincipal p, string id, WorkPackagePatch patch, CancellationToken ct = default)
    {
        var wp = await db.WorkPackages.FirstOrDefaultAsync(w => w.Id == id && w.OrganizationId == p.OrganizationId, ct)
                 ?? throw StudioException.NotFound("work package not found");
        if (patch.Subject is { Length: > 0 } subj) wp.Subject = subj.Trim();
        if (patch.Description is not null) wp.Description = patch.Description.Trim();
        if (patch.Priority is { } pr) wp.Priority = pr;
        if (patch.AssigneeAccountId is not null) wp.AssigneeAccountId = patch.AssigneeAccountId.Length == 0 ? null : patch.AssigneeAccountId;
        if (patch.DueDate is { } due) wp.DueDate = due;
        if (patch.SpentHours is { } h) wp.SpentHours = Math.Max(0, h);
        if (patch.PercentDone is { } pct) wp.PercentDone = Math.Clamp(pct, 0, 100);
        if (patch.Status is { } status)
        {
            wp.Status = status;
            if (status == WorkPackageStatus.Done) wp.PercentDone = 100;
        }
        wp.UpdatedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return wp;
    }

    /// <summary>Deletes a work package.</summary>
    /// <remarks>How it works: Organisation filter. Purpose: Clean-up.</remarks>
    public async Task DeleteWorkPackageAsync(StudioPrincipal p, string id, CancellationToken ct = default)
    {
        var wp = await db.WorkPackages.FirstOrDefaultAsync(w => w.Id == id && w.OrganizationId == p.OrganizationId, ct)
                 ?? throw StudioException.NotFound("work package not found");
        foreach (var child in db.WorkPackages.Where(w => w.ParentId == id)) child.ParentId = wp.ParentId;
        db.WorkPackages.Remove(wp);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Summarises a project.</summary>
    /// <remarks>How it works: Counts, overdue items, hours and percent done. Purpose: Project dashboard.</remarks>
    public async Task<ProjectSummary> SummaryAsync(StudioPrincipal p, string projectId, CancellationToken ct = default)
    {
        var project = await GetProjectAsync(p, projectId, ct);
        var all = await db.WorkPackages.AsNoTracking().Where(w => w.ProjectId == project.Id).ToListAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var closed = all.Count(w => w.IsClosed);
        var est = all.Sum(w => w.EstimatedHours);
        var pct = all.Count == 0 ? 0
            : est > 0 ? (int)Math.Round(all.Sum(w => w.EstimatedHours * w.PercentDone) / est)
            : (int)Math.Round(all.Average(w => (double)w.PercentDone));
        return new ProjectSummary(project, all.Count, all.Count - closed, closed,
            all.Count(w => !w.IsClosed && w.DueDate is { } d && d < today), est, all.Sum(w => w.SpentHours), pct);
    }
}
