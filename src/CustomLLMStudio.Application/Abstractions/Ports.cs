using CustomLLMStudio.Domain.Knowledge;
using CustomLLMStudio.Domain.Memory;
using CustomLLMStudio.Domain.Models;
using CustomLLMStudio.Domain.Security;
using CustomLLMStudio.Domain.Training;

namespace CustomLLMStudio.Application.Abstractions;

public sealed record ChatTurn(string Role, string Content);

public sealed record GenerationRequest(
    string ModelRef,
    IReadOnlyList<ChatTurn> Messages,
    int MaxOutputTokens,
    double Temperature,
    int? Seed = null);

/// <summary>A local model runtime (built-in native transformer, Ollama, or any compatible backend).</summary>
public interface IModelRuntime
{
    string Name { get; }
    Task<bool> IsAvailableAsync(CancellationToken ct = default);
    IAsyncEnumerable<string> GenerateAsync(GenerationRequest request, CancellationToken ct = default);
}

/// <summary>Resolves the runtime that can execute a given model version.</summary>
public interface IRuntimeRouter
{
    IModelRuntime Resolve(ModelVersion model);
    IReadOnlyList<IModelRuntime> All { get; }
}

/// <summary>Turns text into vectors for retrieval and memory recall.</summary>
public interface IEmbeddingProvider
{
    string Name { get; }
    Task<float[]> EmbedAsync(string text, CancellationToken ct = default);
}

/// <summary>Validates a model file before it can be registered/loaded.</summary>
public interface IModelValidator
{
    Task<ModelVersion> ValidateAsync(string filePath, string organizationId, CancellationToken ct = default);
}

public sealed record RetrievalQuery(
    string CollectionId,
    string Text,
    float[] Embedding,
    int TopK,
    SecurityLabel MaxLabel,
    Domain.Agents.RetrievalMode Mode = Domain.Agents.RetrievalMode.Hybrid);

/// <summary>Vector + keyword store for RAG knowledge chunks. Search never returns chunks above <c>MaxLabel</c>.</summary>
public interface IVectorStore
{
    Task UpsertAsync(IEnumerable<KnowledgeChunk> chunks, CancellationToken ct = default);
    Task<IReadOnlyList<RetrievedChunk>> SearchAsync(RetrievalQuery query, CancellationToken ct = default);
    Task DeleteDocumentAsync(string documentId, CancellationToken ct = default);
}

/// <summary>Usage accounting and request log (one record per governed model call).</summary>
public interface IInferenceLog
{
    Task RecordAsync(Domain.Operations.InferenceRecord record, CancellationToken ct = default);
}

/// <summary>Durable per-agent, per-account memory. Search never returns records above <c>maxLabel</c>.</summary>
public interface IMemoryStore
{
    Task AddAsync(MemoryRecord record, CancellationToken ct = default);
    Task UpdateAsync(string id, string content, float[] embedding, CancellationToken ct = default);
    Task DeleteAsync(string id, CancellationToken ct = default);
    Task<IReadOnlyList<RecalledMemory>> SearchAsync(
        string agentId, string? accountId, float[] queryEmbedding, int topK, SecurityLabel maxLabel,
        CancellationToken ct = default);
}

/// <summary>Chunk + embed documents into a collection.</summary>
public interface IIngestionPipeline
{
    Task<Document> IngestAsync(IngestionRequest request, CancellationToken ct = default);
}

public sealed record IngestionRequest(
    string CollectionId,
    string OrganizationId,
    string SourceUri,
    string Text,
    SecurityLabel Label,
    int KnowledgeVersion = 1);

public sealed record TrainingOutput(string ModelPath, string Runtime, ModelFormat Format, double? FinalLoss, string Summary);

/// <summary>A backend that produces model weights: the native C# trainer or the Soup sidecar.</summary>
public interface ITrainingBackend
{
    string Name { get; }
    bool Supports(TrainingMethod method);
    Task<bool> IsAvailableAsync(CancellationToken ct = default);
    Task<TrainingOutput> RunAsync(TrainingJob job, TrainingDataset dataset, string? baseModelRef, string outputDir,
        IProgress<string>? log = null, CancellationToken ct = default);
}

/// <summary>Streaming authenticated encryption for artifacts at rest.</summary>
public interface ICryptoProvider
{
    Task EncryptAsync(Stream plaintext, Stream ciphertext, ReadOnlyMemory<byte> key, CancellationToken ct = default);
    Task DecryptAsync(Stream ciphertext, Stream plaintext, ReadOnlyMemory<byte> key, CancellationToken ct = default);
}

/// <summary>Protects small secrets (connection strings) with the install's master key.</summary>
public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedValue);
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string encoded);
}

public interface IAuditSink
{
    Task WriteAsync(string category, string action, string outcome, string? detail = null,
        string? accountId = null, string? agentId = null, string? organizationId = null, CancellationToken ct = default);
}

/// <summary>Outbound network policy. In air-gapped mode only loopback (local runtimes) is reachable.</summary>
public interface IEgressPolicy
{
    bool IsAllowed(Uri destination);
}
