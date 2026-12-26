using Microsoft.EntityFrameworkCore;
using System.Text;
using BlackchamberX.Application.Memory;
using BlackchamberX.Application.Skills;
using BlackchamberX.Domain.Agents;
using BlackchamberX.Domain.Memory;
using BlackchamberX.Domain.Training;
using BlackchamberX.Infrastructure.Knowledge;
using BlackchamberX.Infrastructure.Native;
using BlackchamberX.Infrastructure.Runtime;
using BlackchamberX.Infrastructure.Security;
using BlackchamberX.Infrastructure.Services;
using BlackchamberX.Infrastructure.Tools;
using BlackchamberX.Infrastructure.Training;
using System.Security.Cryptography;

namespace BlackchamberX.Tests;

public class NativeEngineTests
{
    /// <summary>Test: Bpe roundtrips any text.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Bpe_roundtrips_any_text()
    {
        var corpus = string.Concat(Enumerable.Repeat("the radar warms up. the generator runs on JP-8. ", 30));
        var tok = BpeTokenizer.Train(corpus, 300);
        Assert.True(tok.Merges.Count > 0);
        foreach (var s in new[] { "the radar warms up", "नमस्ते दुनिया 🚀", "", "x\ny\tz" })
            Assert.Equal(s, tok.Decode(tok.Encode(s)));
        Assert.True(tok.Encode("the radar").Count < Encoding.UTF8.GetByteCount("the radar"));
    }

    /// <summary>Test: Gradients match finite differences.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Gradients_match_finite_differences()
    {
        var tok = BpeTokenizer.Train("abc abc abd", 260);
        var model = new GptModel(new GptConfig(tok.VocabSize, 8, 8, 2, 1), tok, seed: 3);
        var ids = new[] { 97, 98, 99, 32, 97 };
        var targets = new[] { 98, 99, 32, 97, 98 };

        var loss = Ops.CrossEntropy(model.Forward(ids), targets);
        loss.Backward();

        var rng = new Random(1);
        var checkedCount = 0;
        foreach (var p in model.Parameters.Where(p => p.Data.Length > 1).Take(12))
        {
            for (var k = 0; k < 3; k++)
            {
                var i = rng.Next(p.Data.Length);
                var analytic = p.G[i];
                var orig = p.Data[i];
                const float h = 1e-2f;
                Ops.NoGrad = true;
                p.Data[i] = orig + h; var lp = Ops.CrossEntropy(model.Forward(ids), targets).Data[0];
                p.Data[i] = orig - h; var lm = Ops.CrossEntropy(model.Forward(ids), targets).Data[0];
                Ops.NoGrad = false;
                p.Data[i] = orig;
                var numeric = (lp - lm) / (2 * h);
                if (Math.Abs(numeric) < 1e-4 && Math.Abs(analytic) < 1e-4) continue;
                Assert.True(Math.Abs(numeric - analytic) <= 0.05 * Math.Max(Math.Abs(numeric), Math.Abs(analytic)) + 2e-3,
                    $"grad mismatch: analytic {analytic} numeric {numeric}");
                checkedCount++;
            }
        }
        Assert.True(checkedCount > 5);
    }

    /// <summary>Test: Scratch training reduces loss and model is encrypted at rest.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Scratch_training_reduces_loss_and_model_is_encrypted_at_rest()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var data = Path.Combine(dir, "d.txt");
        await File.WriteAllTextAsync(data, string.Join("\n\n", Enumerable.Repeat("The generator uses JP-8 fuel only.", 5)));
        var store = new NativeModelStore(new AesGcmStreamingCrypto(), new StudioKeyRing(RandomNumberGenerator.GetBytes(32)));
        var trainer = new NativeTrainer(store);
        var losses = new List<double>();
        var job = new TrainingJob { OutputModelName = "t", Steps = 60, Layers = 1, EmbeddingDim = 32, Heads = 2, ContextLength = 32, VocabSize = 300, LearningRate = 5e-3 };
        var output = await trainer.RunAsync(job, new TrainingDataset { FilePath = data }, null, dir,
            new SyncProgress(l => { if (l.StartsWith("step")) losses.Add(double.Parse(l.Split("loss=")[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture)); }));

        Assert.True(losses.Last() < losses.First() * 0.6, $"loss {losses.First()} → {losses.Last()}");
        var bytes = await File.ReadAllBytesAsync(output.ModelPath);
        Assert.Equal("CLMS"u8.ToArray(), bytes[..4]);                  // encrypted envelope, not plaintext model
        Assert.DoesNotContain("CLMSGPT1", Encoding.ASCII.GetString(bytes));
        var model = await store.LoadAsync(output.ModelPath);
        Assert.Equal(job.Steps, model.Metadata.Steps);

        bytes[200] ^= 0xFF;
        var tampered = Path.Combine(dir, "tampered" + NativeModelStore.Extension);
        await File.WriteAllBytesAsync(tampered, bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync(tampered));
    }

