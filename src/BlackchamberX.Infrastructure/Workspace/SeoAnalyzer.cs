using System.Net;
using System.Text.RegularExpressions;
using BlackchamberX.Application.Skills;
using BlackchamberX.Domain.Security;

namespace BlackchamberX.Infrastructure.Workspace;

public sealed record SeoIssue(string Severity, string Code, string Message);
public sealed record SeoKeyword(string Term, int Count, double DensityPercent);
public sealed record SeoReport(
    int Score,
    string? Title,
    string? MetaDescription,
    string? Canonical,
    string? Language,
    int WordCount,
    double FleschReadingEase,
    int H1Count,
    IReadOnlyList<string> Headings,
    int Images,
    int ImagesMissingAlt,
    int InternalLinks,
    int ExternalLinks,
    bool HasViewport,
    bool HasOpenGraph,
    bool HasStructuredData,
    bool NoIndex,
    IReadOnlyList<SeoKeyword> TopKeywords,
    SeoKeyword? FocusKeyword,
    IReadOnlyList<SeoIssue> Issues);

/// <summary>
/// Offline on-page SEO audit, re-implemented in .NET with attribution to open-seo: title/meta
/// lengths, heading outline, image alt coverage, link profile, viewport/OpenGraph/JSON-LD,
/// robots directives, keyword density and Flesch reading ease. Works on HTML you paste or
/// upload; it never fetches pages itself, so it stays inside the air-gap.
/// </summary>
public static partial class SeoAnalyzer
{
    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex TitleRx();
    [GeneratedRegex(@"<meta\s[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex MetaRx();
    [GeneratedRegex(@"<link\s[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex LinkTagRx();
    [GeneratedRegex(@"([a-zA-Z:-]+)\s*=\s*(""([^""]*)""|'([^']*)'|([^\s>]+))")] private static partial Regex AttrRx();
    [GeneratedRegex(@"<h([1-6])[^>]*>(.*?)</h\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex HeadingRx();
    [GeneratedRegex(@"<img\s[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex ImgRx();
    [GeneratedRegex(@"<a\s[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex AnchorRx();
    [GeneratedRegex(@"<(script|style|noscript|template)[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex NonTextRx();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex TagRx();
    [GeneratedRegex(@"<html[^>]*\slang\s*=\s*[""']?([a-zA-Z-]+)", RegexOptions.IgnoreCase)] private static partial Regex LangRx();
    [GeneratedRegex(@"application/ld\+json", RegexOptions.IgnoreCase)] private static partial Regex JsonLdRx();
    [GeneratedRegex(@"[\p{L}\p{N}']+")] private static partial Regex WordRx();
    [GeneratedRegex(@"[.!?]+(\s|$)")] private static partial Regex SentenceRx();
    [GeneratedRegex(@"[aeiouy]+")] private static partial Regex VowelGroupRx();

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","a","an","and","or","but","of","to","in","on","for","with","is","are","was","were","be","been","it","its","this","that",
        "as","at","by","from","we","you","your","our","they","their","i","he","she","his","her","not","no","so","if","can","will",
        "all","any","has","have","had","do","does","did","than","then","there","here","what","which","who","how","when","where","why",
        "about","into","more","most","also","just","only","out","up","use","using","may","one","two","new"
    };

    /// <summary>Reads an HTML tag's attributes.</summary>
    /// <remarks>How it works: Regex for name=value pairs. Purpose: SEO parsing.</remarks>
    private static Dictionary<string, string> Attrs(string tag)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in AttrRx().Matches(tag))
            d[m.Groups[1].Value] = WebUtility.HtmlDecode(m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Success ? m.Groups[4].Value : m.Groups[5].Value);
        return d;
    }

    /// <summary>Turns HTML into plain text.</summary>
    /// <remarks>How it works: Removes tags, decodes entities, collapses spaces. Purpose: Word counts and readability.</remarks>
    private static string Clean(string html) => WebUtility.HtmlDecode(TagRx().Replace(html, " ")).Trim() is var s ? Regex.Replace(s, @"\s+", " ") : "";

    /// <summary>Counts syllables in a word.</summary>
    /// <remarks>How it works: Vowel groups with simple rules. Purpose: Readability score.</remarks>
    public static int CountSyllables(string word)
    {
        var w = word.ToLowerInvariant();
        if (w.Length <= 3) return 1;
        if (w.EndsWith('e') && !w.EndsWith("le")) w = w[..^1];
        return Math.Max(1, VowelGroupRx().Matches(w).Count);
    }

    /// <summary>Audits a page's on-page SEO.</summary>
    /// <remarks>How it works: Checks title, meta, headings, images, links, keyword use and readability, and scores them. Purpose: SEO audit screen and tool.</remarks>
    public static SeoReport Analyze(string html, string? focusKeyword = null, string? siteHost = null)
    {
        html ??= string.Empty;
        var issues = new List<SeoIssue>();
        void Issue(string sev, string code, string msg) => issues.Add(new SeoIssue(sev, code, msg));

        var title = TitleRx().Match(html) is { Success: true } tm ? Clean(tm.Groups[1].Value) : null;
        string? description = null, robots = null, canonical = null;
        bool viewport = false, og = false;
        foreach (Match m in MetaRx().Matches(html))
        {
            var a = Attrs(m.Value);
            var name = a.GetValueOrDefault("name") ?? a.GetValueOrDefault("property") ?? string.Empty;
            var content = a.GetValueOrDefault("content") ?? string.Empty;
            if (name.Equals("description", StringComparison.OrdinalIgnoreCase)) description = content.Trim();
            else if (name.Equals("robots", StringComparison.OrdinalIgnoreCase)) robots = content;
            else if (name.Equals("viewport", StringComparison.OrdinalIgnoreCase)) viewport = true;
            else if (name.StartsWith("og:", StringComparison.OrdinalIgnoreCase)) og = true;
        }
        foreach (Match m in LinkTagRx().Matches(html))
        {
            var a = Attrs(m.Value);
            if ((a.GetValueOrDefault("rel") ?? "").Equals("canonical", StringComparison.OrdinalIgnoreCase)) canonical = a.GetValueOrDefault("href");
        }
        var lang = LangRx().Match(html) is { Success: true } lm ? lm.Groups[1].Value : null;
        var structured = JsonLdRx().IsMatch(html);
        var noIndex = robots?.Contains("noindex", StringComparison.OrdinalIgnoreCase) == true;

        var headings = HeadingRx().Matches(html).Select(m => $"H{m.Groups[1].Value}: {Clean(m.Groups[2].Value)}").ToList();
        var h1 = headings.Count(h => h.StartsWith("H1:"));

        int images = 0, missingAlt = 0;
        foreach (Match m in ImgRx().Matches(html))
        {
            images++;
            if (!Attrs(m.Value).TryGetValue("alt", out var alt) || string.IsNullOrWhiteSpace(alt)) missingAlt++;
        }
        int internalLinks = 0, externalLinks = 0;
        foreach (Match m in AnchorRx().Matches(html))
        {
            var href = Attrs(m.Value).GetValueOrDefault("href") ?? string.Empty;
            if (href.StartsWith('#') || href.StartsWith("mailto:") || href.StartsWith("tel:") || href.Length == 0) continue;
            if (Uri.TryCreate(href, UriKind.Absolute, out var u) && (u.Scheme is "http" or "https")
                && (siteHost is null || !u.Host.Equals(siteHost, StringComparison.OrdinalIgnoreCase))) externalLinks++;
            else internalLinks++;
        }

        var body = Clean(NonTextRx().Replace(html, " "));
        var words = WordRx().Matches(body).Select(m => m.Value).ToList();
        var sentences = Math.Max(1, SentenceRx().Matches(body).Count);
        var syllables = words.Sum(CountSyllables);
        var flesch = words.Count == 0 ? 0 : Math.Round(206.835 - 1.015 * ((double)words.Count / sentences) - 84.6 * ((double)syllables / words.Count), 1);

        var counts = words.Where(w => w.Length > 2 && !Stop.Contains(w) && !w.All(char.IsDigit))
            .GroupBy(w => w.ToLowerInvariant()).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ThenBy(x => x.Key).Take(10)
            .Select(x => new SeoKeyword(x.Key, x.Item2, words.Count == 0 ? 0 : Math.Round(100.0 * x.Item2 / words.Count, 2))).ToList();

        SeoKeyword? focus = null;
        if (!string.IsNullOrWhiteSpace(focusKeyword))
        {
            var kw = focusKeyword.Trim();
            var n = Regex.Matches(body, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(kw)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase).Count;
            var kwWords = Math.Max(1, WordRx().Matches(kw).Count);
            focus = new SeoKeyword(kw, n, words.Count == 0 ? 0 : Math.Round(100.0 * n * kwWords / words.Count, 2));
            if (n == 0) Issue("error", "focus-missing", $"focus keyword '{kw}' does not appear in the page text");
            else if (focus.DensityPercent > 3.5) Issue("warning", "focus-stuffing", $"focus keyword density {focus.DensityPercent}% looks like keyword stuffing (aim for 0.5-2.5%)");
            if (title is not null && !title.Contains(kw, StringComparison.OrdinalIgnoreCase)) Issue("warning", "focus-title", "focus keyword is not in the title");
            if (description is not null && !description.Contains(kw, StringComparison.OrdinalIgnoreCase)) Issue("info", "focus-description", "focus keyword is not in the meta description");
            if (!headings.Any(h => h.StartsWith("H1:") && h.Contains(kw, StringComparison.OrdinalIgnoreCase))) Issue("info", "focus-h1", "focus keyword is not in the H1");
        }

        if (string.IsNullOrWhiteSpace(title)) Issue("error", "title-missing", "page has no <title>");
        else if (title.Length < 30) Issue("warning", "title-short", $"title is {title.Length} characters (aim for 30-60)");
        else if (title.Length > 60) Issue("warning", "title-long", $"title is {title.Length} characters and will be truncated (aim for 30-60)");
        if (string.IsNullOrWhiteSpace(description)) Issue("error", "description-missing", "no meta description");
        else if (description.Length < 70) Issue("warning", "description-short", $"meta description is {description.Length} characters (aim for 70-160)");
        else if (description.Length > 160) Issue("warning", "description-long", $"meta description is {description.Length} characters (aim for 70-160)");
        if (h1 == 0) Issue("error", "h1-missing", "page has no H1");
        else if (h1 > 1) Issue("warning", "h1-multiple", $"page has {h1} H1 headings (use one)");
        if (missingAlt > 0) Issue("warning", "img-alt", $"{missingAlt} of {images} images have no alt text");
        if (words.Count < 300) Issue("warning", "thin-content", $"only {words.Count} words of text (aim for 300+)");
        if (!viewport) Issue("error", "viewport", "no responsive viewport meta tag");
        if (canonical is null) Issue("info", "canonical", "no canonical link");
        if (lang is null) Issue("info", "lang", "<html> has no lang attribute");
        if (!og) Issue("info", "opengraph", "no OpenGraph tags for social sharing");
        if (!structured) Issue("info", "structured-data", "no JSON-LD structured data");
        if (noIndex) Issue("error", "noindex", "robots meta says noindex: search engines will drop this page");
        if (words.Count > 0 && flesch < 30) Issue("info", "readability", $"Flesch reading ease {flesch} is very hard to read");
        if (internalLinks == 0) Issue("info", "internal-links", "no internal links");

        var score = 100 - issues.Sum(i => i.Severity switch { "error" => 15, "warning" => 6, _ => 2 });
        return new SeoReport(Math.Clamp(score, 0, 100), title, description, canonical, lang, words.Count, flesch, h1, headings,
            images, missingAlt, internalLinks, externalLinks, viewport, og, structured, noIndex, counts, focus, issues);
    }
}

/// <summary>Agent tool "seo.audit": audits HTML that appears in the user's message.</summary>
public sealed class SeoAuditTool : ITool
{
    public string Name => "seo.audit";
    public string Description => "Audits on-page SEO of HTML pasted in the message: title, meta, headings, alt text, links, keywords, readability.";

    /// <summary>Runs the SEO audit as an agent tool.</summary>
    /// <remarks>How it works: Reads HTML from the message and returns the report. Purpose: Agents can audit pages.</remarks>
    public Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default)
    {
        var msg = invocation.Message;
        var start = msg.IndexOf('<');
        if (start < 0) return Task.FromResult(ToolResult.Fail(Name, "paste the page HTML in the message to audit it"));
        var r = SeoAnalyzer.Analyze(msg[start..]);
        var lines = new List<string> { $"SEO score {r.Score}/100 · {r.WordCount} words · Flesch {r.FleschReadingEase}", $"Title: {r.Title ?? "(none)"}" };
        lines.AddRange(r.Issues.Select(i => $"- [{i.Severity}] {i.Message}"));
        if (r.TopKeywords.Count > 0) lines.Add("Top keywords: " + string.Join(", ", r.TopKeywords.Take(5).Select(k => $"{k.Term} ({k.Count})")));
        return Task.FromResult(new ToolResult(true, string.Join('\n', lines), "seo-audit", SecurityLabel.Unclassified));
    }
}
