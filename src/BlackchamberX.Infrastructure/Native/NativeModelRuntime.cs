using System.Runtime.CompilerServices;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Models;

namespace BlackchamberX.Infrastructure.Native;

/// <summary>Serves models trained from scratch by the Studio. Fully in-process; no network at all.</summary>
public sealed class NativeModelRuntime : IModelRuntime
{
    private readonly NativeModelStore _store;

    /// <summary>Creates the native model runtime.</summary>
    /// <remarks>How it works: Stores its dependencies (store). Purpose: Created by dependency injection or by its owner.</remarks>
    public NativeModelRuntime(NativeModelStore store) => _store = store;

    public string Name => RuntimeNames.Native;

    /// <summary>Reports the in-house runtime as available.</summary>
    /// <remarks>How it works: Always true: it is pure .NET. Purpose: Runtime health.</remarks>
    public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(true);

    /// <summary>Generates text with an in-house model.</summary>
    /// <remarks>How it works: Loads the encrypted model and streams sampled tokens. Purpose: Agents built on scratch-trained models.</remarks>
    public async IAsyncEnumerable<string> GenerateAsync(GenerationRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var model = await _store.LoadAsync(request.ModelRef, ct);
        var prompt = GptModel.PromptFromMessages(request.Messages);
        // sampling is CPU-bound: run it off the request thread
        var pieces = await Task.Run(() => model.Generate(prompt, request.MaxOutputTokens, request.Temperature, 40, request.Seed, ct).ToList(), ct);
        foreach (var piece in pieces)
            yield return piece;
    }
}
