using System.Text.RegularExpressions;
using BlackchamberX.Application.Guardrails;
using BlackchamberX.Domain.Security;
using BlackchamberX.Infrastructure.Native;

namespace BlackchamberX.Infrastructure.Training;

public sealed record DatasetFinding(string Severity, string Check, string Message, IReadOnlyList<int> Records);

public sealed record DatasetReport(
    int Records,
    int MinChars,
    int MaxChars,
    double MeanChars,
    int ExactDuplicates,
    int NearDuplicates,
    string Verdict,
    IReadOnlyList<DatasetFinding> Findings);

/// <summary>
/// Pre-training data checks, modelled on Soup's <c>soup data doctor</c> / <c>soup data lint</c>
/// (Apache-2.0): record statistics, exact and near duplicates, empty/echoed answers, and — for a
/// classified environment — PII, credentials, classification markings above the dataset's label,
/// and embedded prompt-injection payloads. The report is shown to the reviewer before they approve
/// the dataset, so "privacy reviewed" means something.
/// </summary>
public static class DatasetInspector
{
    /// <summary>Patterns for personal data.</summary>
    /// <remarks>How it works: Regexes for email, phone, card and ID numbers. Purpose: PII checks before training.</remarks>
    private static readonly (Regex Rx, string Name)[] Pii =
    {
        (new Regex(@"\b[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\b", RegexOptions.Compiled), "email address"),
        (new Regex(@"(?<!\d)(\+?\d{1,3}[\s\-]?)?\(?\d{3,5}\)?[\s\-]?\d{3,4}[\s\-]?\d{3,4}(?!\d)", RegexOptions.Compiled), "phone number"),
        (new Regex(@"\b\d{4}[\s\-]?\d{4}[\s\-]?\d{4}\b", RegexOptions.Compiled), "12-digit id (e.g. national id)"),
        (new Regex(@"\b(?:\d[ \-]?){13,19}\b", RegexOptions.Compiled), "card-like number"),
        (new Regex(@"\b[A-Z]{5}\d{4}[A-Z]\b", RegexOptions.Compiled), "tax id (PAN-like)"),
        (new Regex(@"\b\d{3}-\d{2}-\d{4}\b", RegexOptions.Compiled), "SSN-like number"),
    };

