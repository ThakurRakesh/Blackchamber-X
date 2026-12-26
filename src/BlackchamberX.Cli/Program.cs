using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Training;
using BlackchamberX.Infrastructure.Native;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Training;

// clms — Blackchamber-X command line
return await Cli.RunAsync(args);

internal static class Cli
{
    private const string Usage = """
        clms — Blackchamber-X CLI

          clms status [--url http://127.0.0.1:5000]      check studio connection and version
          clms keygen                                   new base64 key for CLMS_CONFIG_KEY
          clms protect <value>                          encrypt a config value → enc:... (uses CLMS_CONFIG_KEY)
          clms reveal <enc:value>                       decrypt a config value (uses CLMS_CONFIG_KEY)
          clms integrity keygen <dir>                   create ECDSA P-384 signing keys (keep the private key offline)
          clms integrity sign <publishDir> <private.pem>
          clms integrity verify <publishDir> <public.pem>
          clms train <data.txt|jsonl> <out-name> [--steps N] [--layers N] [--dim N] [--heads N] [--ctx N] [--vocab N] [--data-dir DIR]
                                                        train a NEW model from scratch, offline, on this data only
          clms run <model.clmsgpt.enc> "<question>" [--max N] [--temp T] [--data-dir DIR]
          clms chat <agent> [--url http://127.0.0.1:5000] [--key clms_...]
                                                        interactive chat with a Studio agent (/exit to quit)
          clms gguf info <model.gguf>                   GGUF metadata and tensor list (C++ engine)
          clms gguf run <model.gguf> "<prompt>" [--max N]
                                                        run a GGUF model in-process (like "ollama run")
          clms gguf quantize <in.gguf> <out.gguf> Q8_0|Q4_0|F16
          clms compress "<question>" <file> [--budget N] keep only what answers the question (token saver)
          clms file encrypt <in> [out.bcx]               password-protect a file (AES-256; password asked, or BCX_FILE_PASSWORD)
          clms file decrypt <in.bcx> [out]               open a .bcx file
          clms key passphrase [--data-dir DIR]          wrap the master key with a new passphrase
          clms mcp [--url http://127.0.0.1:5000] [--key clms_...]
                                                        MCP stdio server for Claude Desktop / Claude Code
        """;

