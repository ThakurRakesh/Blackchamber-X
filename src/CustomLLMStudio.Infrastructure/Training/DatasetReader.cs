using System.Text.Json;
using CustomLLMStudio.Infrastructure.Native;

namespace CustomLLMStudio.Infrastructure.Training;

/// <summary>
/// Reads an approved training dataset into plain training records. Supported: .txt (records
/// separated by a blank line) and .jsonl with {"text"}, {"prompt","response"},
/// {"question","answer"}, alpaca {"instruction","input","output"}, or chat {"messages":[...]}.
/// Q/A style records are rendered with the same template the native runtime prompts with.
/// </summary>
public static class DatasetReader
{
    public static IReadOnlyList<string> ReadRecords(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("dataset not found", path);
        return Path.GetExtension(path).Equals(".jsonl", StringComparison.OrdinalIgnoreCase)
            ? ReadJsonl(path).ToList()
            : File.ReadAllText(path).Replace("\r\n", "\n")
                .Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
    }

    public static int Count(string path) => ReadRecords(path).Count;

    private static IEnumerable<string> ReadJsonl(string path)
    {
        var lineNo = 0;
        foreach (var line in File.ReadLines(path))
        {
            lineNo++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonElement e;
            try { e = JsonDocument.Parse(line).RootElement; }
            catch (JsonException ex) { throw new InvalidDataException($"invalid JSON on line {lineNo}: {ex.Message}"); }

            if (Str(e, "prompt") is { } p && Str(e, "response") is { } r) yield return GptModel.FormatRecord(p, r);
            else if (Str(e, "question") is { } q && Str(e, "answer") is { } a) yield return GptModel.FormatRecord(q, a);
            else if (Str(e, "instruction") is { } ins && Str(e, "output") is { } o)
            {
                var input = Str(e, "input");
                yield return GptModel.FormatRecord(string.IsNullOrWhiteSpace(input) ? ins : $"{ins}\n{input}", o);
            }
            else if (e.TryGetProperty("messages", out var msgs) && msgs.ValueKind == JsonValueKind.Array)
            {
                string? pendingUser = null;
                foreach (var m in msgs.EnumerateArray())
                {
                    var role = Str(m, "role") ?? Str(m, "from");
                    var content = Str(m, "content") ?? Str(m, "value") ?? string.Empty;
                    if (role is "user" or "human") pendingUser = content;
                    else if (role is "assistant" or "gpt" && pendingUser is not null)
                    {
                        yield return GptModel.FormatRecord(pendingUser, content);
                        pendingUser = null;
                    }
                }
            }
            else if (Str(e, "text") is { } t) yield return t;
            else throw new InvalidDataException($"line {lineNo}: unsupported record shape");
        }
    }

    private static string? Str(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
