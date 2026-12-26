using System.Text;
using System.Text.RegularExpressions;
using BlackchamberX.Application.Skills;

namespace BlackchamberX.Application.Reasoning;

public sealed record ReActStep(string? Thought, string? Action, string? ActionInput, string? FinalAnswer);

/// <summary>
/// The ReAct (reason + act) protocol from ai-agents-from-scratch: the model alternates
/// Thought → Action → Observation until it gives a Final Answer. The Studio parses the model's text
/// and executes only tools in the agent's allow-list; the model never runs anything itself.
/// </summary>
public static class ReAct
{
    private static readonly Regex ThoughtRx = new(@"^\s*Thought\s*:\s*(.+?)(?=^\s*(Action|Final Answer)\s*:|\z)", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex ActionRx = new(@"^\s*Action\s*:\s*([A-Za-z0-9_.\-]+)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
    private static readonly Regex InputRx = new(@"^\s*Action Input\s*:\s*(.+?)(?=^\s*(Observation|Thought|Action|Final Answer)\s*:|\z)", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex FinalRx = new(@"^\s*Final Answer\s*:\s*(.+)\z", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);

    /// <summary>Writes the ReAct tool-use instructions for the model.</summary>
    /// <remarks>How it works: Lists the allowed tools and the Thought/Action/Observation format. Purpose: Teaches the model how to call tools.</remarks>
    public static string Instructions(IEnumerable<ITool> tools)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You may use these tools. Use them only when needed:");
        foreach (var t in tools) sb.AppendLine($"- {t.Name}: {t.Description}");
        sb.AppendLine("Respond in exactly this format:");
        sb.AppendLine("Thought: <your reasoning>");
        sb.AppendLine("Action: <tool name>");
        sb.AppendLine("Action Input: <input for the tool>");
        sb.AppendLine("…then STOP and wait for the Observation. When you know the answer write:");
        sb.AppendLine("Final Answer: <answer>");
        return sb.ToString();
    }

    /// <summary>Parses a ReAct step from model output.</summary>
    /// <remarks>How it works: Cuts at any invented Observation and reads Action, Action Input or Final Answer. Purpose: Turns free text into a tool call or an answer.</remarks>
    public static ReActStep Parse(string modelText)
    {
        // a hallucinated Observation means the model is trying to answer for the tool: cut it off
        var cut = Regex.Match(modelText, @"^\s*Observation\s*:", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        var text = cut.Success ? modelText[..cut.Index] : modelText;

        var final = FinalRx.Match(text);
        var action = ActionRx.Match(text);
        var thought = ThoughtRx.Match(text);
        if (action.Success && (!final.Success || action.Index < final.Index))
        {
            var input = InputRx.Match(text, action.Index);
            return new ReActStep(thought.Success ? thought.Groups[1].Value.Trim() : null, action.Groups[1].Value.Trim(),
                input.Success ? input.Groups[1].Value.Trim() : string.Empty, null);
        }
        if (final.Success) return new ReActStep(thought.Success ? thought.Groups[1].Value.Trim() : null, null, null, final.Groups[1].Value.Trim());
        // no protocol at all: treat the whole text as the answer
        return new ReActStep(null, null, null, text.Trim());
    }
}
