using System.Security.Cryptography;
using System.Text;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Identity;
using BlackchamberX.Domain.Security;
using BlackchamberX.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BlackchamberX.Infrastructure.Services;

/// <summary>Thrown for expected, user-facing failures; the API maps it to a status code.</summary>
public sealed class StudioException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;

    /// <summary>Creates a 403 error.</summary>
    /// <remarks>How it works: Status 403 with the message. Purpose: Access denied.</remarks>
    public static StudioException Forbidden(string m) => new(403, m);
    /// <summary>Creates a 404 error.</summary>
    /// <remarks>How it works: Status 404. Purpose: Not found.</remarks>
    public static StudioException NotFound(string m) => new(404, m);
    /// <summary>Creates a 400 error.</summary>
    /// <remarks>How it works: Status 400. Purpose: Bad input.</remarks>
    public static StudioException BadRequest(string m) => new(400, m);
    /// <summary>Creates a 409 error.</summary>
    /// <remarks>How it works: Status 409. Purpose: Conflicts such as duplicate names.</remarks>
    public static StudioException Conflict(string m) => new(409, m);
    /// <summary>Creates a 401 error.</summary>
    /// <remarks>How it works: Status 401. Purpose: Sign-in required.</remarks>
    public static StudioException Unauthorized(string m = "authentication required") => new(401, m);
}

/// <summary>The authenticated caller. Built only from a verified session or API key.</summary>
public sealed record StudioPrincipal(Account Account, ApiKey? ApiKey)
{
    public string OrganizationId => Account.OrganizationId;
    public string AccountId => Account.Id;
    public SecurityLabel Clearance => Account.ClearanceLabel;
    public bool IsPrivileged => Account.IsPrivileged;
}

public sealed class SecurityOptions
{
    public int MaxFailedLogins { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public int SessionHours { get; set; } = 8;
    public int MinPasswordLength { get; set; } = 12;
}

public sealed record CreateAccountRequest(string Email, string Password, AccountType AccountType,
    ClassificationLevel Clearance = ClassificationLevel.Unclassified, List<string>? Compartments = null);

public sealed class AuthService
{
    public const string ApiKeyPrefix = "clms_";

    private readonly StudioDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IAuditSink _audit;
    private readonly SecurityOptions _options;

    /// <summary>Creates the auth service.</summary>
    /// <remarks>How it works: Stores its dependencies (db, hasher, audit, options). Purpose: Created by dependency injection or by its owner.</remarks>
    public AuthService(StudioDbContext db, IPasswordHasher hasher, IAuditSink audit, SecurityOptions options)
    {
        _db = db;
        _hasher = hasher;
        _audit = audit;
        _options = options;
    }

    /// <summary>Hashes a string with SHA-384.</summary>
    /// <remarks>How it works: Hex digest. Purpose: Stores session and API-key hashes, not tokens.</remarks>
    public static string Sha384(string s) => Convert.ToHexString(SHA384.HashData(Encoding.UTF8.GetBytes(s)));

    /// <summary>Signs a user in.</summary>
    /// <remarks>How it works: Checks lockout and the Argon2id hash, counts failures, creates a session token. Purpose: Sign-in.</remarks>
    public async Task<(string Token, DateTime Expires, Account Account)> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        var account = await _db.Accounts.FirstOrDefaultAsync(a => a.Email == email.Trim().ToLowerInvariant(), ct);
        // same message for unknown user and bad password: no account enumeration
        const string generic = "invalid email or password";
        if (account is null)
        {
            _hasher.Verify(password, "$argon2id$v=19$m=65536,t=3,p=4$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="); // equalize timing
            await _audit.WriteAsync("Security", "Login", "Denied", "unknown account", ct: ct);
            throw StudioException.Unauthorized(generic);
        }