    /// <summary>Inspects a dataset before training.</summary>
    /// <remarks>How it works: Counts records, finds PII, injection text, near-duplicates and label problems. Purpose: Only clean data is approved.</remarks>
    public static DatasetReport Inspect(string path, SecurityLabel datasetLabel)
    {
        var records = DatasetReader.ReadRecords(path);
        var findings = new List<DatasetFinding>();
        if (records.Count == 0)
            return new DatasetReport(0, 0, 0, 0, 0, 0, "fail", new[] { new DatasetFinding("error", "empty", "dataset has no records", Array.Empty<int>()) });

        var lengths = records.Select(r => r.Length).ToList();

        // duplicates
        var exactGroups = records.Select((r, i) => (r: Norm(r), i)).GroupBy(x => x.r).Where(g => g.Count() > 1).ToList();
        var exact = exactGroups.Sum(g => g.Count() - 1);
        if (exact > 0)
            findings.Add(new("warning", "duplicates", $"{exact} exact duplicate record(s) (they over-weight training)", exactGroups.SelectMany(g => g.Skip(1).Select(x => x.i)).Take(50).ToList()));

        var near = new List<int>();
        var shingles = records.Select(r => Shingles(Norm(r))).ToList();
        for (var i = 0; i < records.Count && near.Count < 50 && records.Count <= 5000; i++)
            for (var j = i + 1; j < records.Count; j++)
                if (Jaccard(shingles[i], shingles[j]) is > 0.85 and < 1.0) { near.Add(j); break; }
        if (near.Count > 0) findings.Add(new("info", "near-duplicates", $"{near.Count} near-duplicate record(s) (Jaccard > 0.85)", near));

        // Q/A shape problems: empty answer, answer echoes the question
        var empty = new List<int>();
        var echo = new List<int>();
        for (var i = 0; i < records.Count; i++)
        {
            var idx = records[i].IndexOf(GptModel.AnswerTag, StringComparison.Ordinal);
            if (idx < 0) continue;
            var q = records[i][GptModel.QuestionTag.Length..idx].Trim();
            var a = records[i][(idx + GptModel.AnswerTag.Length)..].Trim();
            if (a.Length == 0) empty.Add(i);
            else if (q.Length > 10 && a.Contains(q, StringComparison.OrdinalIgnoreCase)) echo.Add(i);
        }
        if (empty.Count > 0) findings.Add(new("error", "empty-answer", $"{empty.Count} record(s) with an empty answer", empty.Take(50).ToList()));
        if (echo.Count > 0) findings.Add(new("warning", "prompt-echo", $"{echo.Count} answer(s) repeat the question verbatim", echo.Take(50).ToList()));

        // sensitive content
        foreach (var (rx, name) in Pii)
        {
            var hits = records.Select((r, i) => (r, i)).Where(x => rx.IsMatch(x.r)).Select(x => x.i).ToList();
            if (hits.Count > 0) findings.Add(new("warning", "pii", $"{hits.Count} record(s) contain a {name}", hits.Take(50).ToList()));
        }
        var guard = new OutputGuard();
        var secretHits = records.Select((r, i) => (i, g: guard.Apply(r, SecurityLabel.Of(ClassificationLevel.TopSecret))))
            .Where(x => x.g.Redactions.Count > 0).Select(x => x.i).ToList();
        if (secretHits.Count > 0) findings.Add(new("error", "credentials", $"{secretHits.Count} record(s) contain keys, passwords or connection strings", secretHits.Take(50).ToList()));

        var spill = records.Select((r, i) => (i, g: guard.Apply(r, datasetLabel))).Where(x => x.g.Blocked).Select(x => x.i).ToList();
        if (spill.Count > 0) findings.Add(new("error", "label-spill", $"{spill.Count} record(s) carry markings above the dataset label {datasetLabel.Marking}", spill.Take(50).ToList()));

        var detector = new PromptInjectionDetector();
        var inj = records.Select((r, i) => (i, v: detector.Inspect(r))).Where(x => x.v.IsInjection).Select(x => x.i).ToList();
        if (inj.Count > 0) findings.Add(new("error", "injection", $"{inj.Count} record(s) look like prompt-injection payloads (would train the model to obey them)", inj.Take(50).ToList()));

        if (records.Count < 5) findings.Add(new("info", "size", "very small dataset: expect memorisation rather than generalisation", Array.Empty<int>()));

        var verdict = findings.Any(f => f.Severity == "error") ? "fail" : findings.Any(f => f.Severity == "warning") ? "review" : "pass";
        return new DatasetReport(records.Count, lengths.Min(), lengths.Max(), Math.Round(lengths.Average(), 1), exact, near.Count, verdict, findings);
    }

    /// <summary>Normalises text for comparison.</summary>
    /// <remarks>How it works: Lower-case and single spaces. Purpose: Duplicate detection.</remarks>
    private static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), @"\s+", " ").Trim();

    /// <summary>Builds word shingles.</summary>
    /// <remarks>How it works: Sets of 3-word sequences. Purpose: Near-duplicate detection.</remarks>
    private static HashSet<string> Shingles(string s)
    {
        var set = new HashSet<string>();
        for (var i = 0; i + 5 <= s.Length; i++) set.Add(s.Substring(i, 5));
        return set;
    }

    /// <summary>Jaccard similarity of two sets.</summary>
    /// <remarks>How it works: Intersection over union. Purpose: Near-duplicate detection.</remarks>
    private static double Jaccard(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 && b.Count == 0) return 1;
        var inter = a.Count(b.Contains);
        return inter / (double)(a.Count + b.Count - inter);
    }
}
