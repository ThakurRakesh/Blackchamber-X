using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BlackchamberX.Infrastructure.Browser;

public sealed record PageElement(int Id, string Tag, string Role, string Name, string Placeholder, string Label)
{
    /// <summary>Describes an element for prompts and logs.</summary>
    /// <remarks>How it works: Formats id, tag, role, name, placeholder and label. Purpose: Compact element lists.</remarks>
    public string Describe() => $"[{Id}] {Tag}{(Role.Length > 0 && Role != Tag ? "/" + Role : "")} \"{Name}\"{(Placeholder.Length > 0 ? $" placeholder=\"{Placeholder}\"" : "")}{(Label.Length > 0 && Label != Name ? $" label=\"{Label}\"" : "")}";
}

public sealed record PageSnapshot(string Url, string Title, string Text, IReadOnlyList<PageElement> Elements);

/// <summary>What the agent needs from a browser. The real one is <see cref="CdpBrowserSession"/>; tests use a fake.</summary>
public interface IBrowserSession : IAsyncDisposable
{
    Task NavigateAsync(string url, CancellationToken ct);
    Task<PageSnapshot> SnapshotAsync(CancellationToken ct);
    Task ClickAsync(int elementId, CancellationToken ct);
    Task TypeAsync(int elementId, string text, CancellationToken ct);
    Task PressAsync(string key, CancellationToken ct);
    Task ScrollAsync(int deltaY, CancellationToken ct);
    Task<byte[]> ScreenshotAsync(CancellationToken ct);
}

/// <summary>
/// In-house Chrome DevTools Protocol client: starts the Chrome / Edge / Chromium already installed on the
/// machine in headless mode with a throw-away profile and drives it over a WebSocket. No Playwright, no
/// Selenium, no bundled browser.
/// </summary>
public sealed class CdpBrowserSession : IBrowserSession
{
    private readonly Process _process;
    private readonly string _profile;
    private readonly ClientWebSocket _ws = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _send = new(1, 1);
    private int _nextId;
    private Task? _reader;

    /// <summary>Wraps a started Chrome process.</summary>
    /// <remarks>How it works: Stores the process and its temporary profile folder. Purpose: Use Launch to start a session.</remarks>
    private CdpBrowserSession(Process process, string profile) { _process = process; _profile = profile; }

    /// <summary>Finds an installed Chrome, Edge or Chromium.</summary>
    /// <remarks>How it works: Checks the configured path, BCX_CHROME, then the usual install folders. Purpose: No bundled browser needed.</remarks>
    public static string? FindBrowser(string? configured)
    {
        var candidates = new List<string?> { configured, BlackchamberX.Domain.Common.Env.Get("CHROME") };
        if (OperatingSystem.IsWindows())
        {
            foreach (var root in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("LOCALAPPDATA") })
            {
                if (string.IsNullOrEmpty(root)) continue;
                candidates.Add(Path.Combine(root, "Google", "Chrome", "Application", "chrome.exe"));
                candidates.Add(Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe"));
                candidates.Add(Path.Combine(root, "Chromium", "Application", "chrome.exe"));
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            candidates.Add("/Applications/Google Chrome.app/Contents/MacOS/Google Chrome");
            candidates.Add("/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge");
            candidates.Add("/Applications/Chromium.app/Contents/MacOS/Chromium");
        }
        else
        {
            foreach (var n in new[] { "google-chrome", "google-chrome-stable", "chromium", "chromium-browser", "microsoft-edge" })
                candidates.Add(Path.Combine("/usr/bin", n));
        }
        return candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && File.Exists(c));
    }