        if (account.LockedUntilUtc is { } until && until > DateTime.UtcNow)
        {
            await _audit.WriteAsync("Security", "Login", "Denied", "account locked", account.Id, organizationId: account.OrganizationId, ct: ct);
            throw StudioException.Unauthorized("account temporarily locked");
        }
        if (account.IsLocked)
        {
            await _audit.WriteAsync("Security", "Login", "Denied", "account disabled", account.Id, organizationId: account.OrganizationId, ct: ct);
            throw StudioException.Unauthorized(generic);
        }

        if (!_hasher.Verify(password, account.PasswordHash))
        {
            account.FailedLogins++;
            if (account.FailedLogins >= _options.MaxFailedLogins)
            {
                account.LockedUntilUtc = DateTime.UtcNow.AddMinutes(_options.LockoutMinutes);
                account.FailedLogins = 0;
            }
            await _db.SaveChangesAsync(ct);
            await _audit.WriteAsync("Security", "Login", "Denied", "bad password", account.Id, organizationId: account.OrganizationId, ct: ct);
            throw StudioException.Unauthorized(generic);
        }

        account.FailedLogins = 0;
        account.LockedUntilUtc = null;
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var session = new Session
        {
            OrganizationId = account.OrganizationId,
            AccountId = account.Id,
            TokenSha384 = Sha384(token),
            ExpiresUtc = DateTime.UtcNow.AddHours(_options.SessionHours)
        };
        _db.Sessions.Add(session);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Security", "Login", "Success", null, account.Id, organizationId: account.OrganizationId, ct: ct);
        return (token, session.ExpiresUtc, account);
    }

    /// <summary>Ends a session.</summary>
    /// <remarks>How it works: Deletes the session by token hash. Purpose: Sign-out.</remarks>
    public async Task LogoutAsync(string token, CancellationToken ct = default)
    {
        var hash = Sha384(token);
        var s = await _db.Sessions.FirstOrDefaultAsync(x => x.TokenSha384 == hash, ct);
        if (s is null) return;
        s.Revoked = true;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Security", "Logout", "Success", null, s.AccountId, organizationId: s.OrganizationId, ct: ct);
    }

    /// <summary>Resolves a bearer credential (session token or API key) to a principal, or null.</summary>
    public async Task<StudioPrincipal?> AuthenticateAsync(string bearer, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(bearer)) return null;
        var hash = Sha384(bearer.Trim());
        var now = DateTime.UtcNow;

