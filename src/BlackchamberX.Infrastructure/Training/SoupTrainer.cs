using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Models;
using BlackchamberX.Domain.Training;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace BlackchamberX.Infrastructure.Training;

public sealed class SoupOptions
{
    /// <summary>Path to the soup CLI (pip install "soup-cli[train]").</summary>
    public string SoupExecutable { get; set; } = "soup";
    public string OllamaExecutable { get; set; } = "ollama";
    /// <summary>GGUF quantization for export (llama.cpp naming).</summary>
    public string ExportQuant { get; set; } = "q4_k_m";
    /// <summary>When true, Hugging Face hub access is disabled; the base model must be a local directory.</summary>
    public bool AirGapped { get; set; } = true;
    /// <summary>Register the exported GGUF with the local Ollama server so agents can use it.</summary>
    public bool RegisterWithOllama { get; set; } = true;
}

/// <summary>
/// Fine-tuning sidecar for Soup (github.com/MakazhanAlpamys/Soup, Apache-2.0): writes a soup.yaml,
/// runs <c>soup train</c>, exports the result to GGUF with <c>soup export</c>, and registers it with
/// Ollama via a Modelfile. The Studio keeps ownership of datasets, approval, versioning and audit;
/// Soup only produces weights. Layer streaming (<c>stream_layers</c>) keeps only one frozen decoder
/// layer on the GPU at a time, which is what lets 7-8B models fine-tune on 4 GB cards.
/// </summary>
public sealed class SoupTrainer : ITrainingBackend
{
    private readonly SoupOptions _options;
    private readonly IProcessRunner _runner;

    /// <summary>Creates the soup trainer.</summary>
    /// <remarks>How it works: Stores its dependencies (options, runner). Purpose: Created by dependency injection or by its owner.</remarks>
    public SoupTrainer(SoupOptions options, IProcessRunner runner)
    {
        _options = options;
        _runner = runner;
    }

    public string Name => "soup";

    /// <summary>Says which methods this trainer handles.</summary>
    /// <remarks>How it works: Fine-tuning methods (not scratch). Purpose: Trainer selection.</remarks>
    public bool Supports(TrainingMethod method) => method != TrainingMethod.Scratch;

