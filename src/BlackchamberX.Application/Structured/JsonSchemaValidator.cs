using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BlackchamberX.Application.Structured;

/// <summary>
/// Validates model output against a practical subset of JSON Schema (draft 2020-12): type,
/// properties, required, additionalProperties=false, enum, const, items, minItems/maxItems,
/// minLength/maxLength/pattern, minimum/maximum. Enough to enforce structured agent answers
/// (ai-product-from-scratch: schema + validation layer + retry).
/// </summary>
public static class JsonSchemaValidator
{
    /// <summary>Validates JSON against a JSON Schema subset.</summary>
    /// <remarks>How it works: Walks the instance and schema and collects error paths. Purpose: Enforces structured-output agents.</remarks>
    public static IReadOnlyList<string> Validate(JsonNode? instance, JsonNode schema, string path = "$")
    {
        var errors = new List<string>();
        Check(instance, schema, path, errors, 0);
        return errors;
    }

    /// <summary>Extracts the first JSON value from model text (tolerates ```json fences and prose around it).</summary>
    public static JsonNode? ExtractJson(string text)
    {
        var fenced = Regex.Match(text, "```(?:json)?\\s*([\\s\\S]*?)```");
        var candidate = fenced.Success ? fenced.Groups[1].Value : text;
        var start = candidate.IndexOfAny(new[] { '{', '[' });
        if (start < 0) return null;
        for (var end = candidate.Length; end > start; end--)
        {
            var c = candidate[end - 1];
            if (c != '}' && c != ']') continue;
            try { return JsonNode.Parse(candidate[start..end]); }
            catch (JsonException) { }
        }
        return null;
    }

    /// <summary>Checks one node against one schema node.</summary>
    /// <remarks>How it works: Handles type, enum, required, properties, items, min/max and nesting depth. Purpose: Core of the validator.</remarks>
    private static void Check(JsonNode? node, JsonNode schema, string path, List<string> errors, int depth)
    {
        if (depth > 32) { errors.Add($"{path}: schema too deep"); return; }
        if (schema is not JsonObject s) return;

        if (s["const"] is { } constant && !JsonNode.DeepEquals(node, constant))
            errors.Add($"{path}: must equal {constant.ToJsonString()}");
        if (s["enum"] is JsonArray options && !options.Any(o => JsonNode.DeepEquals(o, node)))
            errors.Add($"{path}: must be one of {options.ToJsonString()}");

        if (s["type"] is { } typeNode)
        {
            var types = typeNode is JsonArray ta ? ta.Select(t => (string?)t).ToList() : new List<string?> { (string?)typeNode };
            if (!types.Any(t => Is(node, t))) { errors.Add($"{path}: expected {string.Join("|", types)}, got {Kind(node)}"); return; }
        }

        switch (node)
        {
            case JsonObject obj:
                var props = s["properties"] as JsonObject;
                if (s["required"] is JsonArray req)
                    foreach (var r in req.Select(x => (string?)x).Where(x => x is not null))
                        if (!obj.ContainsKey(r!)) errors.Add($"{path}: missing required property '{r}'");
                foreach (var (key, value) in obj)
                {
                    if (props?[key] is { } ps) Check(value, ps, $"{path}.{key}", errors, depth + 1);
                    else if (s["additionalProperties"] is JsonValue ap && ap.TryGetValue<bool>(out var allowed) && !allowed)
                        errors.Add($"{path}: unexpected property '{key}'");
                }
                break;
            case JsonArray arr:
                if (s["minItems"] is { } minI && arr.Count < (int)minI) errors.Add($"{path}: needs at least {minI} items");
                if (s["maxItems"] is { } maxI && arr.Count > (int)maxI) errors.Add($"{path}: at most {maxI} items");
                if (s["items"] is JsonObject itemSchema)
                    for (var i = 0; i < arr.Count; i++) Check(arr[i], itemSchema, $"{path}[{i}]", errors, depth + 1);
                break;
            case JsonValue v when v.TryGetValue<string>(out var str):
                if (s["minLength"] is { } minL && str.Length < (int)minL) errors.Add($"{path}: shorter than {minL}");
                if (s["maxLength"] is { } maxL && str.Length > (int)maxL) errors.Add($"{path}: longer than {maxL}");
                if ((string?)s["pattern"] is { } pat && !Regex.IsMatch(str, pat, RegexOptions.None, TimeSpan.FromMilliseconds(100)))
                    errors.Add($"{path}: does not match pattern");
                break;
            case JsonValue v when TryNumber(v, out var num):
                if (s["minimum"] is { } min && num < (double)min) errors.Add($"{path}: below minimum {min}");
                if (s["maximum"] is { } max && num > (double)max) errors.Add($"{path}: above maximum {max}");
                break;
        }
    }

    /// <summary>Checks a node's JSON type.</summary>
    /// <remarks>How it works: Compares against string, number, integer, boolean, object, array or null. Purpose: Type keyword support.</remarks>
    private static bool Is(JsonNode? node, string? type) => type switch
    {
        "object" => node is JsonObject,
        "array" => node is JsonArray,
        "string" => node is JsonValue v && v.GetValueKind() == JsonValueKind.String,
        "boolean" => node is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
        "number" => node is JsonValue v && v.GetValueKind() == JsonValueKind.Number,
        "integer" => node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && TryNumber(v, out var d) && Math.Abs(d % 1) < 1e-12,
        "null" => node is null,
        _ => true
    };

    /// <summary>Names a node's JSON type.</summary>
    /// <remarks>How it works: Returns the schema type name for error messages. Purpose: Readable errors.</remarks>
    private static string Kind(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject => "object",
        JsonArray => "array",
        JsonValue v => v.GetValueKind().ToString().ToLowerInvariant(),
        _ => "unknown"
    };

    /// <summary>Reads a JSON value as a number.</summary>
    /// <remarks>How it works: Tries double, long and decimal. Purpose: Numeric keyword checks.</remarks>
    private static bool TryNumber(JsonValue v, out double d)
    {
        d = 0;
        if (v.GetValueKind() != JsonValueKind.Number) return false;
        d = v.GetValue<JsonElement>().GetDouble();
        return true;
    }
}
