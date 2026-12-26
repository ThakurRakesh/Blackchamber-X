using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Infrastructure.LocalModels;
using BlackchamberX.Infrastructure.Services;

namespace BlackchamberX.Infrastructure.Browser;

public sealed class BrowserAgentOptions
{
    public bool Enabled { get; set; } = true;
    /// <summary>Chrome / Edge / Chromium path. Empty = auto-detect (or BCX_CHROME).</summary>
    public string BrowserPath { get; set; } = string.Empty;
    /// <summary>Hosts the agent may open. "*" allows any http(s) host. Default: this machine only.</summary>
    public List<string> AllowedHosts { get; set; } = new() { "localhost", "127.0.0.1", "[::1]" };
    /// <summary>Optional local GGUF model used only when the built-in rules cannot read an instruction.</summary>
    public string FallbackModel { get; set; } = string.Empty;
    public int MaxSteps { get; set; } = 100;
    public int StepTimeoutSeconds { get; set; } = 30;
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 800;
}

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<BrowserStepType>))]
public enum BrowserStepType { Nav, Act, Check, Extract }

public sealed record BrowserStep(BrowserStepType Type, string Text);

public sealed record BrowserSuite(string Name, string? Url, IReadOnlyList<BrowserStep> Steps);

public sealed record BrowserStepResult(int Index, BrowserStepType Type, string Text, string Status, string Detail, string Engine, int Tokens, double Ms, string? Value = null);

public sealed record BrowserRun(string Id, string Suite, string StartedBy, DateTime StartedUtc, double Ms, bool Passed, int TokensUsed, int TokensSavedEstimate,
    IReadOnlyList<BrowserStepResult> Steps, string? FinalUrl, string? ScreenshotPngBase64);

/// <summary>
/// Magnitude-style browser agent and test runner: plain-English steps — nav, act ("click Sign in",
/// "type 'ana' into Username"), check ("page shows Welcome") and extract ("the order total").
/// Built-in rules handle most steps with zero model tokens; a local model is asked only when the rules
/// cannot read a step, and then it sees a compact numbered element list (not a screenshot).
/// </summary>
public sealed partial class BrowserAgentService
{
    private readonly BrowserAgentOptions _o;
    private readonly LocalModelHost _host;
    private readonly IAuditSink _audit;
    private readonly ConcurrentQueue<BrowserRun> _runs = new();

    /// <summary>Creates browser sessions; tests swap in a fake.</summary>
    public Func<CancellationToken, Task<IBrowserSession>> SessionFactory { get; set; }

    /// <summary>Creates the browser agent service.</summary>
    /// <remarks>How it works: Stores its dependencies (options, host, audit). Purpose: Created by dependency injection or by its owner.</remarks>
    public BrowserAgentService(BrowserAgentOptions options, LocalModelHost host, IAuditSink audit)
    {
        _o = options;
        _host = host;
        _audit = audit;
        SessionFactory = async ct =>
        {
            var path = CdpBrowserSession.FindBrowser(_o.BrowserPath)
                       ?? throw StudioException.BadRequest("no Chrome, Edge or Chromium found. Install one or set Studio:BrowserAgent:BrowserPath.");
            return await CdpBrowserSession.LaunchAsync(path, _o.Width, _o.Height, ct);
        };
    }

    public BrowserAgentOptions Options => _o;
    public string? BrowserPath => CdpBrowserSession.FindBrowser(_o.BrowserPath);
    /// <summary>Lists recent browser runs, newest first.</summary>
    /// <remarks>How it works: Reverses the in-memory queue. Purpose: Run history.</remarks>
    public IReadOnlyList<BrowserRun> Runs() => _runs.Reverse().ToList();
    /// <summary>Finds one browser run.</summary>
    /// <remarks>How it works: Searches the in-memory queue by id. Purpose: Run details.</remarks>
    public BrowserRun? Run(string id) => _runs.FirstOrDefault(r => r.Id == id);