    /// <summary>Starts a headless browser and connects to it.</summary>
    /// <remarks>How it works: Launches with a throw-away profile and a random debugging port, then opens the page's DevTools WebSocket. Purpose: In-house automation without Playwright or Selenium.</remarks>
    public static async Task<CdpBrowserSession> LaunchAsync(string browserPath, int width, int height, CancellationToken ct)
    {
        var profile = Training.DatasetVault.PrivateTempDirectory();
        var psi = new ProcessStartInfo(browserPath)
        {
            UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true
        };
        foreach (var a in new[] { "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check", "--disable-extensions",
                     "--disable-background-networking", "--disable-sync", "--mute-audio", "--remote-debugging-port=0", "--remote-allow-origins=*",
                     $"--window-size={width},{height}", "--user-data-dir=" + profile, "about:blank" })
            psi.ArgumentList.Add(a);
        if (!OperatingSystem.IsWindows() && Environment.UserName == "root") psi.ArgumentList.Insert(0, "--no-sandbox");
        var p = Process.Start(psi) ?? throw new InvalidOperationException("could not start the browser");
        p.ErrorDataReceived += (_, _) => { };
        p.OutputDataReceived += (_, _) => { };
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();
        var session = new CdpBrowserSession(p, profile);
        try
        {
            var portFile = Path.Combine(profile, "DevToolsActivePort");
            var sw = Stopwatch.StartNew();
            while (!File.Exists(portFile) || new FileInfo(portFile).Length == 0)
            {
                if (p.HasExited) throw new InvalidOperationException("browser exited during start");
                if (sw.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException("browser did not open its debugging port");
                await Task.Delay(100, ct);
            }
            var port = int.Parse((await File.ReadAllLinesAsync(portFile, ct))[0].Trim());
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            string? wsUrl = null;
            for (var i = 0; i < 50 && wsUrl is null; i++)
            {
                var list = JsonNode.Parse(await http.GetStringAsync("/json/list", ct)) as JsonArray;
                wsUrl = list?.FirstOrDefault(t => (string?)t?["type"] == "page")?["webSocketDebuggerUrl"]?.GetValue<string>();
                if (wsUrl is null) await Task.Delay(100, ct);
            }
            if (wsUrl is null) throw new InvalidOperationException("no browser page target");
            await session._ws.ConnectAsync(new Uri(wsUrl), ct);
            session._reader = Task.Run(session.ReadLoop);
            await session.SendAsync("Page.enable", null, ct);
            await session.SendAsync("Runtime.enable", null, ct);
            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    /// <summary>Reads DevTools messages in the background.</summary>
    /// <remarks>How it works: Assembles WebSocket frames and completes the matching pending call. Purpose: Request/response over one socket.</remarks>
    private async Task ReadLoop()
    {
        var buf = new byte[1 << 16];
        var ms = new MemoryStream();
        try
        {
            while (_ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
            {
                var r = await _ws.ReceiveAsync(buf, _cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                ms.Write(buf, 0, r.Count);
                if (!r.EndOfMessage) continue;
                var msg = JsonNode.Parse(ms.ToArray()) as JsonObject;
                ms.SetLength(0);
                if (msg?["id"] is JsonValue idv && idv.TryGetValue<int>(out var id) && _pending.TryRemove(id, out var tcs)) tcs.TrySetResult(msg);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        foreach (var t in _pending.Values) t.TrySetException(new IOException("browser connection closed"));
    }

    /// <summary>Sends a DevTools command and waits for its result.</summary>
    /// <remarks>How it works: Assigns an id, sends JSON, waits up to 30 s and raises DevTools errors. Purpose: Basis of every browser action.</remarks>
    private async Task<JsonObject> SendAsync(string method, JsonObject? parameters, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        var payload = new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parameters ?? new JsonObject() };
        await _send.WaitAsync(ct);
        try { await _ws.SendAsync(Encoding.UTF8.GetBytes(payload.ToJsonString()), WebSocketMessageType.Text, true, ct); }
        finally { _send.Release(); }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await using var reg = timeout.Token.Register(() => tcs.TrySetCanceled());
        var res = await tcs.Task;
        if (res["error"] is JsonObject err) throw new InvalidOperationException($"{method}: {(string?)err["message"]}");
        return res["result"] as JsonObject ?? new JsonObject();
    }

    /// <summary>Runs JavaScript in the page and returns the value.</summary>
    /// <remarks>How it works: Runtime.evaluate with returnByValue and awaitPromise. Purpose: Snapshots and actions.</remarks>
    private async Task<JsonNode?> EvalAsync(string expression, CancellationToken ct)
    {
        var r = await SendAsync("Runtime.evaluate", new JsonObject { ["expression"] = expression, ["returnByValue"] = true, ["awaitPromise"] = true }, ct);
        if (r["exceptionDetails"] is JsonObject ex) throw new InvalidOperationException("page script error: " + ((string?)ex["exception"]?["description"] ?? (string?)ex["text"]));
        return r["result"]?["value"];
    }

    /// <summary>Waits for the page to finish loading.</summary>
    /// <remarks>How it works: Polls document.readyState, then waits briefly. Purpose: Stable steps after navigation.</remarks>
    private async Task SettleAsync(CancellationToken ct)
    {
        for (var i = 0; i < 100; i++)
        {
            var state = (string?)await EvalAsync("document.readyState", ct);
            if (state == "complete") break;
            await Task.Delay(100, ct);
        }
        await Task.Delay(250, ct);
    }

    /// <summary>Opens a URL.</summary>
    /// <remarks>How it works: Page.navigate then waits for the load. Purpose: nav steps.</remarks>
    public async Task NavigateAsync(string url, CancellationToken ct)
    {
        await SendAsync("Page.navigate", new JsonObject { ["url"] = url }, ct);
        await Task.Delay(200, ct);
        await SettleAsync(ct);
    }

    private const string SnapshotScript = """
        (() => {
          document.querySelectorAll('[data-bcx-id]').forEach(e => e.removeAttribute('data-bcx-id'));
          const sel = 'a,button,input,select,textarea,summary,[role=button],[role=link],[role=tab],[role=checkbox],[role=menuitem],[onclick],[contenteditable=true]';
          const out = []; let id = 0;
          for (const e of document.querySelectorAll(sel)) {
            const r = e.getBoundingClientRect(), st = getComputedStyle(e);
            if (st.visibility === 'hidden' || st.display === 'none' || (r.width === 0 && r.height === 0) || e.type === 'hidden') continue;
            id++; e.setAttribute('data-bcx-id', String(id));
            const clean = s => (s || '').replace(/\s+/g, ' ').trim().slice(0, 80);
            const label = e.labels && e.labels.length ? clean(e.labels[0].innerText) : '';
            const name = clean(e.getAttribute('aria-label') || e.innerText || (e.type === 'submit' || e.type === 'button' ? e.value : '') || label || e.placeholder || e.title || e.name || e.id);
            out.push({ id, tag: e.tagName.toLowerCase(), role: e.getAttribute('role') || e.type || '', name, placeholder: clean(e.placeholder), label });
            if (out.length >= 300) break;
          }
          return JSON.stringify({ url: location.href, title: document.title, text: (document.body ? document.body.innerText : '').slice(0, 20000), elements: out });
        })()
        """;

    /// <summary>Takes a snapshot of the page.</summary>
    /// <remarks>How it works: Runs a script that tags visible interactive elements and returns them with the page text. Purpose: What the rules and the model see.</remarks>
    public async Task<PageSnapshot> SnapshotAsync(CancellationToken ct)
    {
        var json = (string?)await EvalAsync(SnapshotScript, ct) ?? "{}";
        var o = JsonNode.Parse(json) as JsonObject ?? new JsonObject();
        var els = (o["elements"] as JsonArray ?? new JsonArray()).Select(e => new PageElement(
            (int?)e?["id"] ?? 0, (string?)e?["tag"] ?? "", (string?)e?["role"] ?? "", (string?)e?["name"] ?? "",
            (string?)e?["placeholder"] ?? "", (string?)e?["label"] ?? "")).ToList();
        return new PageSnapshot((string?)o["url"] ?? "", (string?)o["title"] ?? "", (string?)o["text"] ?? "", els);
    }

    /// <summary>Builds a selector for a tagged element.</summary>
    /// <remarks>How it works: Uses the data-bcx-id attribute. Purpose: Actions on snapshot elements.</remarks>
    private static string Q(int id) => $"document.querySelector('[data-bcx-id=\"{id}\"]')";

    /// <summary>Clicks an element.</summary>
    /// <remarks>How it works: Scrolls it into view, clicks it, waits for the page. Purpose: Click steps.</remarks>
    public async Task ClickAsync(int elementId, CancellationToken ct)
    {
        var ok = await EvalAsync($"(() => {{ const e = {Q(elementId)}; if (!e) return false; e.scrollIntoView({{block:'center'}}); e.click(); return true; }})()", ct);
        if (ok?.GetValue<bool>() != true) throw new InvalidOperationException($"element {elementId} is gone");
        await SettleAsync(ct);
    }

    /// <summary>Types text into an element.</summary>
    /// <remarks>How it works: Sets the value with the native setter and fires input and change events. Purpose: Works with React-style forms.</remarks>
    public async Task TypeAsync(int elementId, string text, CancellationToken ct)
    {
        var value = JsonSerializer.Serialize(text);
        var ok = await EvalAsync($$"""
            (() => { const e = {{Q(elementId)}}; if (!e) return false; e.focus();
              if (e.isContentEditable) e.innerText = {{value}};
              else { const proto = Object.getPrototypeOf(e); const d = Object.getOwnPropertyDescriptor(proto, 'value');
                     if (d && d.set) d.set.call(e, {{value}}); else e.value = {{value}}; }
              e.dispatchEvent(new Event('input', { bubbles: true })); e.dispatchEvent(new Event('change', { bubbles: true })); return true; })()
            """, ct);
        if (ok?.GetValue<bool>() != true) throw new InvalidOperationException($"element {elementId} is gone");
    }

    /// <summary>Presses a key.</summary>
    /// <remarks>How it works: Sends keyDown and keyUp through Input.dispatchKeyEvent. Purpose: Enter, Tab, Escape, Backspace.</remarks>
    public async Task PressAsync(string key, CancellationToken ct)
    {
        var (k, code, vk, text) = key.ToLowerInvariant() switch
        {
            "enter" or "return" => ("Enter", "Enter", 13, "\r"),
            "tab" => ("Tab", "Tab", 9, ""),
            "escape" or "esc" => ("Escape", "Escape", 27, ""),
            "backspace" => ("Backspace", "Backspace", 8, ""),
            _ => throw new ArgumentException("supported keys: Enter, Tab, Escape, Backspace")
        };
        foreach (var type in new[] { "keyDown", "keyUp" })
        {
            var p = new JsonObject { ["type"] = type, ["key"] = k, ["code"] = code, ["windowsVirtualKeyCode"] = vk, ["nativeVirtualKeyCode"] = vk };
            if (type == "keyDown" && text.Length > 0) p["text"] = text;
            await SendAsync("Input.dispatchKeyEvent", p, ct);
        }
        await SettleAsync(ct);
    }

    /// <summary>Scrolls the page.</summary>
    /// <remarks>How it works: window.scrollBy. Purpose: Scroll steps.</remarks>
    public async Task ScrollAsync(int deltaY, CancellationToken ct) => await EvalAsync($"window.scrollBy(0, {deltaY}); true", ct);

    /// <summary>Captures a PNG screenshot.</summary>
    /// <remarks>How it works: Page.captureScreenshot. Purpose: Run reports.</remarks>
    public async Task<byte[]> ScreenshotAsync(CancellationToken ct)
    {
        var r = await SendAsync("Page.captureScreenshot", new JsonObject { ["format"] = "png" }, ct);
        return Convert.FromBase64String((string?)r["data"] ?? "");
    }

    /// <summary>Closes the browser and deletes its profile.</summary>
    /// <remarks>How it works: Closes politely, kills the process if needed and removes the temp profile. Purpose: No traces left on the server.</remarks>
    public async ValueTask DisposeAsync()
    {
        try { if (_ws.State == WebSocketState.Open) await SendAsync("Browser.close", null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (Exception) { /* closing anyway */ }
        _cts.Cancel();
        _ws.Dispose();
        try { if (!_process.HasExited) { _process.Kill(true); _process.WaitForExit(5000); } }
        catch (InvalidOperationException) { }
        _process.Dispose();
        for (var i = 0; i < 10; i++)
        {
            try { if (Directory.Exists(_profile)) Directory.Delete(_profile, true); break; }
            catch (IOException) { await Task.Delay(200); }
            catch (UnauthorizedAccessException) { await Task.Delay(200); }
        }
    }
}
