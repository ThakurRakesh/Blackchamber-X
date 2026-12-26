using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace BlackchamberX.Infrastructure.Security;

/// <summary>Configuration under "Studio:BotProtection".</summary>
public sealed class BotProtectionOptions
{
    public bool Enabled { get; set; } = true;
    /// <summary>Global ceiling per client IP for every route.</summary>
    public int RequestsPerMinutePerIp { get; set; } = 1200;
    /// <summary>Login / logout / account routes (credential stuffing).</summary>
    public int AuthRequestsPerMinutePerIp { get; set; } = 20;
    /// <summary>Anonymous public routes such as booking pages and share links.</summary>
    public int PublicRequestsPerMinutePerIp { get; set; } = 30;
    public List<string> BlockedUserAgents { get; set; } = new()
    {
        "sqlmap", "nikto", "nmap", "masscan", "zgrab", "nuclei", "wpscan", "dirbuster", "gobuster", "ffuf", "acunetix", "netsparker", "havij", "python-requests/0", "libwww-perl"
    };
    /// <summary>Paths no legitimate client asks for; hitting one puts the IP in the penalty box.</summary>
    public List<string> HoneypotPaths { get; set; } = new()
    {
        "/wp-admin", "/wp-login.php", "/.env", "/.git/config", "/phpmyadmin", "/admin.php", "/xmlrpc.php", "/cgi-bin/", "/server-status", "/actuator/env"
    };
    public int PenaltyMinutes { get; set; } = 15;
    /// <summary>When true, login and public booking require a solved proof-of-work header (X-BCX-PoW).</summary>
    public bool RequireProofOfWork { get; set; }
    /// <summary>Leading zero bits required in SHA-256(challenge ":" nonce). 18 ≈ 0.1-0.5 s in a browser.</summary>
    public int ProofOfWorkDifficulty { get; set; } = 18;
}

public enum BotVerdict { Allow, RateLimited, Blocked, Honeypot, ProofOfWorkRequired }

/// <summary>
/// Bot-interference protection: scanner user-agent blocking, honeypot paths with an IP penalty box,
/// per-IP fixed-window rate limits (global, auth and public tiers) and a stateless, replay-protected
/// proof-of-work challenge (HMAC-signed, so no server storage is needed to issue one).
/// </summary>
public sealed class BotProtectionService
{
    private readonly BotProtectionOptions _o;
    private readonly byte[] _key;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, (long Window, int Count)> _windows = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _penalty = new();
    private readonly ConcurrentDictionary<string, long> _usedChallenges = new();
    private long _lastSweep;

    /// <summary>Creates the bot protection service.</summary>
    /// <remarks>How it works: Stores its dependencies (options, keys, clock). Purpose: Created by dependency injection or by its owner.</remarks>
    public BotProtectionService(BotProtectionOptions options, StudioKeyRing keys, TimeProvider? clock = null)
    {
        _o = options;
        _key = keys.DeriveKey("bot-protection-pow");
        _clock = clock ?? TimeProvider.System;
    }

    public BotProtectionOptions Options => _o;

    public enum Tier { General, Auth, Public }

    /// <summary>Decides whether a request is allowed.</summary>
    /// <remarks>How it works: Blocks scanners and honeypot paths, applies per-IP rate limits and optional proof-of-work. Purpose: Bot-interference protection.</remarks>
    public BotVerdict Evaluate(string ip, string path, string? userAgent, Tier tier, string? powHeader, out int retryAfterSeconds)
    {
        retryAfterSeconds = 0;
        if (!_o.Enabled) return BotVerdict.Allow;
        Sweep();
        var now = _clock.GetUtcNow();

        if (_penalty.TryGetValue(ip, out var until))
        {
            if (until > now) { retryAfterSeconds = (int)Math.Ceiling((until - now).TotalSeconds); return BotVerdict.Blocked; }
            _penalty.TryRemove(ip, out _);
        }
        if (_o.HoneypotPaths.Any(h => path.StartsWith(h, StringComparison.OrdinalIgnoreCase)))
        {
            _penalty[ip] = now.AddMinutes(_o.PenaltyMinutes);
            return BotVerdict.Honeypot;
        }
        if (!string.IsNullOrEmpty(userAgent) && _o.BlockedUserAgents.Any(b => userAgent.Contains(b, StringComparison.OrdinalIgnoreCase)))
            return BotVerdict.Blocked;

        if (!TryAcquire($"g:{ip}", _o.RequestsPerMinutePerIp, now, out retryAfterSeconds)) return BotVerdict.RateLimited;
        if (tier == Tier.Auth && !TryAcquire($"a:{ip}", _o.AuthRequestsPerMinutePerIp, now, out retryAfterSeconds)) return BotVerdict.RateLimited;
        if (tier == Tier.Public && !TryAcquire($"p:{ip}", _o.PublicRequestsPerMinutePerIp, now, out retryAfterSeconds)) return BotVerdict.RateLimited;

        if (_o.RequireProofOfWork && tier is Tier.Auth or Tier.Public && !VerifyProofOfWork(powHeader))
            return BotVerdict.ProofOfWorkRequired;
        return BotVerdict.Allow;
    }

