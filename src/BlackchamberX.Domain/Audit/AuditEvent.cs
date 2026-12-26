using BlackchamberX.Domain.Common;

namespace BlackchamberX.Domain.Audit;

/// <summary>
/// Append-only security/operational event. Never contains secrets. Events form a hash chain:
/// Hash = SHA-384(PrevHash || canonical(event)), so deletion, insertion or edits anywhere in the
/// log are detectable by re-walking the chain.
/// </summary>
public sealed class AuditEvent : Entity
{
    public long Sequence { get; set; }
    public string? OrganizationId { get; set; }
    public string? AccountId { get; set; }
    public string? AgentId { get; set; }
    public string Category { get; set; } = string.Empty;   // Security | Model | Agent | Training | Data | Api
    public string Action { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;    // Allowed | Denied | Success | Failure
    public string? Detail { get; set; }
    public string PrevHash { get; set; } = string.Empty;
    public string Hash { get; set; } = string.Empty;

    /// <summary>Returns the canonical text that is hashed.</summary>
    /// <remarks>How it works: Joins the event fields with a unit separator in a fixed order and format. Purpose: Makes the audit hash chain reproducible.</remarks>
    public string Canonical()
        => string.Join('\u001f', Sequence, Id, DateTime.SpecifyKind(CreatedUtc, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffffff", System.Globalization.CultureInfo.InvariantCulture), OrganizationId, AccountId, AgentId,
            Category, Action, Outcome, Detail);
}

/// <summary>A recorded approval used for two-person-integrity actions (e.g. promoting a trained model).</summary>
public sealed class Approval : TenantEntity
{
    public string SubjectType { get; set; } = string.Empty;   // TrainingJob | AgentVersion
    public string SubjectId { get; set; } = string.Empty;
    public string RequestedByAccountId { get; set; } = string.Empty;
    public string ApprovedByAccountId { get; set; } = string.Empty;
    public string? Comment { get; set; }
}
