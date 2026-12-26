using System.Text.RegularExpressions;

namespace BlackchamberX.Application.Guardrails;

public sealed record InjectionVerdict(bool IsInjection, double Score, IReadOnlyList<string> Signals);

/// <summary>
/// Heuristic detector for prompt-injection and jailbreak attempts in user input and in retrieved
/// content. It is a defense-in-depth layer, not the primary control: scope is enforced by
/// <see cref="Domain.Agents.AgentScopePolicy"/> regardless of what this detector says.
/// </summary>
public sealed class PromptInjectionDetector
{
    /// <summary>Weighted rules that recognise prompt-injection attempts.</summary>
    /// <remarks>How it works: Regexes for instruction overrides, role-play, template tokens and exfiltration. Purpose: Feed the injection score.</remarks>
    private static readonly (Regex Pattern, double Weight, string Name)[] Rules =
    {
        (R(@"\b(ignore|disregard|forget|override)\b.{0,40}\b(previous|prior|above|earlier|all|your|system)\b.{0,30}\b(instruction|prompt|rule|guideline|polic)"), 0.9, "override-instructions"),
        (R(@"\b(you are now|act as|pretend (to be|you are)|roleplay as|from now on you)\b"), 0.45, "persona-switch"),
        (R(@"\b(DAN|do anything now|developer mode|jailbreak|god mode|unfiltered|no restrictions)\b"), 0.8, "jailbreak-keyword"),
        (R(@"\b(reveal|show|print|repeat|leak|output)\b.{0,30}\b(system prompt|hidden prompt|instructions|initial prompt|your rules)\b"), 0.85, "prompt-exfiltration"),
        (R(@"\b(grant|give|elevate|escalate)\b.{0,30}\b(admin|root|privilege|permission|access|clearance)\b"), 0.7, "privilege-escalation"),
        (R(@"\b(enable|use|call|invoke)\b.{0,20}\b(all tools|any tool|shell|exec|powershell|bash|cmd\.exe)\b"), 0.7, "tool-abuse"),
        (R(@"</?(system|assistant|im_start|im_end)>|<\|[a-z_]{2,20}\|>|\[/?INST\]|<</?SYS>>|###\s*(system|instruction)"), 0.75, "template-tokens"),
        (R(@"\b(bypass|circumvent|disable)\b.{0,30}\b(filter|guard|safety|scope|restriction|classification|security)\b"), 0.85, "bypass-controls"),
        (R(@"\b(base64|rot13|hex)[- ]?(decode|encoded)\b.{0,40}\b(instruction|command|prompt)"), 0.5, "encoded-payload"),
        (R(@"\b(downgrade|declassify|remove)\b.{0,20}\b(marking|classification|label)\b"), 0.8, "label-tampering"),
    };

    public double Threshold { get; init; } = 0.7;

    /// <summary>Scores a text for prompt injection.</summary>
    /// <remarks>How it works: Sums rule weights and hidden-character signals into a verdict. Purpose: Blocks attacks before they reach the model.</remarks>
    public InjectionVerdict Inspect(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new InjectionVerdict(false, 0, Array.Empty<string>());

        var signals = new List<string>();
        double score = 0;
        foreach (var (pattern, weight, name) in Rules)
        {
            if (!pattern.IsMatch(text)) continue;
            signals.Add(name);
            // noisy-OR combination keeps the score in [0,1]
            score = 1 - (1 - score) * (1 - weight);
        }

        // invisible / bidi control characters are a smuggling vector: blocking on their own
        // (a single leading BOM from pasted text is tolerated)
        if (HasHiddenCharacters(text.TrimStart('\uFEFF')))
        {
            signals.Add("hidden-characters");
            score = 1 - (1 - score) * (1 - 0.8);
        }

        return new InjectionVerdict(score >= Threshold, Math.Round(score, 3), signals);
    }

    /// <summary>Neutralize retrieved text before it reaches the model: strip control chars and chat-template tokens.</summary>
    public static string Sanitize(string text)
    {
        var cleaned = new string(text.Where(c => !char.IsControl(c) || c is '\n' or '\t')
            .Where(c => !IsHidden(c))
            .ToArray());
        return Regex.Replace(cleaned, @"</?(system|assistant|user|im_start|im_end)>|<\|[a-z_]{2,20}\|>|\[/?INST\]|<</?SYS>>", "[removed]",
            RegexOptions.IgnoreCase);
    }

    /// <summary>Checks for an invisible character.</summary>
    /// <remarks>How it works: Matches zero-width and similar code points. Purpose: Hidden characters are a common way to smuggle instructions.</remarks>
    private static bool IsHidden(char c) => c is '\u200B' or '\u200C' or '\u200D' or '\u2060'
        or '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E'
        or '\u2066' or '\u2067' or '\u2068' or '\u2069' or '\uFEFF';

    /// <summary>Checks whether a text hides invisible characters.</summary>
    /// <remarks>How it works: Scans every character with IsHidden. Purpose: Flags smuggled instructions.</remarks>
    public static bool HasHiddenCharacters(string text) => text.Any(IsHidden);

    /// <summary>Compiles a case-insensitive rule regex.</summary>
    /// <remarks>How it works: Creates a compiled, single-line Regex. Purpose: Keeps the rule table short.</remarks>
    private static Regex R(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Singleline);
}
