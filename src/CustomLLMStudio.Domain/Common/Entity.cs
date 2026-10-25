namespace CustomLLMStudio.Domain.Common;

/// <summary>Base for all persistent aggregates. GUID string keys, UTC timestamps.</summary>
public abstract class Entity
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedUtc { get; set; }
}

/// <summary>Everything is scoped to one organization (tenant boundary).</summary>
public abstract class TenantEntity : Entity
{
    public string OrganizationId { get; set; } = string.Empty;
}
