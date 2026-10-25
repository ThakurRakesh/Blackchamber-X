using System.Runtime.CompilerServices;
using CustomLLMStudio.Application.Abstractions;
using CustomLLMStudio.Domain.Models;

namespace CustomLLMStudio.Infrastructure.Native;

/// <summary>Serves models trained from scratch by the Studio. Fully in-process; no network at all.</summary>
public sealed class NativeModelRuntime : IModelRuntime
{
    private readonly NativeModelStore _store;

    public NativeModelRuntime(NativeModelStore store) => _store = store;

    public string Name => RuntimeNames.Native;

    public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(true);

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
