using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using BlackchamberX.Infrastructure.Browser;
using BlackchamberX.Infrastructure.LocalModels;
using BlackchamberX.Infrastructure.Native;

namespace BlackchamberX.Tests;

/// <summary>The in-house C++ engine (bcxcore) and the C# bridge: kernels, token saver, search, browser rules.</summary>
public class BcxCoreTests
{
    /// <summary>Test: Native engine is built and loads.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Native_engine_is_built_and_loads()
    {
        Assert.True(BcxNative.IsAvailable, "bcxcore did not load: " + BcxNative.LoadError);
        Assert.True(BcxNative.Version >= 10000);
        Assert.True(BcxNative.HardwareThreads >= 1);
    }

    /// <summary>Test: Native matmul matches managed forward and backward.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Native_matmul_matches_managed_forward_and_backward()
    {
        var rng = new Random(3);
        Mat A() => Mat.Randn(24, 40, rng, 1f);
        Mat B() => Mat.Randn(40, 36, rng, 1f);
        var a1 = A(); var b1 = B();
        var a2 = new Mat(24, 40, true); Array.Copy(a1.Data, a2.Data, a1.Data.Length);
        var b2 = new Mat(40, 36, true); Array.Copy(b1.Data, b2.Data, b1.Data.Length);
        var old = Ops.NativeThreshold;
        try
        {
            Ops.NativeThreshold = long.MaxValue;               // managed
            var targets = Enumerable.Range(0, 24).Select(i => i % 36).ToArray();
            var c1 = Ops.MatMul(a1, b1);
            Ops.CrossEntropy(c1, targets).Backward();
            Ops.NativeThreshold = 1;                           // C++
            var c2 = Ops.MatMul(a2, b2);
            Ops.CrossEntropy(c2, targets).Backward();
            for (var i = 0; i < c1.Data.Length; i++) Assert.Equal(c1.Data[i], c2.Data[i], 3);
            for (var i = 0; i < a1.G.Length; i++) Assert.Equal(a1.G[i], a2.G[i], 3);
            for (var i = 0; i < b1.G.Length; i++) Assert.Equal(b1.G[i], b2.G[i], 3);
        }
        finally { Ops.NativeThreshold = old; }
    }

    /// <summary>Test: Vector magnitude cosine and topk.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Vector_magnitude_cosine_and_topk()
    {
        Assert.Equal(5f, NativeVectors.Magnitude(new[] { 3f, 4f }), 4);
        var rows = Enumerable.Range(0, 50).Select(i => Enumerable.Range(0, 32).Select(j => (float)Math.Sin(i * 7 + j)).ToArray()).ToList();
        var top = NativeVectors.TopK(rows, rows[17], 3);
        Assert.Equal(17, top[0].index);
        Assert.Equal(1.0, top[0].score, 3);
        Assert.Equal(1.0, NativeVectors.Cosine(rows[4], rows[4]), 4);
    }

