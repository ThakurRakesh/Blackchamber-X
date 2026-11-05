namespace CustomLLMStudio.Application.Guardrails;

/// <summary>Cheap lexical groundedness score: share of the answer's content words that appear in the evidence.</summary>
public static class Grounding
{
    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","a","an","and","or","of","to","in","on","for","is","are","was","were","be","it","this","that",
        "with","as","by","at","from","i","you","we","they","not","no","yes","can","will","do","does","have","has"
    };

    public static double Score(string answer, IEnumerable<string> evidence)
    {
        var answerWords = Words(answer).Where(w => !Stop.Contains(w)).ToList();
        if (answerWords.Count == 0) return 1.0;
        var evidenceWords = new HashSet<string>(evidence.SelectMany(Words), StringComparer.OrdinalIgnoreCase);
        if (evidenceWords.Count == 0) return 0;
        return answerWords.Count(evidenceWords.Contains) / (double)answerWords.Count;
    }

    public static IEnumerable<string> Words(string text)
        => text.ToLowerInvariant()
            .Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 2);

    private static readonly char[] Separators =
        { ' ', '\n', '\r', '\t', '.', ',', ';', ':', '!', '?', '(', ')', '[', ']', '"', '\'', '/', '-', '*', '#' };
}