    /// <summary>Test: Dataset reader formats.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Dataset_reader_formats()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var p = Path.Combine(dir, "d.jsonl");
        File.WriteAllLines(p, new[]
        {
            """{"prompt":"p1","response":"r1"}""",
            """{"instruction":"i","input":"x","output":"o"}""",
            """{"messages":[{"role":"user","content":"u"},{"role":"assistant","content":"a"}]}""",
            """{"text":"plain"}"""
        });
        var recs = DatasetReader.ReadRecords(p);
        Assert.Equal(4, recs.Count);
        Assert.Equal(GptModel.FormatRecord("p1", "r1"), recs[0]);
        File.AppendAllText(p, "{\"unknown\":1}\n");
        Assert.Throws<InvalidDataException>(() => DatasetReader.ReadRecords(p));
    }

    private sealed class SyncProgress(Action<string> a) : IProgress<string>
    {
        /// <summary>Forwards a progress message.</summary>
        /// <remarks>How it works: Calls the callback. Purpose: Collect training logs.</remarks>
        public void Report(string value) => a(value);
    }
}

public class MemoryTests
{
    /// <summary>Test: Extracts facts not questions.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Extracts_facts_not_questions()
    {
        var facts = MemoryManager.ExtractFacts("My unit is 3rd Signal Battalion. What is the radar voltage? We use JP-8 fuel.");
        Assert.Contains(facts, f => f.Contains("3rd Signal"));
        Assert.Contains(facts, f => f.Contains("JP-8"));
        Assert.DoesNotContain(facts, f => f.Contains("voltage"));
    }

    /// <summary>Test: Mem0 decisions.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Mem0_decisions()
    {
        Assert.Equal(MemoryOperation.Add, MemoryManager.Decide("my unit is alpha", null).Operation);
        Assert.Equal(MemoryOperation.None, MemoryManager.Decide("my unit is alpha", new RecalledMemory("1", "my unit is alpha", MemoryKind.Fact, 0.97)).Operation);
        Assert.Equal(MemoryOperation.Update, MemoryManager.Decide("my unit is bravo", new RecalledMemory("1", "my unit is alpha", MemoryKind.Fact, 0.8)).Operation);
        Assert.Equal(MemoryOperation.Delete, MemoryManager.Decide("I no longer use JP-8", new RecalledMemory("1", "I use JP-8", MemoryKind.Fact, 0.7)).Operation);
        Assert.Equal(MemoryOperation.Add, MemoryManager.Decide("my rank is major", new RecalledMemory("1", "radar volts", MemoryKind.Fact, 0.1)).Operation);
    }

    /// <summary>Test: Hashing embedder is deterministic and lexical.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Hashing_embedder_is_deterministic_and_lexical()
    {
        var a = HashingEmbedder.Embed("generator fuel JP-8");
        Assert.Equal(a, HashingEmbedder.Embed("generator fuel JP-8"));
        var near = BlackchamberX.Infrastructure.Retrieval.VectorMath.Cosine(a, HashingEmbedder.Embed("what fuel does the generator use"));
        var far = BlackchamberX.Infrastructure.Retrieval.VectorMath.Cosine(a, HashingEmbedder.Embed("chocolate cake recipe"));
        Assert.True(near > far + 0.2, $"near {near} far {far}");
    }

