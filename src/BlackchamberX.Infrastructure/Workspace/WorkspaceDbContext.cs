using System.Text.Json;
using BlackchamberX.Domain.Workspace;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BlackchamberX.Infrastructure.Workspace;

/// <summary>
/// Separate SQLite database (workspace.db) for the productivity modules: projects, scheduling and
/// the media library. Kept apart from studio.db so existing installs pick the new tables up with
/// EnsureCreated without a migration.
/// </summary>
public sealed class WorkspaceDbContext : DbContext
{
    /// <summary>Creates the workspace db context.</summary>
    /// <remarks>How it works: Stores its dependencies (options, options). Purpose: Created by dependency injection or by its owner.</remarks>
    public WorkspaceDbContext(DbContextOptions<WorkspaceDbContext> options) : base(options) { }

    public DbSet<Project> Projects => Set<Project>();
    public DbSet<WorkPackage> WorkPackages => Set<WorkPackage>();
    public DbSet<EventType> EventTypes => Set<EventType>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();

    /// <summary>Configures the workspace database model.</summary>
    /// <remarks>How it works: Keys, indexes and list converters. Purpose: EF Core schema.</remarks>
    protected override void OnModelCreating(ModelBuilder b)
    {
        var strings = new ValueConverter<List<string>, string>(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>());
        var stringsCompare = new ValueComparer<List<string>>(
            (a, c) => a!.SequenceEqual(c!), a => a.Aggregate(0, (h, s) => HashCode.Combine(h, s.GetHashCode())), a => a.ToList());

        b.Entity<Project>().HasIndex(p => new { p.OrganizationId, p.Identifier }).IsUnique();
        b.Entity<WorkPackage>().HasIndex(w => new { w.ProjectId, w.Number }).IsUnique();
        b.Entity<WorkPackage>().Ignore(w => w.IsClosed);
        b.Entity<EventType>().HasIndex(e => new { e.OrganizationId, e.Slug }).IsUnique();
        b.Entity<EventType>().Property(e => e.Availability).HasConversion(strings, stringsCompare);
        b.Entity<Booking>().HasIndex(x => new { x.HostAccountId, x.StartUtc });
        b.Entity<MediaAsset>().HasIndex(m => new { m.OrganizationId, m.Kind });
    }
}