    /// <summary>Test: Token saver keeps the answer and saves tokens.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Token_saver_keeps_the_answer_and_saves_tokens()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < 60; i++) sb.Append($"Paragraph {i} is about gardening, weather and holiday plans. ");
        sb.Append("The backup job runs every night at 02:00 UTC and keeps 30 copies. ");
        for (var i = 0; i < 60; i++) sb.Append($"Paragraph {i} is about gardening, weather and holiday plans. ");
        var r = TokenSaver.Compress("when does the backup job run", sb.ToString(), 80);
        Assert.True(r.Native);
        Assert.Contains("02:00 UTC", r.Text);
        Assert.True(r.TokensAfter <= 80, $"{r.TokensAfter} tokens");
        Assert.True(r.PercentSaved > 80, $"saved {r.PercentSaved}%");
    }

    /// <summary>Test: Token saver condenses old chat turns but keeps recent ones.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Token_saver_condenses_old_chat_turns_but_keeps_recent_ones()
    {
        var msgs = new List<LocalChatMessage> { new("system", "You are helpful.") };
        for (var i = 0; i < 30; i++)
        {
            msgs.Add(new("user", $"Tell me about topic {i} in detail with plenty of words to make this long enough."));
            msgs.Add(new("assistant", $"Topic {i} is interesting because of many reasons that I will now list at some length for testing."));
        }
        msgs.Add(new("user", "And what about topic 3 again?"));
        var (outMsgs, stats) = TokenSaver.CompressHistory(msgs, 300);
        Assert.NotNull(stats);
        Assert.Equal("And what about topic 3 again?", outMsgs[^1].Content);
        Assert.Contains(outMsgs, m => m.Content.StartsWith("Earlier conversation"));
        Assert.True(stats!.TokensAfter < stats.TokensBefore / 2);
    }

    /// <summary>Test: Readable search ranks with stemming and highlights safely.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Readable_search_ranks_with_stemming_and_highlights_safely()
    {
        var docs = new List<SearchDocument>
        {
            new("1", "Cooking", "How to cook rice and lentils."),
            new("2", "Red team", "Testing chatbots for <prompt> injections: attackers hide instructions in documents."),
            new("3", "Garden", "Planting tomatoes in spring.")
        };
        var hits = TokenSaver.Search(docs, "test prompt injection", 5);
        Assert.Equal("2", hits[0].Id);
        Assert.Contains("<mark>", hits[0].SnippetHtml);
        Assert.Contains("&lt;", hits[0].SnippetHtml);            // page text is HTML-encoded, only <mark> is markup
        Assert.DoesNotContain("<prompt>", hits[0].SnippetHtml);
    }

    /// <summary>Test: Modelfile round trip.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Modelfile_round_trip()
    {
        var (from, p) = LocalModelLibrary.ParseModelfile("FROM base:latest\nPARAMETER temperature 0.2\nPARAMETER stop \"<|end|>\"\nTEMPLATE chatml\nSYSTEM \"\"\"You are\nterse.\"\"\"");
        Assert.Equal("base:latest", from);
        Assert.Equal(0.2, p.Parameters["temperature"].GetDouble(), 3);
        Assert.Equal("chatml", p.Template);
        Assert.Equal("You are\nterse.", p.System);
        Assert.Contains("<|end|>", p.Stop);
        Assert.Equal("smol:latest", LocalModelLibrary.NormalizeName("Smol"));
        Assert.Throws<BlackchamberX.Infrastructure.Services.StudioException>(() => LocalModelLibrary.NormalizeName("../../etc:passwd"));
    }

    /// <summary>Test: Chat templates detect and render.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Chat_templates_detect_and_render()
    {
        Assert.Equal("chatml", ChatTemplates.Resolve("auto", "{{<|im_start|>}}", _ => false));
        Assert.Equal("llama3", ChatTemplates.Resolve("auto", "<|start_header_id|>", _ => false));
        Assert.Equal("plain", ChatTemplates.Resolve("auto", "", _ => false));
        var s = ChatTemplates.Render("chatml", new[] { new LocalChatMessage("user", "hi") });
        Assert.Equal("<|im_start|>user\nhi<|im_end|>\n<|im_start|>assistant\n", s);
    }

    /// <summary>Test: Keep alive parses like ollama.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Theory]
    [InlineData("1h", 60.0)]
    [InlineData("30s", 0.5)]
    [InlineData("-1", -1.0)]
    [InlineData("10m", 10.0)]
    public void Keep_alive_parses_like_ollama(string value, double minutes)
        => Assert.Equal(minutes, BlackchamberX.Api.Endpoints.LocalModelEndpoints.KeepAlive(JsonValue.Create(value))!.Value, 3);
}

/// <summary>Magnitude-style browser agent: zero-token rules, suite parsing, and a run on a fake page.</summary>
public class BrowserAgentTests
{
    /// <summary>Builds a fake login page snapshot.</summary>
    /// <remarks>How it works: Fixed elements and text. Purpose: Rule tests.</remarks>
    private static PageSnapshot LoginPage(string text = "Welcome to Acme. Sign in to continue.\nOrder total: $42.50") => new("http://localhost/login", "Acme Login", text, new List<PageElement>
    {
        new(1, "a", "", "Home", "", ""),
        new(2, "input", "text", "Username", "Your username", "Username"),
        new(3, "input", "password", "Password", "", "Password"),
        new(4, "button", "submit", "Sign in", "", ""),
        new(5, "a", "", "Forgot password?", "", "")
    });