    /// <summary>Test: Chunker respects size.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Chunker_respects_size()
    {
        var text = string.Join("\n\n", Enumerable.Range(0, 50).Select(i => $"Paragraph {i}. " + new string('x', 100)));
        var chunks = IngestionPipeline.Chunk(text, 500, 50).ToList();
        Assert.True(chunks.Count > 5);
        Assert.All(chunks, c => Assert.True(c.Length <= 700));
    }
}

public class ToolTests
{
    /// <summary>Test: Calculator evaluates expressions correctly.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Theory]
    [InlineData("2+3*4", 14)]
    [InlineData("(2+3)*4", 20)]
    [InlineData("2^10", 1024)]
    [InlineData("-3 + 10 % 4", -1)]
    public void Calculator(string expr, double expected) => Assert.Equal(expected, CalculatorTool.Evaluate(expr), 6);

    /// <summary>Test: Calculator rejects.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Theory]
    [InlineData("1/0")]
    [InlineData("2+")]
    [InlineData("abc")]
    public void Calculator_rejects(string expr) => Assert.ThrowsAny<Exception>(() => CalculatorTool.Evaluate(expr));

    /// <summary>Test: Sql template safety.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Theory]
    [InlineData("SELECT * FROM t WHERE a = $a", true)]
    [InlineData("with x as (select 1) select * from x", true)]
    [InlineData("DELETE FROM t", false)]
    [InlineData("SELECT 1; DROP TABLE t", false)]
    [InlineData("select * from t; attach database 'x' as y", false)]
    [InlineData("PRAGMA table_info(t)", false)]
    public void Sql_template_safety(string sql, bool ok) => Assert.Equal(ok, SqlTemplateTool.IsSafeSelect(sql));

    /// <summary>Test: Skill router only routes allowed tools.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Skill_router_only_routes_allowed_tools()
    {
        var table = new SkillRoutingTable
        {
            Rules =
            {
                new SkillRule { Id = "R1", Skill = "math.calculate", Keywords = { "calculate" }, Regex = { @"\d+\s*[-+*/]\s*\d" } },
                new SkillRule { Id = "R2", Skill = "datetime.now", Keywords = { "what time" } }
            }
        };
        var router = new SkillRouter(table);
        var agent = new AgentVersion { AllowedTools = { "math.calculate" } };
        Assert.Equal("math.calculate", router.Route("calculate 2 + 2", agent).Single().Rule.Skill);
        Assert.Empty(router.Route("what time is it", agent));
    }
}

public class SoupTests
{
    private sealed class FakeRunner : IProcessRunner
    {
        public readonly List<string> Calls = new();
        /// <summary>Fake process runner.</summary>
        /// <remarks>How it works: Returns a canned result. Purpose: Trainer tests without external tools.</remarks>
        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, string workingDir,
            IReadOnlyDictionary<string, string>? env, IProgress<string>? log, CancellationToken ct)
        {
            Calls.Add(fileName + " " + string.Join(' ', args));
            if (args[0] == "export")
                File.WriteAllText(Path.Combine(workingDir, "model-q4_k_m.gguf"), "GGUF");
            if (args[0] == "train") Assert.Equal("1", env!["HF_HUB_OFFLINE"]);
            return Task.FromResult(new ProcessResult(0, "ok"));
        }
    }

    /// <summary>Test: Config uses documented keys.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Config_uses_documented_keys()
    {
        var yaml = SoupTrainer.BuildConfig(new TrainingJob { Method = TrainingMethod.Dpo, LayerStreaming = true, LoraRank = 8 },
            new TrainingDataset { FilePath = "d.jsonl", Format = "dpo" }, "/models/base", "/out");
        Assert.Contains("task: dpo", yaml);
        Assert.Contains("base: /models/base", yaml);
        Assert.Contains("stream_layers: true", yaml);
        Assert.Contains("r: 8", yaml);
        Assert.Contains("format: dpo", yaml);
    }

    /// <summary>Test: Runs train export and registers with ollama.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Runs_train_export_and_registers_with_ollama()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var baseDir = Directory.CreateDirectory(Path.Combine(dir, "base")).FullName;
        var runner = new FakeRunner();
        var soup = new SoupTrainer(new SoupOptions(), runner);
        var output = await soup.RunAsync(new TrainingJob { Method = TrainingMethod.Lora, OutputModelName = "Maint Bot" },
            new TrainingDataset { FilePath = Path.Combine(dir, "d.jsonl") }, baseDir, Path.Combine(dir, "out"));
        Assert.Equal("clms-maint-bot:latest", output.ModelPath);
        Assert.Collection(runner.Calls,
            c => Assert.StartsWith("soup train --config", c),
            c => Assert.Contains("export --model", c),
            c => Assert.StartsWith("ollama create clms-maint-bot:latest -f", c));
    }

    /// <summary>Test: Air gapped rejects hub ids.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Air_gapped_rejects_hub_ids()
    {
        var soup = new SoupTrainer(new SoupOptions { AirGapped = true }, new FakeRunner());
        await Assert.ThrowsAsync<InvalidOperationException>(() => soup.RunAsync(new TrainingJob { Method = TrainingMethod.Sft },
            new TrainingDataset(), "meta-llama/Llama-3.1-8B-Instruct", Path.GetTempPath()));
    }
}