    /// <summary>Runs the clms command line.</summary>
    /// <remarks>How it works: Dispatches the first argument to a command and turns expected errors into exit code 2. Purpose: Entry point for every CLI command.</remarks>
    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            return args.FirstOrDefault() switch
            {
                "status" => await StatusAsync(args),
                "keygen" => Print(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
                "protect" when args.Length >= 2 => Print(ConfigProtector.Encrypt(args[1], RequireKey())),
                "reveal" when args.Length >= 2 => Print(ConfigProtector.Decrypt(args[1], RequireKey())),
                "integrity" => Integrity(args),
                "train" when args.Length >= 3 => await TrainAsync(args),
                "run" when args.Length >= 3 => await RunModelAsync(args),
                "chat" when args.Length >= 2 => await ChatAsync(args),
                "mcp" => await McpAsync(args),
                "gguf" => Gguf(args),
                "compress" when args.Length >= 3 => Compress(args),
                "file" when args.Length >= 3 => await FileAsync(args),
                "key" when args.ElementAtOrDefault(1) == "passphrase" => KeyPassphrase(args),
                _ => Print(Usage, 1)
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or CryptographicException or HttpRequestException or FormatException)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            return 2;
        }
    }

    /// <summary>Prints a line and returns an exit code.</summary>
    /// <remarks>How it works: Writes to stdout. Purpose: Keeps command methods short.</remarks>
    private static int Print(string s, int code = 0)
    {
        Console.WriteLine(s);
        return code;
    }

    /// <summary>Reads the config key from the environment.</summary>
    /// <remarks>How it works: Uses ConfigProtector and fails when CLMS_CONFIG_KEY is missing. Purpose: Needed by protect and reveal.</remarks>
    private static byte[] RequireKey()
        => ConfigProtector.KeyFromEnvironment() ?? throw new InvalidOperationException($"set {ConfigProtector.KeyVariable} first (clms keygen)");

    /// <summary>Reads a --name value option.</summary>
    /// <remarks>How it works: Finds the option and returns the next argument, or the fallback. Purpose: Simple option parsing.</remarks>
    private static string Opt(string[] args, string name, string fallback)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
    }

    /// <summary>Checks the Studio is reachable.</summary>
    /// <remarks>How it works: Calls /studio/about and /studio/health and prints them. Purpose: Quick connectivity test.</remarks>
    private static async Task<int> StatusAsync(string[] args)
    {
        var url = Opt(args, "--url", BlackchamberX.Domain.Common.Env.Get("API_URL") ?? "http://127.0.0.1:5000").TrimEnd('/');
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            var res = await client.GetStringAsync($"{url}/api/version");
            Console.WriteLine($"Connected to Studio at {url}: {res}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to connect to Studio at {url}: {ex.Message}");
            return 1;
        }
    }

    /// <summary>Runs an MCP stdio server.</summary>
    /// <remarks>How it works: Reads JSON-RPC lines from stdin and forwards them to the Studio's /mcp endpoint. Purpose: Connects Claude Desktop and Claude Code to the Studio.</remarks>
    private static async Task<int> McpAsync(string[] args)
    {
        var url = Opt(args, "--url", BlackchamberX.Domain.Common.Env.Get("API_URL") ?? "http://127.0.0.1:5000").TrimEnd('/');
        var key = Opt(args, "--key", Opt(args, "--api-key", BlackchamberX.Domain.Common.Env.Get("API_KEY") ?? ""));

        using var client = new HttpClient();
        if (!string.IsNullOrWhiteSpace(key))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        string? line;
        while ((line = await Console.In.ReadLineAsync()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var content = new StringContent(line, System.Text.Encoding.UTF8, "application/json");
                var response = await client.PostAsync($"{url}/mcp", content);
                var respText = await response.Content.ReadAsStringAsync();
                await Console.Out.WriteLineAsync(respText);
                await Console.Out.FlushAsync();
            }
            catch (Exception ex)
            {
                var errObj = new
                {
                    jsonrpc = "2.0",
                    error = new { code = -32603, message = ex.Message }
                };
                await Console.Out.WriteLineAsync(JsonSerializer.Serialize(errObj));
                await Console.Out.FlushAsync();
            }
        }
        return 0;
    }

    /// <summary>Runs the gguf sub-commands.</summary>
    /// <remarks>How it works: info prints metadata, quantize writes a new file, run generates text in-process with the C++ engine. Purpose: Ollama-like model tools from the terminal.</remarks>
    private static int Gguf(string[] args)
    {
        switch (args.ElementAtOrDefault(1))
        {
            case "info" when args.Length >= 3:
                return Print(JsonNode.Parse(BlackchamberX.Infrastructure.LocalModels.BcxNative.GgufInfoJson(args[2]))!.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            case "quantize" when args.Length >= 5:
                BlackchamberX.Infrastructure.LocalModels.BcxNative.Quantize(args[2], args[3], args[4]);
                return Print($"wrote {args[3]} ({new FileInfo(args[3]).Length / 1e6:0.0} MB)");
            case "run" when args.Length >= 4:
                var tps = BlackchamberX.Infrastructure.LocalModels.LocalModelHost.RunFile(args[2], args[3], int.Parse(Opt(args, "--max", "256")), s => Console.Write(s));
                Console.Error.WriteLine($"\n[{tps:0.0} tokens/s]");
                return 0;
            default:
                return Print(Usage, 1);
        }
    }

    /// <summary>Reads a secret without echoing it.</summary>
    /// <remarks>How it works: Uses the named environment variable when set, otherwise reads keys from the console. Purpose: Passwords never appear in shell history.</remarks>
    private static string ReadSecret(string label, string envName)
    {
        var env = Environment.GetEnvironmentVariable(envName);
        if (!string.IsNullOrEmpty(env)) return env;
        Console.Error.Write(label + ": ");
        var sb = new System.Text.StringBuilder();
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        while (true)
        {
            var k = Console.ReadKey(intercept: true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; continue; }
            sb.Append(k.KeyChar);
        }
        Console.Error.WriteLine();
        return sb.ToString();
    }

    /// <summary>Encrypts or decrypts a .bcx file.</summary>
    /// <remarks>How it works: Asks for the password and streams the file through BcxFileCrypto. Purpose: Password-protects files offline.</remarks>
    private static async Task<int> FileAsync(string[] args)
    {
        var input = args[2];
        switch (args[1])
        {
            case "encrypt":
            {
                var output = args.ElementAtOrDefault(3) is { Length: > 0 } o && !o.StartsWith("--") ? o : input + BcxFileCrypto.Extension;
                var pw = ReadSecret("Password", "BCX_FILE_PASSWORD");
                await using var src = File.OpenRead(input);
                await using var dst = File.Create(output);
                try { await BcxFileCrypto.EncryptAsync(src, dst, pw, new CryptoSettings()); }
                catch (ArgumentException e) { dst.Close(); File.Delete(output); throw new InvalidOperationException(e.Message); }
                return Print($"wrote {output}");
            }
            case "decrypt":
            {
                var output = args.ElementAtOrDefault(3) is { Length: > 0 } o && !o.StartsWith("--") ? o
                    : input.EndsWith(BcxFileCrypto.Extension, StringComparison.OrdinalIgnoreCase) ? input[..^4] : input + ".out";
                var pw = ReadSecret("Password", "BCX_FILE_PASSWORD");
                await using var src = File.OpenRead(input);
                var ms = new MemoryStream();
                await BcxFileCrypto.DecryptAsync(src, ms, pw);
                await File.WriteAllBytesAsync(output, ms.ToArray());
                return Print($"wrote {output}");
            }
            default: return Print(Usage, 1);
        }
    }

    /// <summary>Re-wraps the master key under a new passphrase.</summary>
    /// <remarks>How it works: Reads the current and new passphrases and calls StudioKeyRing.ChangePassphrase. Purpose: Rotates the passphrase that protects all data.</remarks>
    private static int KeyPassphrase(string[] args)
    {
        var file = Path.Combine(Opt(args, "--data-dir", "data"), "keys", "master.key");
        if (!File.Exists(file)) throw new InvalidOperationException($"no key file at {file}");
        var current = ReadSecret("Current passphrase (empty if none)", "BCX_MASTER_PASSPHRASE");
        var next = ReadSecret("New passphrase (12+ characters)", "BCX_NEW_MASTER_PASSPHRASE");
        try { StudioKeyRing.ChangePassphrase(file, current.Length == 0 ? null : current, next); }
        catch (ArgumentException e) { throw new InvalidOperationException(e.Message); }
        return Print("master key re-wrapped; set BCX_MASTER_PASSPHRASE to the new passphrase before starting the studio");
    }

    /// <summary>Compresses a file for a question.</summary>
    /// <remarks>How it works: Runs TokenSaver.Compress and prints the text and the savings. Purpose: Token saver from the terminal.</remarks>
    private static int Compress(string[] args)
    {
        var r = BlackchamberX.Infrastructure.LocalModels.TokenSaver.Compress(args[1], File.ReadAllText(args[2]), int.Parse(Opt(args, "--budget", "512")));
        Console.WriteLine(r.Text);
        Console.Error.WriteLine($"[{r.TokensBefore} -> {r.TokensAfter} tokens, saved {r.PercentSaved}%]");
        return 0;
    }

    /// <summary>Runs the integrity sub-commands.</summary>
    /// <remarks>How it works: keygen creates ECDSA keys, sign writes the manifest, verify checks it. Purpose: DLL locks for release builds.</remarks>
    private static int Integrity(string[] args)
    {
        switch (args.ElementAtOrDefault(1))
        {
            case "keygen" when args.Length >= 3:
                Directory.CreateDirectory(args[2]);
                var (priv, pub) = IntegrityGuard.CreateKeyPair();
                File.WriteAllText(Path.Combine(args[2], "integrity-private.pem"), priv);
                File.WriteAllText(Path.Combine(args[2], "integrity-public.pem"), pub);
                return Print($"wrote keys to {args[2]} — keep integrity-private.pem offline; set CLMS_INTEGRITY_PUBLIC_KEY to the public PEM");
            case "sign" when args.Length >= 4:
                IntegrityGuard.Sign(args[2], File.ReadAllText(args[3]));
                return Print($"signed {IntegrityGuard.ManifestName} in {args[2]}");
            case "verify" when args.Length >= 4:
                var r = IntegrityGuard.Verify(args[2], File.ReadAllText(args[3]));
                Console.WriteLine(r.Message);
                foreach (var p in r.Problems) Console.WriteLine("  - " + p);
                return r.Ok ? 0 : 3;
            default:
                return Print(Usage, 1);
        }
    }

    /// <summary>Opens the encrypted native model store.</summary>
    /// <remarks>How it works: Loads the master key ring from the data directory. Purpose: Used by train and run.</remarks>
    private static NativeModelStore Store(string[] args)
    {
        var dataDir = Opt(args, "--data-dir", "data");
        var keys = StudioKeyRing.LoadOrCreate(Path.Combine(dataDir, "keys", "master.key"));
        return new NativeModelStore(new AesGcmStreamingCrypto(), keys);
    }

    /// <summary>Trains a new model from scratch on one dataset.</summary>
    /// <remarks>How it works: Reads the data, trains the in-house GPT and saves it encrypted. Purpose: Offline, data-scoped models.</remarks>
    private static async Task<int> TrainAsync(string[] args)
    {
        var dataPath = args[1];
        var outName = args[2];
        var dataDir = Opt(args, "--data-dir", "data");
        var steps = int.Parse(Opt(args, "--steps", "200"));
        var layers = int.Parse(Opt(args, "--layers", "2"));
        var dim = int.Parse(Opt(args, "--dim", "64"));
        var heads = int.Parse(Opt(args, "--heads", "4"));
        var ctx = int.Parse(Opt(args, "--ctx", "64"));
        var vocab = int.Parse(Opt(args, "--vocab", "500"));

        var trainer = new NativeTrainer(Store(args));
        var job = new TrainingJob
        {
            OutputModelName = outName,
            Steps = steps,
            Layers = layers,
            EmbeddingDim = dim,
            Heads = heads,
            ContextLength = ctx,
            VocabSize = vocab
        };
        var progress = new Progress<string>(line => Console.WriteLine(line));
        var outDir = Path.Combine(dataDir, "models", "native");
        var output = await trainer.RunAsync(job, new TrainingDataset { FilePath = dataPath }, null, outDir, progress);
        Console.WriteLine($"\ntrained: {output.ModelPath} (loss {output.FinalLoss:F4})");
        return 0;
    }

    /// <summary>Runs a trained in-house model on one question.</summary>
    /// <remarks>How it works: Loads the encrypted model and generates an answer. Purpose: Quick model check.</remarks>
    private static async Task<int> RunModelAsync(string[] args)
    {
        var path = args[1];
        var question = args[2];
        var maxTokens = int.Parse(Opt(args, "--max", "64"));
        var temp = double.Parse(Opt(args, "--temp", "0.2"));
        var runtime = new NativeModelRuntime(Store(args));
        var req = new GenerationRequest(path, new[] { new ChatTurn("user", question) }, maxTokens, temp);
        await foreach (var piece in runtime.GenerateAsync(req))
            Console.Write(piece);
        Console.WriteLine();
        return 0;
    }

    /// <summary>Chats with a Studio agent from the terminal.</summary>
    /// <remarks>How it works: Signs in with an API key and loops over /studio/chat. Purpose: Agent access without the browser.</remarks>
    private static async Task<int> ChatAsync(string[] args)
    {
        var url = Opt(args, "--url", "http://127.0.0.1:5000");
        var key = Opt(args, "--key", "");
        using var http = new HttpClient { BaseAddress = new Uri(url) };
        if (!string.IsNullOrEmpty(key)) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);

        Console.WriteLine($"Chatting with {args[1]} via {url}. Type /exit to quit, /back to pop last turn.");
        var history = new JsonArray();
        var session = Guid.NewGuid().ToString("N");
        while (true)
        {
            Console.Write("> ");
            var line = Console.ReadLine();
            if (line is null || line.Trim() == "/exit") return 0;
            if (line.Trim() == "/back")
            {
                if (history.Count >= 2) { history.RemoveAt(history.Count - 1); history.RemoveAt(history.Count - 1); }
                Console.WriteLine("(last exchange removed)");
                continue;
            }
            if (string.IsNullOrWhiteSpace(line)) continue;
            history.Add(new JsonObject { ["role"] = "user", ["content"] = line });
            var body = new JsonObject { ["model"] = args[1], ["stream"] = false, ["session_id"] = session, ["messages"] = history.DeepClone() };
            using var resp = await http.PostAsJsonAsync("/api/chat", body);
            var json = await resp.Content.ReadFromJsonAsync<JsonObject>();
            if (!resp.IsSuccessStatusCode)
            {
                Console.WriteLine($"[{(int)resp.StatusCode}] {json?["error"]}");
                history.RemoveAt(history.Count - 1);
                continue;
            }
            var text = (string?)json?["message"]?["content"] ?? "";
            var meta = json?["clms"];
            Console.WriteLine(text);
            Console.WriteLine($"   [{meta?["classification"]}{((bool?)meta?["refused"] == true ? " · refused" : "")}]");
            history.Add(new JsonObject { ["role"] = "assistant", ["content"] = text });
        }
    }
}