    /// <summary>Test: Parses line and json suites.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Parses_line_and_json_suites()
    {
        var s = BrowserAgentService.Parse("# Login works\nnav: http://localhost:5000/login\ntype 'ana' into username\ncheck: page shows Welcome\nextract: order total");
        Assert.Equal("Login works", s.Name);
        Assert.Equal(new[] { BrowserStepType.Nav, BrowserStepType.Act, BrowserStepType.Check, BrowserStepType.Extract }, s.Steps.Select(x => x.Type));
        var j = BrowserAgentService.Parse("{\"name\":\"j\",\"url\":\"http://localhost\",\"steps\":[\"click Sign in\",{\"type\":\"check\",\"text\":\"title contains Acme\"}]}");
        Assert.Equal("http://localhost", j.Url);
        Assert.Equal(BrowserStepType.Check, j.Steps[1].Type);
    }

    /// <summary>Test: Rules plan common actions without a model.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Theory]
    [InlineData("type 'ana' into the username field", "type", 2, "ana")]
    [InlineData("fill password with \"s3cret\"", "type", 3, "s3cret")]
    [InlineData("click Sign in", "click", 4, "")]
    [InlineData("click the sign in button", "click", 4, "")]
    [InlineData("press enter", "press", 0, "enter")]
    [InlineData("open the forgot password link", "click", 5, "")]
    [InlineData("submit", "click", 4, "")]
    public void Rules_plan_common_actions_without_a_model(string instruction, string action, int id, string text)
    {
        var plan = BrowserAgentService.Rules.Plan(instruction, LoginPage());
        Assert.NotNull(plan);
        Assert.Equal(action, plan!.Action);
        Assert.Equal(id, plan.Id);
        Assert.Equal(text, plan.Text);
    }

    /// <summary>Test: Rules return null when nothing matches.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Rules_return_null_when_nothing_matches()
        => Assert.Null(BrowserAgentService.Rules.Plan("click the purple elephant", LoginPage()));

    /// <summary>Test: Rules check assertions.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Theory]
    [InlineData("page shows Welcome", true)]
    [InlineData("page shows \"Goodbye\"", false)]
    [InlineData("page does not show Error", true)]
    [InlineData("title contains Acme", true)]
    [InlineData("url contains /login", true)]
    [InlineData("there is a Sign in button", true)]
    public void Rules_check_assertions(string assertion, bool expected)
        => Assert.Equal(expected, BrowserAgentService.Rules.Check(assertion, LoginPage())!.Value.ok);

    /// <summary>Test: Rules extract label values.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Rules_extract_label_values()
        => Assert.Equal("$42.50", BrowserAgentService.Rules.Extract("the order total", LoginPage()));

    /// <summary>Test: Model answers are parsed safely.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Model_answers_are_parsed_safely()
    {
        Assert.Equal("click", BrowserAgentService.Rules.FromModel("Sure: {\"action\":\"click\",\"id\":4}")!.Action);
        Assert.Null(BrowserAgentService.Rules.FromModel("{\"action\":\"rm -rf\"}"));
        Assert.Null(BrowserAgentService.Rules.FromModel("not json"));
    }