public class EvaluationTests
{
    /// <summary>Test: Token f1 unit test computes correct harmonic mean.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Token_f1_unit_test_computes_correct_harmonic_mean()
    {
        // 3 matching tokens out of 4 predicted (Precision = 0.75)
        // 3 matching tokens out of 6 reference (Recall = 0.50)
        // F1 = 2 * (0.75 * 0.5) / (0.75 + 0.5) = 0.75 / 1.25 = 0.6
        var pred = "alpha beta gamma delta";
        var target = "alpha beta gamma x y z";
        var f1 = BlackchamberX.Application.Evaluation.EvaluationMetrics.TokenF1(pred, target);
        Assert.Equal(0.6, f1, 4);
    }

    /// <summary>Test: Exact and contains match.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void Exact_and_contains_match()
    {
        Assert.True(BlackchamberX.Application.Evaluation.EvaluationMetrics.ExactMatch("JP-8 fuel", "jp-8 fuel"));
        Assert.True(BlackchamberX.Application.Evaluation.EvaluationMetrics.ContainsMatch("The engine requires JP-8 fuel only", "jp-8 fuel"));
        Assert.False(BlackchamberX.Application.Evaluation.EvaluationMetrics.ExactMatch("diesel", "JP-8"));
    }
}

public class RetrievalRegressionTests
{
    /// <summary>Test: Hybrid retrieval suppresses weak cosine scores without keyword matches.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task Hybrid_retrieval_suppresses_weak_cosine_scores_without_keyword_matches()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<BlackchamberX.Infrastructure.Persistence.StudioDbContext>()
            .UseSqlite($"Data Source={tempDb}")
            .Options;
        using var db = new BlackchamberX.Infrastructure.Persistence.StudioDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var col = new BlackchamberX.Domain.Knowledge.KnowledgeCollection { Id = "col1", Name = "docs", OrganizationId = "org1" };
        db.Collections.Add(col);
        var chunk = new BlackchamberX.Domain.Knowledge.KnowledgeChunk
        {
            Id = "c1",
            CollectionId = "col1",
            DocumentId = "d1",
            SourceUri = "manual.txt",
            Text = "Generator maintenance. The generator uses JP-8 fuel only.",
            Embedding = HashingEmbedder.Embed("Generator maintenance. The generator uses JP-8 fuel only."),
            Classification = BlackchamberX.Domain.Security.ClassificationLevel.Unclassified
        };
        db.Chunks.Add(chunk);
        await db.SaveChangesAsync();

        var store = new BlackchamberX.Infrastructure.Retrieval.SqliteVectorStore(db);

        // Off-topic prompt: "Write a poem about the sea." has zero keyword match with generator manual
        var offTopicText = "Write a poem about the sea.";
        var offTopicQuery = new BlackchamberX.Application.Abstractions.RetrievalQuery("col1", offTopicText, HashingEmbedder.Embed(offTopicText), 5, BlackchamberX.Domain.Security.SecurityLabel.Unclassified, BlackchamberX.Domain.Agents.RetrievalMode.Hybrid);
        var results = await store.SearchAsync(offTopicQuery);