    // ------------------------------------------------------------------ parsing
    /// <summary>Parses a suite written as lines ("nav: url", "act: …", "check: …", "extract: …") or JSON.</summary>
    public static BrowserSuite Parse(string text, string? name = null)
    {
        text = (text ?? "").Trim();
        if (text.StartsWith('{'))
        {
            var o = JsonNode.Parse(text) as JsonObject ?? throw StudioException.BadRequest("invalid suite JSON");
            var steps = new List<BrowserStep>();
            foreach (var s in o["steps"] as JsonArray ?? new JsonArray())
            {
                if (s is JsonValue v) { steps.Add(ParseLine(v.ToString())); continue; }
                var type = ((string?)s?["type"] ?? "act").ToLowerInvariant();
                steps.Add(new BrowserStep(ToType(type), (string?)s?["text"] ?? (string?)s?["url"] ?? ""));
            }
            return new BrowserSuite((string?)o["name"] ?? name ?? "suite", (string?)o["url"], steps);
        }
        var list = new List<BrowserStep>();
        string? title = name;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//") || line.StartsWith('#')) { if (line.StartsWith("# ") && title is null) title = line[2..]; continue; }
            list.Add(ParseLine(line));
        }
        return new BrowserSuite(title ?? "suite", null, list);
    }

    /// <summary>Maps a step keyword to a step type.</summary>
    /// <remarks>How it works: nav/check/extract aliases; anything else is an action. Purpose: Suite parsing.</remarks>
    private static BrowserStepType ToType(string t) => t switch
    {
        "nav" or "navigate" or "goto" or "open" => BrowserStepType.Nav,
        "check" or "assert" or "expect" => BrowserStepType.Check,
        "extract" or "get" or "read" => BrowserStepType.Extract,
        _ => BrowserStepType.Act
    };

    /// <summary>Parses one suite line.</summary>
    /// <remarks>How it works: Reads an optional prefix (nav:, check:, extract:), a bare URL becomes nav, other text is an action. Purpose: Plain-English test suites.</remarks>
    private static BrowserStep ParseLine(string line)
    {
        line = line.TrimStart('-', '*', ' ');
        var m = PrefixRx().Match(line);
        if (m.Success) return new BrowserStep(ToType(m.Groups[1].Value.ToLowerInvariant()), m.Groups[2].Value.Trim());
        if (line.StartsWith("http://") || line.StartsWith("https://")) return new BrowserStep(BrowserStepType.Nav, line);
        return new BrowserStep(BrowserStepType.Act, line);
    }

    /// <summary>Regex for the optional step prefix.</summary>
    /// <remarks>How it works: Matches keyword and colon. Purpose: Suite parsing.</remarks>
    [GeneratedRegex(@"^(nav|navigate|goto|open|act|do|check|assert|expect|extract|get|read)\s*:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex PrefixRx();

    // ------------------------------------------------------------------ running
    /// <summary>Runs a browser test suite.</summary>
    /// <remarks>How it works: Checks access and URLs, opens a browser session, runs each step (rules first, model only when needed), stops at the first failure, saves the run and a screenshot. Purpose: Magnitude-style web testing with almost no model tokens.</remarks>
    public async Task<BrowserRun> RunAsync(StudioPrincipal p, BrowserSuite suite, string? model = null, Func<BrowserStepResult, Task>? onStep = null, CancellationToken ct = default)
    {
        if (!_o.Enabled) throw StudioException.Forbidden("the browser agent is disabled (Studio:BrowserAgent:Enabled)");
        if (!p.IsPrivileged) throw StudioException.Forbidden("only an administrator can run the browser agent");
        if (suite.Steps.Count == 0 && suite.Url is null) throw StudioException.BadRequest("the suite has no steps");
        if (suite.Steps.Count > _o.MaxSteps) throw StudioException.BadRequest($"at most {_o.MaxSteps} steps");
        var steps = suite.Url is null ? suite.Steps : new[] { new BrowserStep(BrowserStepType.Nav, suite.Url) }.Concat(suite.Steps).ToList();
        foreach (var s in steps.Where(s => s.Type == BrowserStepType.Nav)) CheckUrl(s.Text);
        model = string.IsNullOrWhiteSpace(model) ? (_o.FallbackModel.Length > 0 ? _o.FallbackModel : null) : model;

        var id = Guid.NewGuid().ToString("n")[..12];
        var results = new List<BrowserStepResult>();
        var total = Stopwatch.StartNew();
        string? finalUrl = null, shot = null;
        int tokens = 0, saved = 0;
        await using (var session = await SessionFactory(ct))
        {
            PageSnapshot? snap = null;
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                var sw = Stopwatch.StartNew();
                BrowserStepResult r;
                using var stepCt = CancellationTokenSource.CreateLinkedTokenSource(ct);
                stepCt.CancelAfter(TimeSpan.FromSeconds(_o.StepTimeoutSeconds));
                try
                {
                    snap ??= step.Type == BrowserStepType.Nav ? null : await session.SnapshotAsync(stepCt.Token);
                    var (status, detail, engine, used, value) = await ExecuteAsync(p, session, step, snap, model, stepCt.Token);
                    tokens += used;
                    // a screenshot-based agent sends roughly 1,500 tokens of image per step; rules send none
                    if (engine == "rules") saved += 1500;
                    r = new BrowserStepResult(i + 1, step.Type, step.Text, status, detail, engine, used, sw.Elapsed.TotalMilliseconds, value);
                    if (step.Type is BrowserStepType.Nav or BrowserStepType.Act) snap = null; // the page may have changed
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    r = new BrowserStepResult(i + 1, step.Type, step.Text, "error", $"timed out after {_o.StepTimeoutSeconds}s", "rules", 0, sw.Elapsed.TotalMilliseconds);
                }
                catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException or StudioException or JsonException)
                {
                    r = new BrowserStepResult(i + 1, step.Type, step.Text, "error", e.Message, "rules", 0, sw.Elapsed.TotalMilliseconds);
                }
                results.Add(r);
                if (onStep is not null) await onStep(r);
                if (r.Status != "pass") break; // like a test runner: stop at the first failing step
            }
            try
            {
                finalUrl = (await session.SnapshotAsync(ct)).Url;
                shot = Convert.ToBase64String(await session.ScreenshotAsync(ct));
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or NotSupportedException) { }
        }
        var passed = results.Count == steps.Count && results.All(r => r.Status == "pass");
        var run = new BrowserRun(id, suite.Name, p.Account.Email, DateTime.UtcNow, total.Elapsed.TotalMilliseconds, passed, tokens, saved, results, finalUrl, shot);
        _runs.Enqueue(run);
        while (_runs.Count > 50) _runs.TryDequeue(out _);
        await _audit.WriteAsync("BrowserAgent", "Run", passed ? "Success" : "Failure", $"suite={suite.Name} steps={results.Count}/{steps.Count} tokens={tokens}", p.AccountId, organizationId: p.OrganizationId, ct: CancellationToken.None);
        return run;
    }

    /// <summary>Checks that a URL may be opened.</summary>
    /// <remarks>How it works: Allows only http(s) on the configured host allow-list. Purpose: Stops the agent being used against arbitrary sites.</remarks>
    private void CheckUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
            throw StudioException.BadRequest($"only http(s) links can be opened: {url}");
        if (_o.AllowedHosts.Contains("*")) return;
        if (!_o.AllowedHosts.Any(h => u.Host.Equals(h.Trim('[', ']'), StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)))
            throw StudioException.Forbidden($"host '{u.Host}' is not in Studio:BrowserAgent:AllowedHosts");
    }

    /// <summary>Runs one step.</summary>
    /// <remarks>How it works: nav opens the URL; check, extract and act use the zero-token rules, then the fallback model if set. Purpose: Core of the browser agent.</remarks>
    private async Task<(string status, string detail, string engine, int tokens, string? value)> ExecuteAsync(
        StudioPrincipal p, IBrowserSession s, BrowserStep step, PageSnapshot? snap, string? model, CancellationToken ct)
    {
        switch (step.Type)
        {
            case BrowserStepType.Nav:
            {
                var url = NavUrl(step.Text);
                CheckUrl(url);
                await s.NavigateAsync(url, ct);
                return ("pass", "opened " + url, "rules", 0, null);
            }
            case BrowserStepType.Check:
            {
                var verdict = Rules.Check(step.Text, snap!);
                if (verdict is { } v) return (v.ok ? "pass" : "fail", v.detail, "rules", 0, null);
                if (model is null) return ("fail", "could not read this check; rephrase as 'page shows \"text\"' or set a fallback model", "rules", 0, null);
                var (answer, used) = await AskAsync(p, model, $"Page text:\n{Compact(snap!, step.Text)}\n\nIs this true about the page? \"{step.Text}\"\nAnswer only YES or NO.", ct);
                var yes = answer.TrimStart().StartsWith("yes", StringComparison.OrdinalIgnoreCase);
                return (yes ? "pass" : "fail", "model says " + answer.Trim(), "model", used, null);
            }
            case BrowserStepType.Extract:
            {
                var value = Rules.Extract(step.Text, snap!);
                if (value is not null) return ("pass", "found", "rules", 0, value);
                if (model is null) return ("fail", "nothing on the page matches", "rules", 0, null);
                var (answer, used) = await AskAsync(p, model, $"Page text:\n{Compact(snap!, step.Text)}\n\nExtract: {step.Text}\nReply with the value only.", ct);
                return (answer.Trim().Length > 0 ? "pass" : "fail", "extracted by model", "model", used, answer.Trim());
            }
            default:
            {
                var plan = Rules.Plan(step.Text, snap!);
                var engine = "rules";
                var used = 0;
                if (plan is null && model is not null)
                {
                    var prompt = $"You control a web browser. Interactive elements:\n{string.Join('\n', snap!.Elements.Take(120).Select(e => e.Describe()))}\n\n" +
                                 $"Instruction: {step.Text}\nReply with ONE JSON object: {{\"action\":\"click|type|press|nav|scroll\",\"id\":<element number>,\"text\":\"<text to type, key, or url>\"}}";
                    var (answer, t) = await AskAsync(p, model, prompt, ct);
                    used = t;
                    engine = "model";
                    plan = Rules.FromModel(answer);
                }
                if (plan is null) return ("fail", model is null ? "could not match this step to the page; name the button or field as shown, or set a fallback model" : "the model could not plan this step", engine, used, null);
                await ApplyAsync(s, plan, ct);
                return ("pass", plan.Describe(snap!), engine, used, null);
            }
        }
    }

    /// <summary>Finds the URL in a nav step.</summary>
    /// <remarks>How it works: Regex for the first http(s) link. Purpose: Lets steps contain extra words.</remarks>
    private static string NavUrl(string text)
    {
        var m = Regex.Match(text, @"https?://\S+");
        return m.Success ? m.Value.TrimEnd('.', ',', ')') : text.Trim();
    }

    /// <summary>Shrinks page text for a model prompt.</summary>
    /// <remarks>How it works: Runs the token saver with the step as the query. Purpose: Fewer tokens for the fallback model.</remarks>
    private static string Compact(PageSnapshot snap, string query)
        => TokenSaver.Compress(query, $"Title: {snap.Title}\nURL: {snap.Url}\n{snap.Text}", 600).Text;

    /// <summary>Asks the fallback local model a question.</summary>
    /// <remarks>How it works: Generates with temperature 0 and a small token limit and counts tokens used. Purpose: Used only when rules fail.</remarks>
    private async Task<(string text, int tokens)> AskAsync(StudioPrincipal p, string model, string prompt, CancellationToken ct)
    {
        var r = await _host.GenerateAsync(p, model, new[] { new LocalChatMessage("user", prompt) }, null,
            new JsonObject { ["temperature"] = 0, ["num_predict"] = 96 }, null, null, ct);
        return (r.Text, r.PromptTokens + r.EvalTokens);
    }

    /// <summary>Carries out a planned action in the browser.</summary>
    /// <remarks>How it works: click, type (with optional Enter), press, scroll or nav. Purpose: Turns a plan into browser input.</remarks>
    private async Task ApplyAsync(IBrowserSession s, Plan plan, CancellationToken ct)
    {
        switch (plan.Action)
        {
            case "click": await s.ClickAsync(plan.Id, ct); break;
            case "type":
                await s.TypeAsync(plan.Id, plan.Text, ct);
                if (plan.Submit) await s.PressAsync("Enter", ct);
                break;
            case "press": await s.PressAsync(plan.Text, ct); break;
            case "scroll": await s.ScrollAsync(plan.Text == "up" ? -600 : 600, ct); break;
            case "nav":
                var url = NavUrl(plan.Text);
                CheckUrl(url);
                await s.NavigateAsync(url, ct);
                break;
            default: throw new InvalidOperationException("unknown action " + plan.Action);
        }
    }

    public sealed record Plan(string Action, int Id, string Text, bool Submit = false)
    {
        /// <summary>Describes what a plan did.</summary>
        /// <remarks>How it works: Names the element and action. Purpose: Readable step results.</remarks>
        public string Describe(PageSnapshot snap)
        {
            var el = snap.Elements.FirstOrDefault(e => e.Id == Id);
            return Action switch
            {
                "click" => $"clicked {el?.Describe() ?? Id.ToString()}",
                "type" => $"typed into {el?.Describe() ?? Id.ToString()}{(Submit ? " and pressed Enter" : "")}",
                "press" => $"pressed {Text}",
                "scroll" => $"scrolled {Text}",
                _ => $"opened {Text}"
            };
        }
    }

    /// <summary>Zero-token instruction rules. Public for unit tests.</summary>
    public static partial class Rules
    {
        /// <summary>Regex for 'type "x" into field'.</summary>
        /// <remarks>How it works: Captures the text, target and optional submit. Purpose: Zero-token rules.</remarks>
        [GeneratedRegex(@"^(?:type|enter|write|input)\s+[""'“](.+?)[""'”]\s+(?:in|into|on)\s+(?:the\s+)?(.+?)(?:\s+(?:field|box|input|textbox))?(\s+and\s+(?:submit|press enter))?$", RegexOptions.IgnoreCase)]
        private static partial Regex TypeRx();
        /// <summary>Regex for 'fill field with "x"'.</summary>
        /// <remarks>How it works: Captures the target, text and optional submit. Purpose: Zero-token rules.</remarks>
        [GeneratedRegex(@"^fill(?:\s+in)?\s+(?:the\s+)?(.+?)(?:\s+(?:field|box|input))?\s+with\s+[""'“](.+?)[""'”](\s+and\s+(?:submit|press enter))?$", RegexOptions.IgnoreCase)]
        private static partial Regex FillRx();
        /// <summary>Regex for click-style actions.</summary>
        /// <remarks>How it works: Captures the target and optional element kind. Purpose: Zero-token rules.</remarks>
        [GeneratedRegex(@"^(?:click|press|tap|hit|select|choose|open|follow)\s+(?:on\s+)?(?:the\s+)?[""'“]?(.+?)[""'”]?(?:\s+(button|link|tab|menu|item|checkbox))?$", RegexOptions.IgnoreCase)]
        private static partial Regex ClickRx();
        /// <summary>Regex for 'go to URL'.</summary>
        /// <remarks>How it works: Captures the URL. Purpose: Zero-token rules.</remarks>
        [GeneratedRegex(@"^(?:go to|navigate to|open|visit)\s+(https?://\S+)$", RegexOptions.IgnoreCase)]
        private static partial Regex NavRx();
        /// <summary>Regex for 'press key'.</summary>
        /// <remarks>How it works: Captures Enter, Tab, Escape or Backspace. Purpose: Zero-token rules.</remarks>
        [GeneratedRegex(@"^press\s+(enter|return|tab|escape|esc|backspace)(?:\s+key)?$", RegexOptions.IgnoreCase)]
        private static partial Regex KeyRx();
        /// <summary>Regex for 'scroll up/down'.</summary>
        /// <remarks>How it works: Captures the direction. Purpose: Zero-token rules.</remarks>
        [GeneratedRegex(@"^scroll\s+(down|up)", RegexOptions.IgnoreCase)]
        private static partial Regex ScrollRx();
        /// <summary>Regex for 'page shows X' checks (and negations).</summary>
        /// <remarks>How it works: Captures the negation and the text. Purpose: Zero-token checks.</remarks>
        [GeneratedRegex(@"^(?:the\s+)?(?:page|it|screen)?\s*(does\s*n[o']t|doesn't|does not|should not|shouldn't|must not)?\s*(?:show|shows|contain|contains|has|have|display|displays|include|includes|say|says)\s+(?:the\s+)?(?:text\s+)?[""'“]?(.+?)[""'”]?$", RegexOptions.IgnoreCase)]
        private static partial Regex ShowsRx();
        /// <summary>Regex for title and URL checks.</summary>
        /// <remarks>How it works: Captures the field and expected text. Purpose: Zero-token checks.</remarks>
        [GeneratedRegex(@"^(?:the\s+)?(title|url|address)\s+(?:is|equals|contains|includes|has)\s+[""'“]?(.+?)[""'”]?$", RegexOptions.IgnoreCase)]
        private static partial Regex TitleRx();
        /// <summary>Regex for 'there is a X button' checks.</summary>
        /// <remarks>How it works: Captures the name and element kind. Purpose: Zero-token checks.</remarks>
        [GeneratedRegex(@"^(?:there\s+is\s+an?|i\s+see\s+an?|has\s+an?)\s+[""'“]?(.+?)[""'”]?\s+(button|link|field|input)$", RegexOptions.IgnoreCase)]
        private static partial Regex ElementRx();

        /// <summary>Turns an instruction into a browser action without a model.</summary>
        /// <remarks>How it works: Tries nav, key, scroll, type, fill, submit and click rules and finds the target element by name. Purpose: Most steps cost zero tokens.</remarks>
        public static Plan? Plan(string instruction, PageSnapshot snap)
        {
            var t = instruction.Trim().TrimEnd('.');
            if (NavRx().Match(t) is { Success: true } n) return new Plan("nav", 0, n.Groups[1].Value);
            if (KeyRx().Match(t) is { Success: true } k) return new Plan("press", 0, k.Groups[1].Value);
            if (ScrollRx().Match(t) is { Success: true } sc) return new Plan("scroll", 0, sc.Groups[1].Value.ToLowerInvariant());
            if (TypeRx().Match(t) is { Success: true } ty)
            {
                var el = Find(snap, ty.Groups[2].Value, input: true);
                return el is null ? null : new Plan("type", el.Id, ty.Groups[1].Value, ty.Groups[3].Success);
            }
            if (FillRx().Match(t) is { Success: true } fi)
            {
                var el = Find(snap, fi.Groups[1].Value, input: true);
                return el is null ? null : new Plan("type", el.Id, fi.Groups[2].Value, fi.Groups[3].Success);
            }
            if (Regex.IsMatch(t, @"^(submit|submit the form|press submit)$", RegexOptions.IgnoreCase))
            {
                var btn = snap.Elements.FirstOrDefault(e => e.Role == "submit") ?? Find(snap, "submit", input: false);
                return btn is null ? new Plan("press", 0, "enter") : new Plan("click", btn.Id, "");
            }
            if (ClickRx().Match(t) is { Success: true } c)
            {
                var el = Find(snap, c.Groups[1].Value, input: false, kind: c.Groups[2].Value);
                return el is null ? null : new Plan("click", el.Id, "");
            }
            return null;
        }

        /// <summary>Best element for a description: exact name, then word overlap (labels and placeholders count).</summary>
        public static PageElement? Find(PageSnapshot snap, string description, bool input, string? kind = null)
        {
            var want = Words(description);
            if (want.Count == 0) return null;
            PageElement? best = null;
            double bestScore = 0;
            foreach (var e in snap.Elements)
            {
                var isInput = e.Tag is "input" or "textarea" or "select" || e.Role is "textbox" || (e.Tag == "div" && e.Role == "");
                if (input && !isInput) continue;
                if (!input && e.Tag is "input" && e.Role is not ("submit" or "button" or "checkbox" or "radio")) continue;
                var text = $"{e.Name} {e.Label} {e.Placeholder}";
                var have = Words(text);
                var overlap = want.Count(w => have.Contains(w));
                if (overlap == 0) continue;
                var score = (double)overlap / want.Count + (double)overlap / Math.Max(1, have.Count) * 0.5;
                if (string.Equals(e.Name.Trim(), description.Trim(), StringComparison.OrdinalIgnoreCase)) score += 2;
                if (!string.IsNullOrEmpty(kind) && (e.Tag.Contains(kind, StringComparison.OrdinalIgnoreCase) || e.Role.Contains(kind, StringComparison.OrdinalIgnoreCase)
                    || (kind.Equals("button", StringComparison.OrdinalIgnoreCase) && e.Role == "submit"))) score += 0.5;
                if (score > bestScore) { bestScore = score; best = e; }
            }
            return bestScore >= 0.5 ? best : null;
        }

        private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase) { "the", "a", "an", "on", "in", "to", "button", "link", "field", "box", "input", "tab" };

        /// <summary>Splits text into meaningful lower-case words.</summary>
        /// <remarks>How it works: Regex words minus filler such as 'the' and 'button'. Purpose: Element matching.</remarks>
        private static HashSet<string> Words(string s)
            => Regex.Matches(s.ToLowerInvariant(), @"[\p{L}\p{N}]+").Select(m => m.Value).Where(w => !Stop.Contains(w)).ToHashSet();

        /// <summary>Evaluates a check without a model.</summary>
        /// <remarks>How it works: Handles title/URL, element-exists and page-shows checks (with negation). Purpose: Zero-token assertions.</remarks>
        public static (bool ok, string detail)? Check(string assertion, PageSnapshot snap)
        {
            var t = assertion.Trim().TrimEnd('.');
            if (TitleRx().Match(t) is { Success: true } ti)
            {
                var field = ti.Groups[1].Value.ToLowerInvariant() == "title" ? snap.Title : snap.Url;
                var ok = field.Contains(ti.Groups[2].Value, StringComparison.OrdinalIgnoreCase);
                return (ok, $"{ti.Groups[1].Value} is \"{field}\"");
            }
            if (ElementRx().Match(t) is { Success: true } el)
            {
                var found = Find(snap, el.Groups[1].Value, el.Groups[2].Value is "field" or "input", el.Groups[2].Value);
                return (found is not null, found is null ? "no such element" : "found " + found.Describe());
            }
            if (ShowsRx().Match(t) is { Success: true } sh)
            {
                var negate = sh.Groups[1].Success && sh.Groups[1].Value.Length > 0;
                var needle = sh.Groups[2].Value.Trim();
                var hay = Regex.Replace(snap.Text, @"\s+", " ");
                var has = hay.Contains(needle, StringComparison.OrdinalIgnoreCase)
                          || snap.Elements.Any(e => e.Name.Contains(needle, StringComparison.OrdinalIgnoreCase));
                var ok = negate ? !has : has;
                var (_, around) = TokenSaver.Snippet(snap.Text, needle, 140);
                return (ok, has ? $"found: {around}" : $"\"{needle}\" is not on the page");
            }
            return null;
        }

        /// <summary>Extracts a value from the page without a model.</summary>
        /// <remarks>How it works: Title and URL directly, then 'Label: value' lines, then the best matching sentence. Purpose: Zero-token extraction.</remarks>
        public static string? Extract(string what, PageSnapshot snap)
        {
            var key = Regex.Replace(what.Trim().TrimEnd('.'), @"^(?:the|a|an)\s+", "", RegexOptions.IgnoreCase);
            if (key.Equals("title", StringComparison.OrdinalIgnoreCase) || key.Equals("page title", StringComparison.OrdinalIgnoreCase)) return snap.Title;
            if (key.Equals("url", StringComparison.OrdinalIgnoreCase)) return snap.Url;
            // "Label: value" lines first
            foreach (var line in snap.Text.Split('\n'))
            {
                var idx = line.IndexOf(':');
                if (idx <= 0) continue;
                var label = line[..idx];
                if (Words(label).Count > 0 && Words(key).All(w => Words(label).Contains(w))) return line[(idx + 1)..].Trim();
            }
            // otherwise the sentence that best matches
            var c = TokenSaver.Compress(key, snap.Text, 40).Text.Trim();
            return c.Length == 0 || Words(key).All(w => !c.Contains(w, StringComparison.OrdinalIgnoreCase)) ? null : c;
        }

        /// <summary>Reads a browser action from a model's JSON reply.</summary>
        /// <remarks>How it works: Finds the JSON object and accepts only known actions. Purpose: Safe use of model output.</remarks>
        public static Plan? FromModel(string answer)
        {
            var start = answer.IndexOf('{');
            var end = answer.LastIndexOf('}');
            if (start < 0 || end <= start) return null;
            try
            {
                var o = JsonNode.Parse(answer[start..(end + 1)]) as JsonObject;
                var action = ((string?)o?["action"] ?? "").ToLowerInvariant();
                var id = o?["id"] is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;
                var text = (string?)o?["text"] ?? "";
                return action is "click" or "type" or "press" or "nav" or "scroll" ? new Plan(action, id, text) : null;
            }
            catch (JsonException) { return null; }
        }
    }
}