    private sealed class FakeSession : IBrowserSession
    {
        public string Url = "about:blank";
        public bool SignedIn;
        public readonly List<string> Log = new();
        /// <summary>Fake navigation.</summary>
        /// <remarks>How it works: Records the URL. Purpose: Browser tests without Chrome.</remarks>
        public Task NavigateAsync(string url, CancellationToken ct) { Url = url; Log.Add("nav " + url); return Task.CompletedTask; }
        /// <summary>Fake page snapshot.</summary>
        /// <remarks>How it works: Login page before sign-in, dashboard after. Purpose: Browser tests without Chrome.</remarks>
        public Task<PageSnapshot> SnapshotAsync(CancellationToken ct) => Task.FromResult(SignedIn ? new PageSnapshot(Url, "Dashboard", "Hello ana", Array.Empty<PageElement>()) : LoginPage() with { Url = Url });
        /// <summary>Fake click.</summary>
        /// <remarks>How it works: Records it; clicking Sign in signs in. Purpose: Browser tests without Chrome.</remarks>
        public Task ClickAsync(int id, CancellationToken ct) { Log.Add("click " + id); if (id == 4) SignedIn = true; return Task.CompletedTask; }
        /// <summary>Fake typing.</summary>
        /// <remarks>How it works: Records it. Purpose: Browser tests without Chrome.</remarks>
        public Task TypeAsync(int id, string text, CancellationToken ct) { Log.Add($"type {id} {text}"); return Task.CompletedTask; }
        /// <summary>Fake key press.</summary>
        /// <remarks>How it works: Records it. Purpose: Browser tests without Chrome.</remarks>
        public Task PressAsync(string key, CancellationToken ct) { Log.Add("press " + key); return Task.CompletedTask; }
        /// <summary>Fake scroll.</summary>
        /// <remarks>How it works: Does nothing. Purpose: Browser tests without Chrome.</remarks>
        public Task ScrollAsync(int d, CancellationToken ct) => Task.CompletedTask;
        /// <summary>Fake screenshot.</summary>
        /// <remarks>How it works: Returns three bytes. Purpose: Browser tests without Chrome.</remarks>
        public Task<byte[]> ScreenshotAsync(CancellationToken ct) => Task.FromResult(new byte[] { 1, 2, 3 });
        /// <summary>Fake close.</summary>
        /// <remarks>How it works: Does nothing. Purpose: Browser tests without Chrome.</remarks>
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>Builds a browser agent with a fake browser.</summary>
    /// <remarks>How it works: Creates the library, host and service and swaps the session factory. Purpose: Browser tests without Chrome.</remarks>
    private static (BrowserAgentService svc, FakeSession fake) Service(BrowserAgentOptions? o = null)
    {
        var fake = new FakeSession();
        var lib = new LocalModelLibrary(new BlackchamberX.Infrastructure.Services.StudioPaths { DataDirectory = Directory.CreateTempSubdirectory("bcx-br-").FullName },
            new LocalModelOptions(), new NoHttpFactory(), new NullAudit(), BlackchamberX.Infrastructure.Security.StudioKeyRing.LoadOrCreate(Path.Combine(Path.GetTempPath(), "bcx-br-" + Guid.NewGuid().ToString("n"), "k.key")));
        var svc = new BrowserAgentService(o ?? new BrowserAgentOptions(), new LocalModelHost(lib, new NullAudit()), new NullAudit())
        {
            SessionFactory = _ => Task.FromResult<IBrowserSession>(fake)
        };
        return (svc, fake);
    }

    /// <summary>Creates a signed-in administrator.</summary>
    /// <remarks>How it works: Signs in with the bootstrap admin (or builds an admin principal). Purpose: Admin-only features in tests.</remarks>
    private static BlackchamberX.Infrastructure.Services.StudioPrincipal Admin() => new(new BlackchamberX.Domain.Identity.Account { Email = "a@b.c", AccountType = BlackchamberX.Domain.Identity.AccountType.SuperAdmin }, null);

    /// <summary>Test: Runs a suite with zero model tokens.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Runs_a_suite_with_zero_model_tokens()
    {
        var (svc, fake) = Service();
        var suite = BrowserAgentService.Parse("nav: http://localhost/login\ntype \"ana\" into username\nfill password with \"pw\"\nclick Sign in\ncheck: page shows Hello ana\nextract: title");
        var run = await svc.RunAsync(Admin(), suite);
        Assert.True(run.Passed, string.Join("\n", run.Steps.Select(s => $"{s.Status} {s.Text}: {s.Detail}")));
        Assert.Equal(0, run.TokensUsed);
        Assert.True(run.TokensSavedEstimate > 0);
        Assert.Equal("Dashboard", run.Steps[^1].Value);
        Assert.Contains("type 2 ana", fake.Log);
        Assert.NotNull(run.ScreenshotPngBase64);
    }