    /// <summary>Takes one request from a per-minute budget.</summary>
    /// <remarks>How it works: Fixed-window counter per key. Purpose: Rate limiting.</remarks>
    private bool TryAcquire(string key, int perMinute, DateTimeOffset now, out int retryAfter)
    {
        var window = now.UtcTicks / TimeSpan.TicksPerMinute;
        var allowed = false;
        _windows.AddOrUpdate(key,
            _ => { allowed = true; return (window, 1); },
            (_, cur) =>
            {
                if (cur.Window != window) { allowed = true; return (window, 1); }
                allowed = cur.Count < Math.Max(1, perMinute);
                return allowed ? (window, cur.Count + 1) : cur;
            });
        retryAfter = allowed ? 0 : 60 - now.Second;
        return allowed;
    }

    /// <summary>Issues "{expiresUnix}.{random}.{hmac}"; valid for two minutes.</summary>
    public (string Challenge, int Difficulty, DateTimeOffset Expires) IssueChallenge()
    {
        var expires = _clock.GetUtcNow().AddMinutes(2);
        var payload = $"{expires.ToUnixTimeSeconds()}.{Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant()}";
        return ($"{payload}.{Mac(payload)}", _o.ProofOfWorkDifficulty, expires);
    }

    /// <summary>Header value is "{challenge}:{nonce}".</summary>
    public bool VerifyProofOfWork(string? header)
    {
        if (string.IsNullOrWhiteSpace(header)) return false;
        var colon = header.LastIndexOf(':');
        if (colon <= 0) return false;
        var challenge = header[..colon];
        var parts = challenge.Split('.');
        if (parts.Length != 3 || !long.TryParse(parts[0], out var exp)) return false;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Mac($"{parts[0]}.{parts[1]}")), Encoding.ASCII.GetBytes(parts[2]))) return false;
        if (_clock.GetUtcNow().ToUnixTimeSeconds() > exp) return false;
        if (!HasLeadingZeroBits(SHA256.HashData(Encoding.UTF8.GetBytes(header)), _o.ProofOfWorkDifficulty)) return false;
        return _usedChallenges.TryAdd(challenge, exp);   // one use per challenge
    }

    /// <summary>Checks a hash has enough leading zero bits.</summary>
    /// <remarks>How it works: Bit masks byte by byte. Purpose: Proof-of-work.</remarks>
    public static bool HasLeadingZeroBits(byte[] hash, int bits)
    {
        for (var i = 0; i < hash.Length && bits > 0; i++, bits -= 8)
        {
            var mask = bits >= 8 ? 0xFF : (0xFF << (8 - bits)) & 0xFF;
            if ((hash[i] & mask) != 0) return false;
        }
        return true;
    }

    /// <summary>Reference solver (used by tests and the CLI; the web console runs the same loop in JS).</summary>
    public static string Solve(string challenge, int difficulty)
    {
        for (long n = 0; ; n++)
        {
            var candidate = $"{challenge}:{n}";
            if (HasLeadingZeroBits(SHA256.HashData(Encoding.UTF8.GetBytes(candidate)), difficulty)) return candidate;
        }
    }

    /// <summary>Signs a challenge.</summary>
    /// <remarks>How it works: HMAC-SHA-256, shortened. Purpose: Challenges cannot be forged.</remarks>
    private string Mac(string payload) => Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(payload)))[..32].ToLowerInvariant();

    /// <summary>Removes old counters.</summary>
    /// <remarks>How it works: Drops expired windows. Purpose: Bounded memory.</remarks>
    private void Sweep()
    {
        var now = _clock.GetUtcNow();
        var minute = now.UtcTicks / TimeSpan.TicksPerMinute;
        if (Interlocked.Exchange(ref _lastSweep, minute) == minute) return;
        foreach (var (k, v) in _windows) if (v.Window < minute - 1) _windows.TryRemove(k, out _);
        foreach (var (k, v) in _penalty) if (v < now) _penalty.TryRemove(k, out _);
        var unix = now.ToUnixTimeSeconds();
        foreach (var (k, v) in _usedChallenges) if (v < unix) _usedChallenges.TryRemove(k, out _);
    }
}