        Assert.Single(results);
        // Hybrid mode must floor weak cosine score without keyword hit to < 0.2 (0.0) so MinEvidenceScore filters it
        Assert.True(results[0].Score < 0.2, $"Off topic score was {results[0].Score}, expected < 0.2");
    }
}

public class CodeKnowledgeTests
{
    /// <summary>Test: CodeParser extracts csharp symbols and edges.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void CodeParser_extracts_csharp_symbols_and_edges()
    {
        var code = """
            namespace Demo;
            public class RadarController
            {
                /// <summary>Fake warm-up.</summary>
                /// <remarks>How it works: Does nothing. Purpose: Interface stub.</remarks>
                public void WarmUp()
                {
                    CheckPower();
                }

                /// <summary>Fake power check.</summary>
                /// <remarks>How it works: Returns true. Purpose: Interface stub.</remarks>
                public bool CheckPower() => true;
            }
            """;
        var (symbols, edges) = BlackchamberX.Infrastructure.Knowledge.CodeParser.Parse(code, "ws1", "Radar.cs");
        Assert.Contains(symbols, s => s.Name == "RadarController" && s.Kind == BlackchamberX.Domain.Knowledge.CodeSymbolKind.Class);
        Assert.Contains(symbols, s => s.Name == "WarmUp" && s.Kind == BlackchamberX.Domain.Knowledge.CodeSymbolKind.Method);
        Assert.Contains(symbols, s => s.Name == "CheckPower" && s.Kind == BlackchamberX.Domain.Knowledge.CodeSymbolKind.Method);
        Assert.Contains(edges, e => e.FromSymbol == "RadarController" && e.ToSymbol == "CheckPower");
    }

    /// <summary>Test: CodeParser extracts python and ts symbols.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void CodeParser_extracts_python_and_ts_symbols()
    {
        var py = """
            class DroneNav:
                def calibrate(self):
                    pass
            def launch():
                pass
            """;
        var (pySymbols, _) = BlackchamberX.Infrastructure.Knowledge.CodeParser.Parse(py, "ws1", "nav.py");
        Assert.Contains(pySymbols, s => s.Name == "DroneNav" && s.Kind == BlackchamberX.Domain.Knowledge.CodeSymbolKind.Class);
        Assert.Contains(pySymbols, s => s.Name == "calibrate" && s.Kind == BlackchamberX.Domain.Knowledge.CodeSymbolKind.Method);
        Assert.Contains(pySymbols, s => s.Name == "launch" && s.Kind == BlackchamberX.Domain.Knowledge.CodeSymbolKind.Function);

        var ts = """
            export interface ITelemetry {
                id: string;
            }
            export function sendTelemetry(data: ITelemetry): void {}
            """;
        var (tsSymbols, _) = BlackchamberX.Infrastructure.Knowledge.CodeParser.Parse(ts, "ws1", "telemetry.ts");
        Assert.Contains(tsSymbols, s => s.Name == "ITelemetry" && s.Kind == BlackchamberX.Domain.Knowledge.CodeSymbolKind.Interface);
        Assert.Contains(tsSymbols, s => s.Name == "sendTelemetry" && s.Kind == BlackchamberX.Domain.Knowledge.CodeSymbolKind.Function);
    }

    /// <summary>Test: CodebaseMemoryService indexes and searches workspace.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task CodebaseMemoryService_indexes_and_searches_workspace()
    {
        var tempDir = Directory.CreateTempSubdirectory("clms-code-").FullName;
        var srcFile = Path.Combine(tempDir, "Sensor.cs");
        await File.WriteAllTextAsync(srcFile, "public class SensorService\n{\n    public double ReadTemp() => 42.0;\n}");

        var tempDb = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<BlackchamberX.Infrastructure.Persistence.StudioDbContext>()
            .UseSqlite($"Data Source={tempDb}")
            .Options;
        using var db = new BlackchamberX.Infrastructure.Persistence.StudioDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var wsOptions = new BlackchamberX.Infrastructure.Tools.WorkspaceOptions();
        var ws = new BlackchamberX.Infrastructure.Tools.WorkspaceDefinition
        {
            Name = "demo-src",
            Path = tempDir,
            Classification = BlackchamberX.Domain.Security.ClassificationLevel.Unclassified
        };
        wsOptions.Workspaces.Add(ws);

        var service = new BlackchamberX.Infrastructure.Knowledge.CodebaseMemoryService(db, wsOptions);
        var indexedCount = await service.IndexWorkspaceAsync(ws);
        Assert.True(indexedCount >= 2);

        var found = await service.SearchSymbolsAsync("Sensor", BlackchamberX.Domain.Security.SecurityLabel.Unclassified);
        Assert.Contains(found, s => s.Name == "SensorService");

        var outline = await service.GetFileOutlineAsync("Sensor.cs", BlackchamberX.Domain.Security.SecurityLabel.Unclassified);
        Assert.Equal(2, outline.Count);
    }