    /// <summary>Test: Stops at the first failing step.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Stops_at_the_first_failing_step()
    {
        var (svc, _) = Service();
        var run = await svc.RunAsync(Admin(), BrowserAgentService.Parse("nav: http://localhost/\ncheck: page shows Goodbye\nclick Sign in"));
        Assert.False(run.Passed);
        Assert.Equal(2, run.Steps.Count);
        Assert.Equal("fail", run.Steps[1].Status);
    }

    /// <summary>Test: Blocks hosts outside the allow list and non admins.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Blocks_hosts_outside_the_allow_list_and_non_admins()
    {
        var (svc, _) = Service();
        await Assert.ThrowsAsync<BlackchamberX.Infrastructure.Services.StudioException>(() => svc.RunAsync(Admin(), BrowserAgentService.Parse("nav: https://example.com/")));
        await Assert.ThrowsAsync<BlackchamberX.Infrastructure.Services.StudioException>(() => svc.RunAsync(Admin(), BrowserAgentService.Parse("nav: file:///etc/passwd")));
        var user = new BlackchamberX.Infrastructure.Services.StudioPrincipal(new BlackchamberX.Domain.Identity.Account { Email = "u@b.c" }, null);
        await Assert.ThrowsAsync<BlackchamberX.Infrastructure.Services.StudioException>(() => svc.RunAsync(user, BrowserAgentService.Parse("nav: http://localhost/")));
    }

    /// <summary>Test: Drives a real headless browser when one is installed.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Drives_a_real_headless_browser_when_one_is_installed()
    {
        if (CdpBrowserSession.FindBrowser(null) is null) return; // no Chrome/Edge on this machine
        using var listener = new HttpListener();
        var port = Random.Shared.Next(20000, 40000);
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext c;
                try { c = await listener.GetContextAsync(); } catch (Exception) { return; }
                var html = c.Request.Url!.AbsolutePath == "/done"
                    ? "<html><head><title>Done</title></head><body><h1>Thanks, " + WebUtility.HtmlEncode(c.Request.QueryString["user"]) + "</h1><p>Order total: $9.99</p></body></html>"
                    : "<html><head><title>Shop login</title></head><body><form action='/done'><label for=u>Username</label><input id=u name=user><button type=submit>Continue</button></form></body></html>";
                var b = Encoding.UTF8.GetBytes(html);
                c.Response.ContentType = "text/html";
                await c.Response.OutputStream.WriteAsync(b);
                c.Response.Close();
            }
        });
        var lib = new LocalModelLibrary(new BlackchamberX.Infrastructure.Services.StudioPaths { DataDirectory = Directory.CreateTempSubdirectory("bcx-br-").FullName },
            new LocalModelOptions(), new NoHttpFactory(), new NullAudit(), BlackchamberX.Infrastructure.Security.StudioKeyRing.LoadOrCreate(Path.Combine(Path.GetTempPath(), "bcx-brr-" + Guid.NewGuid().ToString("n"), "k.key")));
        var svc = new BrowserAgentService(new BrowserAgentOptions(), new LocalModelHost(lib, new NullAudit()), new NullAudit());
        var run = await svc.RunAsync(Admin(), BrowserAgentService.Parse($"nav: http://127.0.0.1:{port}/\ntype 'ana' into username\nclick Continue\ncheck: page shows Thanks, ana\nextract: order total"));
        listener.Stop();
        Assert.True(run.Passed, string.Join("\n", run.Steps.Select(s => $"{s.Status} {s.Text}: {s.Detail}")));
        Assert.Equal("$9.99", run.Steps[^1].Value);
        Assert.False(string.IsNullOrEmpty(run.ScreenshotPngBase64));
    }

    internal sealed class NoHttpFactory : IHttpClientFactory { public HttpClient CreateClient(string name) => throw new InvalidOperationException("no network in tests"); }
    internal sealed class NullAudit : BlackchamberX.Application.Abstractions.IAuditSink
    {
        /// <summary>Ignores audit events.</summary>
        /// <remarks>How it works: Returns a completed task. Purpose: Unit tests without a database.</remarks>
        public Task WriteAsync(string category, string action, string outcome, string? detail = null, string? accountId = null, string? agentId = null, string? organizationId = null, CancellationToken ct = default) => Task.CompletedTask;
    }
}

