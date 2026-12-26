using System.Diagnostics;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Models;
using BlackchamberX.Domain.Training;
using BlackchamberX.Infrastructure.Native;

namespace BlackchamberX.Infrastructure.Training;

/// <summary>
/// Trains a brand-new GPT from random weights on ONE approved dataset — tokenizer included — so
/// the resulting bot has never seen any other data. Runs on CPU in pure .NET; sized for focused,
/// task-specific bots (thousands to a few million parameters), not general-purpose LLMs.
/// </summary>
public sealed class NativeTrainer : ITrainingBackend
{
    private readonly NativeModelStore _store;

    /// <summary>Creates the native trainer.</summary>
    /// <remarks>How it works: Stores its dependencies (store). Purpose: Created by dependency injection or by its owner.</remarks>
    public NativeTrainer(NativeModelStore store) => _store = store;

    public string Name => "native";

    /// <summary>Says which methods this trainer handles.</summary>
    /// <remarks>How it works: Training from scratch only. Purpose: Trainer selection.</remarks>
    public bool Supports(TrainingMethod method) => method == TrainingMethod.Scratch;

    /// <summary>Reports the trainer as available.</summary>
    /// <remarks>How it works: Always true: pure .NET. Purpose: Trainer selection.</remarks>
    public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(true);

    /// <summary>Starts training on a worker thread.</summary>
    /// <remarks>How it works: Wraps TrainAsync in Task.Run. Purpose: Training never blocks the caller.</remarks>
    public Task<TrainingOutput> RunAsync(TrainingJob job, TrainingDataset dataset, string? baseModelRef, string outputDir,
        IProgress<string>? log = null, CancellationToken ct = default)
        => Task.Run(() => TrainAsync(job, dataset, outputDir, log, ct), ct);

    /// <summary>Trains a new GPT from random weights on one dataset.</summary>
    /// <remarks>How it works: Trains a tokenizer, builds the model, runs AdamW steps, adds canary checks and saves it encrypted. Purpose: A model that knows only the approved data.</remarks>
    private async Task<TrainingOutput> TrainAsync(TrainingJob job, TrainingDataset dataset, string outputDir,
        IProgress<string>? log, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var records = DatasetReader.ReadRecords(dataset.FilePath);
        if (records.Count == 0) throw new InvalidDataException("dataset has no records");
        log?.Report($"records={records.Count}");

        // 1) tokenizer trained on this dataset only
        var corpus = string.Join("\n", records);
        var tokenizer = BpeTokenizer.Train(corpus, Math.Clamp(job.VocabSize, 300, 4096));
        log?.Report($"tokenizer vocab={tokenizer.VocabSize} merges={tokenizer.Merges.Count}");

        // 2) token stream with end-of-text between records; remember record starts for aligned sampling
        var stream = new List<int>();
        var starts = new List<int>();
        foreach (var r in records)
        {
            starts.Add(stream.Count);
            stream.AddRange(tokenizer.Encode(r));
            stream.Add(BpeTokenizer.EndOfText);
        }
        if (stream.Count < 4) throw new InvalidDataException("dataset too small to train on");

        var ctx = Math.Clamp(job.ContextLength, 16, 512);
        var heads = Math.Clamp(job.Heads, 1, 16);
        var dim = Math.Max(heads * 4, job.EmbeddingDim / heads * heads);
        var config = new GptConfig(tokenizer.VocabSize, ctx, dim, heads, Math.Clamp(job.Layers, 1, 12));
        var model = new GptModel(config, tokenizer, new NativeModelMetadata
        {
            Name = job.OutputModelName,
            DatasetSha384 = dataset.ContentSha384,
            Classification = dataset.Classification.ToString(),
            Compartments = dataset.Compartments.ToList()
        }, job.Seed);
        log?.Report($"model params={model.ParameterCount:N0} layers={config.Layers} dim={config.EmbeddingDim} heads={config.Heads} ctx={config.ContextLength}");

        // 3) optimisation: AdamW, linear warmup then cosine decay, gradient accumulation
        var rng = new Random(job.Seed);
        var steps = Math.Clamp(job.Steps, 1, 200_000);
        const int accumulate = 4;
        var baseLr = (float)(job.LearningRate > 0 ? job.LearningRate : 3e-3);
        var opt = new AdamW(model.Parameters, baseLr);
        var warmup = Math.Max(1, steps / 20);
        var recent = new Queue<double>();

        for (var step = 1; step <= steps; step++)
        {
            ct.ThrowIfCancellationRequested();
            opt.LearningRate = step <= warmup
                ? baseLr * step / warmup
                : baseLr * (0.1f + 0.9f * 0.5f * (1 + MathF.Cos(MathF.PI * (step - warmup) / Math.Max(1, steps - warmup))));

            double lossSum = 0;
            for (var micro = 0; micro < accumulate; micro++)
            {
                var start = rng.NextDouble() < 0.6
                    ? starts[rng.Next(starts.Count)]
                    : rng.Next(Math.Max(1, stream.Count - 1));
                var len = Math.Min(ctx + 1, stream.Count - start);
                if (len < 2) { start = 0; len = Math.Min(ctx + 1, stream.Count); }
                var input = stream.GetRange(start, len - 1).ToArray();
                var target = stream.GetRange(start + 1, len - 1).ToArray();
                var loss = Ops.CrossEntropy(model.Forward(input), target);
                loss.Backward();
                lossSum += loss.Data[0];
            }
            opt.Step(1f / accumulate);

            var avg = lossSum / accumulate;
            recent.Enqueue(avg);
            if (recent.Count > 20) recent.Dequeue();
            if (step == 1 || step % Math.Max(1, steps / 20) == 0 || step == steps)
                log?.Report($"step {step}/{steps} loss={avg:F4} lr={opt.LearningRate:E2}");
        }

        var finalLoss = recent.Average();
        model.Metadata.Steps = steps;
        model.Metadata.FinalLoss = finalLoss;
        var path = await _store.SaveAsync(model, Path.Combine(outputDir, Sanitize(job.OutputModelName)), ct);
        log?.Report($"saved {path} (encrypted) in {sw.Elapsed.TotalSeconds:F1}s");
        return new TrainingOutput(path, RuntimeNames.Native, ModelFormat.NativeGpt, finalLoss,
            $"scratch GPT {model.ParameterCount:N0} params, final loss {finalLoss:F4}");
    }

    /// <summary>Makes a safe file name.</summary>
    /// <remarks>How it works: Keeps letters, digits, - and _. Purpose: Output file names.</remarks>
    private static string Sanitize(string name)
    {
        var s = new string(name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray()).Trim('-');
        return string.IsNullOrEmpty(s) ? "model" : s;
    }
}