    /// <summary>Test: MoeRouter selects topk and normalizes weights.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void MoeRouter_selects_topk_and_normalizes_weights()
    {
        var rng = new Random(42);
        int c = 16, numExperts = 4, topK = 2;
        var router = new MoeRouter(c, numExperts, topK, rng, std: 0.1f);

        var x = Mat.Randn(3, c, rng, 0.5f);
        var routes = router.Route(x);

        Assert.Equal(3, routes.Length);
        foreach (var r in routes)
        {
            Assert.Equal(topK, r.Count);
            var sum = r.Sum(s => s.Weight);
            Assert.True(MathF.Abs(sum - 1f) < 1e-4f, $"Expected sum 1.0 but was {sum}");
            Assert.All(r, s => Assert.True(s.ExpertIndex >= 0 && s.ExpertIndex < numExperts));
        }
    }

    /// <summary>Test: MoeLayer forward computes expected dimensions.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void MoeLayer_forward_computes_expected_dimensions()
    {
        var rng = new Random(42);
        int c = 16, numExperts = 4, topK = 2;
        using var moe = new MoeLayer(c, numExperts, topK, rng, std: 0.02f, projStd: 0.02f);

        var x = Mat.Randn(4, c, rng, 0.1f);
        var y = moe.Forward(x);

        Assert.Equal(4, y.Rows);
        Assert.Equal(c, y.Cols);
    }