/// <summary>Ollama / LM Studio compatible API on top of the C++ runner, using the tiny demo model.</summary>
[Collection("api")]
public class LocalModelApiTests(StudioFactory factory)
{
    /// <summary>Creates a signed-in administrator.</summary>
    /// <remarks>How it works: Signs in with the bootstrap admin (or builds an admin principal). Purpose: Admin-only features in tests.</remarks>
    private async Task<HttpClient> Admin()
    {
        var c = factory.CreateClient();
        var r = await c.PostAsJsonAsync("/studio/auth/login", new { email = StudioFactory.AdminEmail, password = StudioFactory.AdminPassword });
        var token = (string)(await r.Content.ReadFromJsonAsync<JsonObject>())!["token"]!;
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    /// <summary>Asserts a response succeeded and parses its JSON.</summary>
    /// <remarks>How it works: Fails with the status and body otherwise. Purpose: Clear failure messages.</remarks>
    private static async Task<JsonNode> Ok(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {body}");
        return string.IsNullOrEmpty(body) ? new JsonObject() : JsonNode.Parse(body)!;
    }

    /// <summary>Test: Full local model lifecycle over ollama openai and lmstudio apis.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Full_local_model_lifecycle_over_ollama_openai_and_lmstudio_apis()
    {
        var c = await Admin();
        var status = await Ok(await c.GetAsync("/studio/native/status"));
        Assert.True((bool)status["available"]!);

        await Ok(await c.PostAsync("/studio/local-models/demo", null));
        var tags = await Ok(await c.GetAsync("/api/tags"));
        Assert.Contains(tags["models"]!.AsArray(), m => (string?)m!["name"] == "bcx-demo:tiny");

        // weights are AES-256-GCM encrypted at rest: no GGUF header on disk
        var blob = Directory.GetFiles(Path.Combine(factory.DataDir, "models", "local", "blobs"), "*.enc").Single();
        var head = new byte[4];
        await using (var f = File.OpenRead(blob)) await f.ReadExactlyAsync(head);
        Assert.NotEqual("GGUF", Encoding.ASCII.GetString(head));

        // Ollama chat (non-streaming)
        var chat = await Ok(await c.PostAsJsonAsync("/api/chat", new { model = "bcx-demo:tiny", stream = false, messages = new[] { new { role = "user", content = "hello" } }, options = new { num_predict = 6, seed = 1 } }));
        Assert.True((bool)chat["done"]!);
        Assert.True((int)chat["eval_count"]! > 0);
        Assert.True((long)chat["eval_duration"]! > 0);

        // second call reuses the cached prompt prefix
        var again = await Ok(await c.PostAsJsonAsync("/api/chat", new { model = "bcx-demo:tiny", stream = false, messages = new[] { new { role = "user", content = "hello" } }, options = new { num_predict = 4 } }));
        Assert.True((int)again["prompt_eval_count"]! < (int)chat["prompt_eval_count"]! || (int)chat["prompt_eval_count"]! <= 1);

        // Ollama generate (streaming NDJSON)
        var gen = await c.PostAsJsonAsync("/api/generate", new { model = "bcx-demo:tiny", prompt = "hello world", options = new { num_predict = 5 } });
        var lines = (await gen.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.True((bool)JsonNode.Parse(lines[^1])!["done"]!);

        // OpenAI + LM Studio
        var oai = await Ok(await c.PostAsJsonAsync("/v1/chat/completions", new { model = "bcx-demo:tiny", max_tokens = 4, messages = new[] { new { role = "user", content = "hi" } } }));
        Assert.Equal("chat.completion", (string?)oai["object"]);
        Assert.NotNull(oai["stats"]?["tokens_per_second"]);
        var lms = await Ok(await c.GetAsync("/api/v0/models"));
        Assert.Contains(lms["data"]!.AsArray(), m => (string?)m!["id"] == "bcx-demo:tiny" && (string?)m["state"] == "loaded");
        var ps = await Ok(await c.GetAsync("/api/ps"));
        Assert.Single(ps["models"]!.AsArray(), m => (string?)m!["name"] == "bcx-demo:tiny");

        // playground SSE with the token saver
        var pg = await c.PostAsJsonAsync("/studio/playground/chat", new { model = "bcx-demo:tiny", messages = new[] { new { role = "user", content = "hi" } }, options = new { num_predict = 3 }, saveTokens = true });
        Assert.Contains("\"type\":\"done\"", await pg.Content.ReadAsStringAsync());

        // quantize (C++), copy, Modelfile create, preset, show, delete
        var q = await Ok(await c.PostAsJsonAsync("/studio/local-models/bcx-demo:tiny/quantize", new { target = "Q8_0", to = "bcx-demo:q8" }));
        Assert.Equal("Q8_0", (string?)q["quantization"]);
        await Ok(await c.PostAsJsonAsync("/api/copy", new { source = "bcx-demo:q8", destination = "bcx-copy:latest" }));
        await Ok(await c.PostAsJsonAsync("/api/create", new { model = "bcx-terse", modelfile = "FROM bcx-demo:tiny\nPARAMETER temperature 0.1\nSYSTEM Be terse." }));
        var show = await Ok(await c.PostAsJsonAsync("/api/show", new { model = "bcx-terse" }));
        Assert.Contains("temperature", (string?)show["parameters"]);
        Assert.Equal("Be terse.", (string?)show["system"]);
        await Ok(await c.PutAsJsonAsync("/studio/local-models/bcx-terse/preset", new { system = "Short answers.", template = "chatml", parameters = new { temperature = 0.3 } }));
        var info = await Ok(await c.GetAsync("/studio/local-models/bcx-copy/info"));
        Assert.Equal("llama", (string?)info["gguf"]!["metadata"]!["general.architecture"]);

        await Ok(await c.PostAsync("/studio/local-models/bcx-demo:tiny/unload", null));
        foreach (var n in new[] { "bcx-copy:latest", "bcx-demo:q8", "bcx-terse:latest" })
            Assert.True((await c.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/delete") { Content = JsonContent.Create(new { model = n }) })).IsSuccessStatusCode);
        var after = await Ok(await c.GetAsync("/studio/local-models"));
        Assert.DoesNotContain(after.AsArray(), m => (string?)m!["name"] == "bcx-copy:latest");
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync("/api/chat", new { model = "local/nope", stream = false, messages = new[] { new { role = "user", content = "x" } } })).StatusCode);
    }

    /// <summary>Test: Token saver and readable search endpoints.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Token_saver_and_readable_search_endpoints()
    {
        var c = await Admin();
        var ctx = string.Concat(Enumerable.Repeat("Unrelated filler about clouds and rain. ", 200)) + "The API key rotates every 30 days.";
        var r = await Ok(await c.PostAsJsonAsync("/studio/tokens/compress", new { query = "how often does the api key rotate", context = ctx, budget = 60 }));
        Assert.Contains("30 days", (string?)r["text"]);
        Assert.True((double)r["percentSaved"]! > 50);
        var s = await Ok(await c.PostAsJsonAsync("/studio/search/readable", new { query = "rotate key", documents = new[] { new { id = "a", title = "Keys", text = "Keys rotate monthly." }, new { id = "b", title = "Food", text = "Soup." } } }));
        Assert.Equal("a", (string?)s[0]!["id"]);
    }

    /// <summary>Test: Anonymous callers are refused.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Anonymous_callers_are_refused()
    {
        var c = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/studio/local-models")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/studio/browser/run", new { suite = "nav: http://localhost/" })).StatusCode);
    }
}

