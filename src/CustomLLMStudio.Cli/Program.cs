using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using CustomLLMStudio.Domain.Training;
using CustomLLMStudio.Infrastructure.Native;
using CustomLLMStudio.Infrastructure.Security;
using CustomLLMStudio.Infrastructure.Training;

// clms — Custom LLM Studio command line
return await Cli.RunAsync(args);

internal static class Cli
{
    private const string Usage = """
        clms — Custom LLM Studio CLI

          clms keygen                                   new base64 key for CLMS_CONFIG_KEY
          clms protect <value>                          encrypt a config value → enc:... (uses CLMS_CONFIG_KEY)
          clms reveal <enc:value>                       decrypt a config value (uses CLMS_CONFIG_KEY)
          clms integrity keygen <dir>                   create ECDSA P-384 signing keys (keep the private key offline)
          clms integrity sign <publishDir> <private.pem>
          clms integrity verify <publishDir> <public.pem>
          clms train <data.txt|jsonl> <out-name> [--steps N] [--layers N] [--dim N] [--heads N] [--ctx N] [--vocab N] [--data-dir DIR]
                                                        train a NEW model from scratch, offline, on this data only
          clms run <model.clmsgpt.enc> "<question>" [--max N] [--temp T] [--data-dir DIR]
          clms chat <agent> [--url http://127.0.0.1:11435] [--key clms_...]
                                                        interactive chat with a Studio agent (/exit to quit)
        """;

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            return args.FirstOrDefault() switch
            {
                "keygen" => Print(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
                "protect" when args.Length >= 2 => Print(ConfigProtector.Encrypt(args[1], RequireKey())),
                "reveal" when args.Length >= 2 => Print(ConfigProtector.Decrypt(args[1], RequireKey())),
                "integrity" => Integrity(args),
                "train" when args.Length >= 3 => await TrainAsync(args),
                "run" when args.Length >= 3 => await RunModelAsync(args),
                "chat" when args.Length >= 2 => await ChatAsync(args),
                _ => Print(Usage, 1)
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or CryptographicException or HttpRequestException or FormatException)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            return 2;
        }
    }

    private static int Print(string s, int code = 0)
    {
        Console.WriteLine(s);
        return code;
    }

    private static byte[] RequireKey()
        => ConfigProtector.KeyFromEnvironment() ?? throw new InvalidOperationException($"set {ConfigProtector.KeyVariable} first (clms keygen)");

    private static string Opt(string[] args, string name, string fallback)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
    }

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

    private static NativeModelStore Store(string[] args)
    {
        var dataDir = Opt(args, "--data-dir", "data");
        var keys = StudioKeyRing.LoadOrCreate(Path.Combine(dataDir, "keys", "master.key"));
        return new NativeModelStore(new AesGcmStreamingCrypto(), keys);
    }

    private static async Task<int> TrainAsync(string[] args)
    {
        var store = Store(args);
        var job = new TrainingJob
        {
            OutputModelName = args[2],
            Method = TrainingMethod.Scratch,
            Steps = int.Parse(Opt(args, "--steps", "300")),
            Layers = int.Parse(Opt(args, "--layers", "2")),
            EmbeddingDim = int.Parse(Opt(args, "--dim", "64")),
            Heads = int.Parse(Opt(args, "--heads", "4")),
            ContextLength = int.Parse(Opt(args, "--ctx", "64")),
            VocabSize = int.Parse(Opt(args, "--vocab", "512")),
            LearningRate = 3e-3
        };
        await using var fs = File.OpenRead(args[1]);
        var dataset = new TrainingDataset
        {
            Name = Path.GetFileNameWithoutExtension(args[1]),
            FilePath = Path.GetFullPath(args[1]),
            ContentSha384 = Convert.ToHexString(await SHA384.HashDataAsync(fs))
        };
        var trainer = new NativeTrainer(store);
        var outDir = Path.Combine(Opt(args, "--data-dir", "data"), "models");
        var result = await trainer.RunAsync(job, dataset, null, outDir, new Progress<string>(Console.WriteLine));
        return Print($"done: {result.Summary}\nmodel: {result.ModelPath}");
    }

    private static async Task<int> RunModelAsync(string[] args)
    {
        var model = await Store(args).LoadAsync(args[1]);
        var prompt = GptModel.FormatPrompt(args[2]);
        foreach (var piece in model.Generate(prompt, int.Parse(Opt(args, "--max", "80")), double.Parse(Opt(args, "--temp", "0.0"), System.Globalization.CultureInfo.InvariantCulture)))
            Console.Write(piece);
        Console.WriteLine();
        return 0;
    }

    private static async Task<int> ChatAsync(string[] args)
    {
        var url = Opt(args, "--url", "http://127.0.0.1:11435");
        var key = Opt(args, "--key", Environment.GetEnvironmentVariable("CLMS_API_KEY") ?? "");
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("pass --key or set CLMS_API_KEY");
        using var http = new HttpClient { BaseAddress = new Uri(url), Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);

        var history = new JsonArray();
        var session = Guid.NewGuid().ToString("N");
        Console.WriteLine($"chatting with '{args[1]}' at {url} — type /exit to quit, /back to drop the last exchange");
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