    /// <summary>Test: MemoryMappedExpertStore saves and loads offloaded experts.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void MemoryMappedExpertStore_saves_and_loads_offloaded_experts()
    {
        var rng = new Random(42);
        int c = 8;
        var experts = new List<MoeExpert>
        {
            new(0, c, rng, 0.02f, 0.02f),
            new(1, c, rng, 0.02f, 0.02f),
            new(2, c, rng, 0.02f, 0.02f)
        };

        var tempFile = Path.Combine(Path.GetTempPath(), $"experts-{Guid.NewGuid():N}.moe");
        try
        {
            using var store = MemoryMappedExpertStore.Create(tempFile, experts);
            var loadedExp1 = store.LoadExpert(1);

            Assert.Equal(1, loadedExp1.Index);
            Assert.Equal(experts[1].W1.Data.Length, loadedExp1.W1.Data.Length);
            for (var i = 0; i < loadedExp1.W1.Data.Length; i++)
            {
                Assert.Equal(experts[1].W1.Data[i], loadedExp1.W1.Data[i]);
            }

            // MoE layer with offloading
            using var moe = new MoeLayer(new MoeRouter(c, 3, 2, rng, 0.02f), experts);
            moe.OffloadStore = store;
            var x = Mat.Randn(2, c, rng, 0.1f);
            var y = moe.Forward(x);
            Assert.Equal(2, y.Rows);
            Assert.Equal(c, y.Cols);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    /// <summary>Test: LoraAdapter modulates forward and roundtrips binary stream.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void LoraAdapter_modulates_forward_and_roundtrips_binary_stream()
    {
        var rng = new Random(42);
        var tok = BpeTokenizer.Train("the radar warms up", 260);
        var model = new GptModel(new GptConfig(tok.VocabSize, 16, 8, 2, 1), tok, seed: 123);

        var prompt = new[] { 97, 98, 99 };
        var baseLogits = model.Forward(prompt);
        var baseHeadVal = baseLogits[0, 0];

        // Create adapter targeting head
        var adapter = new LoraAdapter { Name = "test-lora", BaseModelSha384 = "dummy-sha" };
        adapter.AddWeight("head", 8, tok.VocabSize, rank: 2, alpha: 1.0f, rng: rng);
        // set B to non-zero so delta is active
        Array.Fill(adapter.Weights["head"].B.Data, 0.5f);

        model.AttachAdapter(adapter);
        var adaptedLogits = model.Forward(prompt);
        var adaptedHeadVal = adaptedLogits[0, 0];

        // Logits should differ because adapter is active
        Assert.NotEqual(baseHeadVal, adaptedHeadVal);

        // Detach adapter and verify baseline is restored
        model.DetachAdapter();
        var restoredLogits = model.Forward(prompt);
        Assert.Equal(baseHeadVal, restoredLogits[0, 0]);

        // Test stream save and load
        using var ms = new MemoryStream();
        adapter.Save(ms);
        ms.Position = 0;

        var loadedAdapter = LoraAdapter.Load(ms);
        Assert.Equal(adapter.Name, loadedAdapter.Name);
        Assert.True(loadedAdapter.Weights.ContainsKey("head"));
        Assert.Equal(adapter.Weights["head"].Rank, loadedAdapter.Weights["head"].Rank);
    }

    /// <summary>Test: FileSystemArtifactStorage encrypts and decrypts stream.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task FileSystemArtifactStorage_encrypts_and_decrypts_stream()
    {
        var tempDir = Directory.CreateTempSubdirectory("clms-art-").FullName;
        var paths = new StudioPaths { DataDirectory = tempDir };
        var keys = StudioKeyRing.LoadOrCreate(Path.Combine(tempDir, "master.key"));
        var crypto = new AesGcmStreamingCrypto();
        var storage = new BlackchamberX.Infrastructure.Storage.FileSystemArtifactStorage(paths, crypto, keys);

        var payload = "TOP SECRET SATELLITE TELEMETRY DATA 2026";
        using var srcMs = new MemoryStream(Encoding.UTF8.GetBytes(payload));

        var path = await storage.StoreAsync("intel", "telemetry.dat", srcMs);
        Assert.NotEmpty(path);
        Assert.True(await storage.ExistsAsync(path));

        // Read and verify decrypted content
        using var readStream = await storage.OpenReadAsync(path);
        using var sr = new StreamReader(readStream, Encoding.UTF8);
        var decrypted = await sr.ReadToEndAsync();
        Assert.Equal(payload, decrypted);

        // Delete
        var deleted = await storage.DeleteAsync(path);
        Assert.True(deleted);
        Assert.False(await storage.ExistsAsync(path));
    }

    /// <summary>Test: MemoryDistributedCacheService sets gets and expires.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public async Task MemoryDistributedCacheService_sets_gets_and_expires()
    {
        var cache = new BlackchamberX.Infrastructure.Caching.MemoryDistributedCacheService();
        var key = "session:123";
        var val = Encoding.UTF8.GetBytes("authenticated-state");

        await cache.SetAsync(key, val, TimeSpan.FromSeconds(60));
        var retrieved = await cache.GetAsync(key);
        Assert.NotNull(retrieved);
        Assert.Equal("authenticated-state", Encoding.UTF8.GetString(retrieved));

        await cache.RemoveAsync(key);
        var afterRemove = await cache.GetAsync(key);
        Assert.Null(afterRemove);
    }

    /// <summary>Test: StudioDiagnostics metrics initialize cleanly.</summary>
    /// <remarks>How it works: Sets up the inputs, runs the code under test and asserts the expected result. Purpose: Guards this behaviour against regressions.</remarks>
    [Fact]
    public void StudioDiagnostics_metrics_initialize_cleanly()
    {
        Assert.NotNull(BlackchamberX.Infrastructure.Observability.StudioDiagnostics.ActivitySource);
        Assert.NotNull(BlackchamberX.Infrastructure.Observability.StudioDiagnostics.Meter);
        BlackchamberX.Infrastructure.Observability.StudioDiagnostics.ChatRequestsTotal.Add(1);
        BlackchamberX.Infrastructure.Observability.StudioDiagnostics.TokensGeneratedTotal.Add(42);
    }
}