/// <summary>In-house Jinja subset for GGUF chat templates.</summary>
public class MiniJinjaTests
{
    /// <summary>Renders a template string.</summary>
    /// <remarks>How it works: MiniJinja.Render with optional variables. Purpose: Short template tests.</remarks>
    private static string R(string t, Dictionary<string, object?>? vars = null) => MiniJinja.Render(t, vars ?? new());

    /// <summary>Builds a messages list for templates.</summary>
    /// <remarks>How it works: Role/content dictionaries. Purpose: Template tests.</remarks>
    private static List<object?> Msgs(params (string role, string content)[] m)
        => m.Select(x => (object?)new Dictionary<string, object?> { ["role"] = x.role, ["content"] = x.content }).ToList();

    /// <summary>Test: Renders a chatml loop with whitespace control.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Renders_a_chatml_loop_with_whitespace_control()
    {
        const string t = "{%- for m in messages -%}<|im_start|>{{ m.role }}\n{{ m['content'] | trim }}<|im_end|>\n{%- if not loop.last %}\n{% endif -%}{%- endfor %}{% if add_generation_prompt %}\n<|im_start|>assistant\n{% endif %}";
        var s = R(t, new() { ["messages"] = Msgs(("user", " hi "), ("assistant", "yo")), ["add_generation_prompt"] = true });
        Assert.Equal("<|im_start|>user\nhi<|im_end|>\n<|im_start|>assistant\nyo<|im_end|>\n<|im_start|>assistant\n", s);
    }