        if (bearer.StartsWith(ApiKeyPrefix, StringComparison.Ordinal))
        {
            var key = await _db.ApiKeys.AsNoTracking().FirstOrDefaultAsync(k => k.SecretSha384 == hash, ct);
            if (key is null || key.Revoked || key.ExpiresUtc is { } exp && exp < now) return null;
            var acct = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == key.AccountId, ct);
            return acct is null || acct.IsLocked ? null : new StudioPrincipal(acct, key);
        }

        var session = await _db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.TokenSha384 == hash, ct);
        if (session is null || session.Revoked || session.ExpiresUtc < now) return null;
        var account = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == session.AccountId, ct);
        return account is null || account.IsLocked ? null : new StudioPrincipal(account, null);
    }

    /// <summary>Creates an API key; the plaintext is returned once and never stored.</summary>
    public async Task<(string Secret, ApiKey Key)> CreateApiKeyAsync(StudioPrincipal caller, string name, int? daysValid,
        List<string>? agentIds, CancellationToken ct = default)
    {
        if (caller.Account.AccountType == AccountType.Guest) throw StudioException.Forbidden("guests cannot create API keys");
        var secret = ApiKeyPrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var key = new ApiKey
        {
            OrganizationId = caller.OrganizationId,
            AccountId = caller.AccountId,
            Name = name,
            Prefix = secret[..12],
            SecretSha384 = Sha384(secret),
            ExpiresUtc = daysValid is > 0 ? DateTime.UtcNow.AddDays(daysValid.Value) : null,
            AgentIds = agentIds ?? new List<string>()
        };
        _db.ApiKeys.Add(key);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Security", "ApiKeyCreate", "Success", $"prefix={key.Prefix}", caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        return (secret, key);
    }

    /// <summary>Revokes an API key.</summary>
    /// <remarks>How it works: Marks it revoked and audits. Purpose: Key rotation.</remarks>
    public async Task RevokeApiKeyAsync(StudioPrincipal caller, string keyId, CancellationToken ct = default)
    {
        var key = await _db.ApiKeys.FirstOrDefaultAsync(k => k.Id == keyId && k.OrganizationId == caller.OrganizationId, ct)
                  ?? throw StudioException.NotFound("API key not found");
        if (key.AccountId != caller.AccountId && !caller.IsPrivileged) throw StudioException.Forbidden("not your key");
        key.Revoked = true;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Security", "ApiKeyRevoke", "Success", $"prefix={key.Prefix}", caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
    }

    /// <summary>
    /// Admins create accounts. A creator can never grant a clearance or compartment they don't hold,
    /// only a SuperAdmin can create admins, and guests are always Unclassified.
    /// </summary>
    public async Task<Account> CreateAccountAsync(StudioPrincipal caller, CreateAccountRequest req, CancellationToken ct = default)
    {
        if (!caller.IsPrivileged) throw StudioException.Forbidden("only administrators can create accounts");
        if (req.AccountType is AccountType.SuperAdmin or AccountType.OrgAdmin && caller.Account.AccountType != AccountType.SuperAdmin)
            throw StudioException.Forbidden("only a super administrator can create administrators");
        ValidatePassword(req.Password);

        var label = SecurityLabel.Of(req.AccountType == AccountType.Guest ? ClassificationLevel.Unclassified : req.Clearance,
            req.AccountType == AccountType.Guest ? null : req.Compartments);
        if (!caller.Clearance.Dominates(label))
            throw StudioException.Forbidden($"cannot grant clearance {label.Marking} above your own");

        var email = req.Email.Trim().ToLowerInvariant();
        if (await _db.Accounts.AnyAsync(a => a.Email == email, ct)) throw StudioException.BadRequest("email already registered");

        var account = new Account
        {
            OrganizationId = caller.OrganizationId,
            Email = email,
            PasswordHash = _hasher.Hash(req.Password),
            AccountType = req.AccountType,
            Clearance = label.Level,
            Compartments = label.Compartments.ToList()
        };
        _db.Accounts.Add(account);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Security", "AccountCreate", "Success", $"{email} type={req.AccountType} clearance={label.Marking}",
            caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        return account;
    }

    /// <summary>Checks a new password's strength.</summary>
    /// <remarks>How it works: Minimum length and character variety. Purpose: Strong passwords.</remarks>
    public void ValidatePassword(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < _options.MinPasswordLength)
            throw StudioException.BadRequest($"password must be at least {_options.MinPasswordLength} characters");
        var classes = new[] { password.Any(char.IsUpper), password.Any(char.IsLower), password.Any(char.IsDigit), password.Any(c => !char.IsLetterOrDigit(c)) };
        if (classes.Count(x => x) < 3)
            throw StudioException.BadRequest("password needs at least three of: upper case, lower case, digit, symbol");
    }

    /// <summary>First run: create the organization and super administrator if the database is empty.</summary>
    public async Task<bool> BootstrapAsync(string orgName, string email, string password, ClassificationLevel clearance,
        IEnumerable<string>? compartments, CancellationToken ct = default)
    {
        if (await _db.Accounts.AnyAsync(ct)) return false;
        ValidatePassword(password);
        var org = new Organization { Name = orgName };
        _db.Organizations.Add(org);
        _db.Accounts.Add(new Account
        {
            OrganizationId = org.Id,
            Email = email.Trim().ToLowerInvariant(),
            PasswordHash = _hasher.Hash(password),
            AccountType = AccountType.SuperAdmin,
            Clearance = clearance,
            Compartments = SecurityLabel.Normalize(compartments).ToList()
        });
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Security", "Bootstrap", "Success", $"org={orgName} admin={email}", organizationId: org.Id, ct: ct);
        return true;
    }
}
