using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Workspace;

namespace BlackchamberX.Tests;

public class WorkspaceUnitTests
{
    /// <summary>Builds a bot protection service.</summary>
    /// <remarks>How it works: With the given or default options and a test clock. Purpose: Bot protection tests.</remarks>
    private static BotProtectionService Bots(BotProtectionOptions? o = null)
        => new(o ?? new BotProtectionOptions { ProofOfWorkDifficulty = 8 }, new StudioKeyRing(new byte[32]));

    /// <summary>Test: Proof of work verifies once and rejects forgery.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Proof_of_work_verifies_once_and_rejects_forgery()
    {
        var bots = Bots();
        var (challenge, difficulty, _) = bots.IssueChallenge();
        var solved = BotProtectionService.Solve(challenge, difficulty);
        Assert.True(bots.VerifyProofOfWork(solved));
        Assert.False(bots.VerifyProofOfWork(solved));                         // replay
        var forged = challenge[..^4] + "0000";
        Assert.False(bots.VerifyProofOfWork(BotProtectionService.Solve(forged, difficulty)));
    }

    /// <summary>Test: Rate limit and honeypot penalty box.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Rate_limit_and_honeypot_penalty_box()
    {
        var bots = Bots(new BotProtectionOptions { AuthRequestsPerMinutePerIp = 3 });
        for (var i = 0; i < 3; i++) Assert.Equal(BotVerdict.Allow, bots.Evaluate("1.2.3.4", "/studio/auth/login", "x", BotProtectionService.Tier.Auth, null, out _));
        Assert.Equal(BotVerdict.RateLimited, bots.Evaluate("1.2.3.4", "/studio/auth/login", "x", BotProtectionService.Tier.Auth, null, out var retry));
        Assert.InRange(retry, 1, 60);
        Assert.Equal(BotVerdict.Honeypot, bots.Evaluate("9.9.9.9", "/wp-login.php", "x", BotProtectionService.Tier.General, null, out _));
        Assert.Equal(BotVerdict.Blocked, bots.Evaluate("9.9.9.9", "/healthz", "x", BotProtectionService.Tier.General, null, out _));
        Assert.Equal(BotVerdict.Allow, bots.Evaluate("5.5.5.5", "/healthz", "Mozilla/5.0", BotProtectionService.Tier.General, null, out _));
    }

    /// <summary>Test: Srt parser reads whisper output.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Srt_parser_reads_whisper_output()
    {
        var segs = WhisperTranscriber.ParseSrt("1\n00:00:00,000 --> 00:00:02,500\nHello there.\n\n2\n00:00:02,500 --> 00:00:04,000\nGeneral Kenobi.\n");
        Assert.Equal(2, segs.Count);
        Assert.Equal("General Kenobi.", segs[1].Text);
        Assert.Equal(TimeSpan.FromSeconds(4), segs[1].End);
    }

    /// <summary>Test: Availability windows parse.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Theory]
    [InlineData("Mon 09:00-17:00", DayOfWeek.Monday)]
    [InlineData("saturday 10:30-11:00", DayOfWeek.Saturday)]
    public void Availability_windows_parse(string text, DayOfWeek day) => Assert.Equal(day, SchedulingService.ParseWindow(text).Day);

    /// <summary>Test: Seo counts syllables and flags noindex.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Seo_counts_syllables_and_flags_noindex()
    {
        Assert.Equal(3, SeoAnalyzer.CountSyllables("computer"));
        var r = SeoAnalyzer.Analyze("<meta name=robots content=noindex><title>x</title>");
        Assert.True(r.NoIndex);
        Assert.Contains(r.Issues, i => i.Code == "noindex");
    }
}