    /// <summary>Test: Evaluates expressions.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Theory]
    [InlineData("{{ 1 + 2 * 3 }}", "7")]
    [InlineData("{{ 'a' ~ 1 ~ true }}", "a1True")]
    [InlineData("{{ [1,2,3] | length }}", "3")]
    [InlineData("{{ 'Hello'[1:3] }}", "el")]
    [InlineData("{{ 'x' if false else 'y' }}", "y")]
    [InlineData("{{ undefined_thing is defined }}", "False")]
    [InlineData("{{ 'abc'.startswith('ab') and 'c' in 'abc' }}", "True")]
    [InlineData("{% set ns = namespace(n=0) %}{% for i in range(4) %}{% set ns.n = ns.n + i %}{% endfor %}{{ ns.n }}", "6")]
    [InlineData("{{ {'a': 1}.get('b', 'none') }}", "none")]
    [InlineData("{{ ['a','b'] | join('-') }}{# comment #}", "a-b")]
    [InlineData("{% for x in [3,1] if x > 2 %}{{ x }}{% else %}none{% endfor %}", "3")]
    [InlineData("{{ {'k': 'v'} | tojson }}", "{\"k\":\"v\"}")]
    public void Evaluates_expressions(string template, string expected) => Assert.Equal(expected, R(template));

    /// <summary>Test: Unsupported features throw so the caller can fall back.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Unsupported_features_throw_so_the_caller_can_fall_back()
    {
        Assert.Throws<MiniJinja.TemplateException>(() => R("{% macro x() %}{% endmacro %}"));
        Assert.Throws<MiniJinja.TemplateException>(() => R("{{ raise_exception('no system role') }}"));
        Assert.Null(ChatTemplates.TryCompile("{% macro x() %}{% endmacro %}", "<s>", "</s>"));
    }

    /// <summary>Real templates of downloaded models (BCX_TEST_GGUF_DIR); skipped when absent.</summary>
    [Fact]
    public void Renders_real_model_templates_when_present()
    {
        var dir = BlackchamberX.Domain.Common.Env.Get("TEST_GGUF_DIR");
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || !BcxNative.IsAvailable) return;
        foreach (var f in Directory.GetFiles(dir, "*.gguf"))
        {
            var meta = JsonNode.Parse(BcxNative.GgufInfoJson(f))!["metadata"]!;
            var t = (string?)meta["tokenizer.chat_template"];
            if (t is null) continue;
            MiniJinja j;
            try { j = new MiniJinja(t); }
            catch (MiniJinja.TemplateException e) { throw new Xunit.Sdk.XunitException(Path.GetFileName(f) + ": " + e.Message); }
            var text = ChatTemplates.RenderJinja(j, new[] { new LocalChatMessage("system", "Be brief."), new LocalChatMessage("user", "What is 2+2?") }, "<bos>", "<eos>");
            Assert.Contains("What is 2+2?", text);
            Assert.Contains("Be brief.", text);
        }
    }
}