    /// <summary>Checks the Soup trainer is installed.</summary>
    /// <remarks>How it works: Runs soup --version. Purpose: Optional fine-tuning.</remarks>
    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        var r = await _runner.RunAsync(_options.SoupExecutable, new[] { "--version" }, Directory.GetCurrentDirectory(), null, null, ct);
        return r.ExitCode == 0;
    }

    /// <summary>Soup task name for a Studio training method. LoRA is SFT with an adapter (Soup's default for sft).</summary>
    public static string TaskName(TrainingMethod method) => method switch
    {
        TrainingMethod.Sft or TrainingMethod.Lora => "sft",
        TrainingMethod.Dpo => "dpo",
        TrainingMethod.Orpo => "orpo",
        TrainingMethod.Simpo => "simpo",
        TrainingMethod.Kto => "kto",
        TrainingMethod.Grpo => "grpo",
        TrainingMethod.Ppo => "ppo",
        TrainingMethod.Ipo => "ipo",
        TrainingMethod.Pretrain => "pretrain",
        _ => throw new NotSupportedException($"Soup does not handle {method}")
    };

    /// <summary>Builds the soup.yaml using only documented keys (Soup ≥0.75 rejects unknown keys).</summary>
    public static string BuildConfig(TrainingJob job, TrainingDataset dataset, string baseModel, string outputDir)
    {
        var training = new Dictionary<string, object>
        {
            ["epochs"] = Math.Max(1, job.Epochs),
            ["lr"] = job.LearningRate,
            ["batch_size"] = "auto",
            ["lora"] = new Dictionary<string, object> { ["r"] = job.LoraRank, ["alpha"] = job.LoraRank * 2 },
            ["quantization"] = job.Quantization
        };
        if (job.LayerStreaming) training["stream_layers"] = true;

        var config = new Dictionary<string, object>
        {
            ["base"] = baseModel,
            ["task"] = TaskName(job.Method),
            ["data"] = new Dictionary<string, object>
            {
                ["train"] = Path.GetFullPath(dataset.FilePath),
                ["format"] = dataset.Format is "text" ? "auto" : dataset.Format,
                ["val_split"] = 0.1
            },
            ["training"] = training,
            ["output"] = outputDir
        };

        return new SerializerBuilder()
            .WithNamingConvention(NullNamingConvention.Instance)
            .Build()
            .Serialize(config);
    }

    /// <summary>Fine-tunes a base model with Soup.</summary>
    /// <remarks>How it works: Writes a config, runs the trainer and imports the result. Purpose: Optional LoRA/QLoRA fine-tuning.</remarks>
    public async Task<TrainingOutput> RunAsync(TrainingJob job, TrainingDataset dataset, string? baseModelRef, string outputDir,
        IProgress<string>? log = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(baseModelRef))
            throw new InvalidOperationException("Soup fine-tuning needs a base model (local HF directory when air-gapped).");
        if (_options.AirGapped && !Directory.Exists(baseModelRef))
            throw new InvalidOperationException("Air-gapped mode: the base model must be a local directory, not a hub id.");

        Directory.CreateDirectory(outputDir);
        var trainOut = Path.Combine(outputDir, "soup-output");
        var configPath = Path.Combine(outputDir, "soup.yaml");
        await File.WriteAllTextAsync(configPath, BuildConfig(job, dataset, baseModelRef, trainOut), ct);
        log?.Report($"wrote {configPath}");

        var env = new Dictionary<string, string>();
        if (_options.AirGapped)
        {
            env["HF_HUB_OFFLINE"] = "1";
            env["TRANSFORMERS_OFFLINE"] = "1";
            env["HF_DATASETS_OFFLINE"] = "1";
            env["WANDB_MODE"] = "disabled";
        }

        var train = await _runner.RunAsync(_options.SoupExecutable, new[] { "train", "--config", configPath }, outputDir, env, log, ct);
        if (train.ExitCode != 0) throw new InvalidOperationException($"soup train failed ({train.ExitCode}):\n{train.LastLines}");

        var export = await _runner.RunAsync(_options.SoupExecutable,
            new[] { "export", "--model", trainOut, "--format", "gguf", "--quant", _options.ExportQuant }, outputDir, env, log, ct);
        if (export.ExitCode != 0) throw new InvalidOperationException($"soup export failed ({export.ExitCode}):\n{export.LastLines}");

        var gguf = Directory.EnumerateFiles(outputDir, "*.gguf", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            ?? throw new InvalidOperationException("soup export finished but no .gguf file was found");
        log?.Report($"exported {gguf}");

        var modelRef = gguf;
        var runtime = RuntimeNames.Ollama;
        if (_options.RegisterWithOllama)
        {
            var tag = OllamaTag(job.OutputModelName);
            var modelfile = Path.Combine(outputDir, "Modelfile");
            await File.WriteAllTextAsync(modelfile, $"FROM {gguf}\nPARAMETER temperature 0.2\n", ct);
            var create = await _runner.RunAsync(_options.OllamaExecutable, new[] { "create", tag, "-f", modelfile }, outputDir, null, log, ct);
            if (create.ExitCode != 0) throw new InvalidOperationException($"ollama create failed ({create.ExitCode}):\n{create.LastLines}");
            modelRef = tag;
        }

        return new TrainingOutput(modelRef, runtime, ModelFormat.Gguf, null,
            $"soup {TaskName(job.Method)} on {baseModelRef} → {modelRef}");
    }

    /// <summary>Makes a valid Ollama tag.</summary>
    /// <remarks>How it works: Lower-case, safe characters. Purpose: Exported model names.</remarks>
    public static string OllamaTag(string name)
    {
        var s = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-').ToArray()).Trim('-');
        return $"clms-{(string.IsNullOrEmpty(s) ? "model" : s)}:latest";
    }
}
