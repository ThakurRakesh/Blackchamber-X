using CustomLLMStudio.Domain.Common;
using CustomLLMStudio.Domain.Security;

namespace CustomLLMStudio.Domain.Identity;

public enum AccountType
{
    SuperAdmin,
    OrgAdmin,
    User,
    Guest,
    ReadOnly,
    Service
}

public sealed class Organization : Entity
{
    public string Name { get; set; } = string.Empty;
}

public sealed class Account : TenantEntity
{
    public string Email { get; set; } = string.Empty;

    /// <summary>Argon2id encoded string (salt + parameters embedded). Never plaintext.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    public AccountType AccountType { get; set; } = AccountType.User;
    public bool IsLocked { get; set; }
    public int FailedLogins { get; set; }
    public DateTime? LockedUntilUtc { get; set; }

    /// <summary>Personnel clearance level. Guests are always Unclassified regardless of this value.</summary>
    public ClassificationLevel Clearance { get; set; } = ClassificationLevel.Unclassified;

    /// <summary>Need-to-know compartments granted to this person.</summary>
    public List<string> Compartments { get; set; } = new();

    /// <summary>Guests and read-only accounts never inherit elevated rights.</summary>
    public bool IsPrivileged => AccountType is AccountType.SuperAdmin or AccountType.OrgAdmin;

    /// <summary>Effective clearance label. Guest/ReadOnly accounts are capped at Unclassified with no compartments.</summary>
    public SecurityLabel ClearanceLabel => AccountType is AccountType.Guest
        ? SecurityLabel.Unclassified
        : SecurityLabel.Of(Clearance, Compartments);

    public bool CanAuthorAgents => AccountType is AccountType.SuperAdmin or AccountType.OrgAdmin or AccountType.User;
}

/// <summary>
/// An API key for the Ollama/OpenAI-compatible endpoints. Only the SHA-384 of the secret is
/// stored; the plaintext is shown once at creation.
/// </summary>
public sealed class ApiKey : TenantEntity
{
    public string AccountId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;     // first chars, for identification only
    public string SecretSha384 { get; set; } = string.Empty;
    public DateTime? ExpiresUtc { get; set; }
    public bool Revoked { get; set; }

    /// <summary>Optional: restrict this key to a set of agents (empty = all agents the account can use).</summary>
    public List<string> AgentIds { get; set; } = new();
}

public sealed class Session : TenantEntity
{
    public string AccountId { get; set; } = string.Empty;
    public string TokenSha384 { get; set; } = string.Empty;
    public DateTime ExpiresUtc { get; set; }
    public bool Revoked { get; set; }
}
