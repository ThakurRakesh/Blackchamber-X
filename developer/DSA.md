# Data Structures and Algorithms: Blackchamber-X

This file uses code from branch `feature/full-studio` of this repository.
The generator scanned the code and found the examples below. Each example shows where, when, why, how, a test, the impact, and the pros and cons.
All text uses ASD-STE100 Simplified Technical English.

Code files scanned: 108. Languages: .cs (97), .xaml (11).

## Summary

| Item | Found | Main file |
|------|-------|-----------|
| List<T> (dynamic array) | 146 | `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` |
| Dictionary<TKey,TValue> (hash map) | 33 | `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` |
| HashSet<T> (unique set) | 11 | `src/CustomLLMStudio.Application/Guardrails/Grounding.cs` |
| Queue<T> (first in, first out) | 2 | `src/CustomLLMStudio.Infrastructure/Training/NativeTrainer.cs` |
| Stack<T> (last in, first out) | 2 | `src/CustomLLMStudio.Infrastructure/Native/Autograd.cs` |
| Concurrent collections / Channel<T> | 4 | `src/CustomLLMStudio.Infrastructure/Caching/DistributedCacheService.cs` |
| Array (fixed size) | 39 | `src/CustomLLMStudio.Api/Endpoints/DocumentText.cs` |
| Span<T> / Memory<T> / stackalloc | 14 | `src/CustomLLMStudio.Infrastructure/Inspection/ArtifactInspector.cs` |
| StringBuilder | 12 | `src/CustomLLMStudio.Application/Chat/AgentChatService.cs` |
| Sorting (Sort / OrderBy) | 29 | `src/CustomLLMStudio.Api/Endpoints/McpEndpoints.cs` |
| LINQ queries | 226 | `src/CustomLLMStudio.Api/Endpoints/Auth.cs` |
| Cache (memoization) | 3 | `src/CustomLLMStudio.Infrastructure/Caching/DistributedCacheService.cs` |
| Hashing (SHA-256 etc.) | 15 | `src/CustomLLMStudio.Application/Memory/MemoryManager.cs` |
| Random / shuffle | 31 | `src/CustomLLMStudio.Cli/Program.cs` |

## Found in this repository

### List<T> (dynamic array)

Found **146** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | 127 | `CompatEndpoints` | `stream` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | 46 | `StudioEndpoints` | `MapStudioEndpoints` |
| `src/CustomLLMStudio.Application/Chat/AgentChatService.cs` | 181 | `AgentChatService` | `Refuse` |

**Example from this repo**

```csharp
app.MapPost("/api/embed", async (HttpContext ctx, IEmbeddingProvider embedder, JsonObject body) =>
{
    _ = ctx.Principal();
    var inputs = body["input"] is JsonArray arr ? arr.Select(x => (string?)x ?? "").ToList() : new List<string> { (string?)body["input"] ?? "" };
    var vectors = new List<float[]>();
    foreach (var i in inputs) vectors.Add(await embedder.EmbedAsync(i, ctx.RequestAborted));
    return Results.Json(new { model = (string?)body["model"] ?? embedder.Name, embeddings = vectors });
});
```

**When:** Use it for an ordered list that you read by index or loop over.

**Why:** Add at the end is O(1). Read by index is O(1).

**How:**

1. Set the capacity if you know the count: `new List<T>(count)`.
2. Use `Add` to append.
3. Do not call `Contains` or `Remove` in a loop on large lists.

**Use case in this repo:** `CompatEndpoints.stream` in `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` uses this. The list keeps items in order for display or processing.

**Test example**

```csharp
[Fact]
public void stream_AddItems_KeepsOrder()
{
    // Arrange: create CompatEndpoints with test data. Adapt the arguments.
    var sut = new CompatEndpoints(/* test dependencies */);

    // Act
    var result = sut.stream(/* input */);

    // Assert: the items come back in the same order.
    Assert.NotNull(result);
}
```

**Impact:** Find is O(n). A `Contains` call inside a loop gives O(n²).

| Pros | Cons |
|------|------|
| Simple and fast for index access | Slow search by value |
| Low memory overhead | Insert or remove in the middle is O(n) |

### Dictionary<TKey,TValue> (hash map)

Found **33** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | 303 | `CompatEndpoints` | `OllamaFinal` |
| `src/CustomLLMStudio.Application/Chat/AgentChatService.cs` | 117 | `AgentChatService` | `AgentChatService` |
| `src/CustomLLMStudio.Application/Evaluation/EvaluationMetrics.cs` | 52 | `EvaluationMetrics` | `TokenF1` |

**Example from this repo**

```csharp
    await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
}

private static Dictionary<string, object?> OllamaFinal(string model, ChatResult r, object? message)
{
    var d = new Dictionary<string, object?>
    {
        ["model"] = model,
```

**When:** Use it when you find items by a key many times.

**Why:** Find, add, and remove by key are O(1) on average.

**How:**

1. Select a key type with a good hash (string, int, Guid).
2. Use `TryGetValue`. Do not call `ContainsKey` and then the indexer.
3. Set the capacity for large data.

**Use case in this repo:** `CompatEndpoints.OllamaFinal` in `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` uses this. The class finds a value by its key without a loop.

**Test example**

```csharp
[Fact]
public void OllamaFinal_KnownKey_ReturnsValue()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = CompatEndpoints.OllamaFinal(/* input */);

    // Assert: a known key returns its value and an unknown key returns null/false.
    Assert.NotNull(result);
}
```

**Impact:** Changes an O(n) search to O(1). Uses more memory than a list.

| Pros | Cons |
|------|------|
| O(1) lookup | No order |
| Clear key-based code | Not thread-safe |

### HashSet<T> (unique set)

Found **11** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Application/Guardrails/Grounding.cs` | 6 | `Grounding` | `Run` |
| `src/CustomLLMStudio.Application/Retrieval/Ranking.cs` | 55 | `Bm25` | `Stem` |
| `src/CustomLLMStudio.Infrastructure/Inspection/ArtifactInspector.cs` | 227 | `ArtifactInspector` | `InspectPe` |

**Example from this repo**

```csharp
/// <summary>Cheap lexical groundedness score: share of the answer's content words that appear in the evidence.</summary>
public static class Grounding
{
    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","a","an","and","or","of","to","in","on","for","is","are","was","were","be","it","this","that",
        "with","as","by","at","from","i","you","we","they","not","no","yes","can","will","do","does","have","has"
    };
```

**When:** Use it to keep unique values or to check 'is this value present?' fast.

**Why:** Contains is O(1).

**How:**

1. Add items with `Add`. It returns false for a duplicate.
2. Use `Contains` for checks.
3. Use `UnionWith`/`IntersectWith` for set math.

**Use case in this repo:** `Grounding.Run` in `src/CustomLLMStudio.Application/Guardrails/Grounding.cs` uses this. The class removes duplicates or checks membership fast.

**Test example**

```csharp
[Fact]
public void Run_DuplicateValue_IsIgnored()
{
    // Arrange: create Grounding with test data. Adapt the arguments.
    var sut = new Grounding(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: a duplicate is not added twice.
    Assert.NotNull(result);
}
```

**Impact:** Removes O(n) `List.Contains` calls.

| Pros | Cons |
|------|------|
| O(1) membership | No order |
| Stops duplicates | No index access |

### Queue<T> (first in, first out)

Found **2** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Infrastructure/Training/NativeTrainer.cs` | 74 | `NativeTrainer` | `baseLr` |
| `src/CustomLLMStudio.Infrastructure/Training/ProcessRunner.cs` | 30 | `ProcessRunner` | `RunAsync` |

**Example from this repo**

```csharp
var baseLr = (float)(job.LearningRate > 0 ? job.LearningRate : 3e-3);
var opt = new AdamW(model.Parameters, baseLr);
var warmup = Math.Max(1, steps / 20);
var recent = new Queue<double>();

for (var step = 1; step <= steps; step++)
{
    ct.ThrowIfCancellationRequested();
```

**When:** Use it to process items in arrival order, or for breadth-first search.

**Why:** Enqueue and Dequeue are O(1).

**How:**

1. Call `Enqueue` to add.
2. Call `TryDequeue` to remove.
3. Use `ConcurrentQueue<T>` or `Channel<T>` for many threads.

**Use case in this repo:** `NativeTrainer.baseLr` in `src/CustomLLMStudio.Infrastructure/Training/NativeTrainer.cs` uses this. Work items wait in arrival order.

**Test example**

```csharp
[Fact]
public void baseLr_Dequeue_ReturnsFirstAdded()
{
    // Arrange: create NativeTrainer with test data. Adapt the arguments.
    var sut = new NativeTrainer(/* test dependencies */);

    // Act
    var result = sut.baseLr(/* input */);

    // Assert: the first item added is the first item out.
    Assert.NotNull(result);
}
```

**Impact:** Keeps order with O(1) cost.

| Pros | Cons |
|------|------|
| O(1) add and remove | No random access |
| Simple order | Not thread-safe |

### Stack<T> (last in, first out)

Found **2** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Infrastructure/Native/Autograd.cs` | 47 | `Mat` | `Backward` |
| `src/CustomLLMStudio.UI/MainWindow.xaml.cs` | 9 | `MainWindow` | `Run` |

**Example from this repo**

```csharp
if (Rows * Cols != 1) throw new InvalidOperationException("Backward must start from a scalar.");
var order = new List<Mat>();
var seen = new HashSet<Mat>(ReferenceEqualityComparer.Instance);
var stack = new Stack<(Mat node, bool expanded)>();
stack.Push((this, false));
while (stack.Count > 0)
{
    var (node, expanded) = stack.Pop();
```

**When:** Use it for undo, back navigation, or depth-first search.

**Why:** Push and Pop are O(1).

**How:**

1. Call `Push` to add.
2. Call `TryPop` to remove.
3. Check `Count` before `Peek`.

**Use case in this repo:** `Mat.Backward` in `src/CustomLLMStudio.Infrastructure/Native/Autograd.cs` uses this. The class keeps a history so the last step can be undone.

**Test example**

```csharp
[Fact]
public void Backward_Pop_ReturnsLastPushed()
{
    // Arrange: create Mat with test data. Adapt the arguments.
    var sut = new Mat(/* test dependencies */);

    // Act
    var result = sut.Backward(/* input */);

    // Assert: the last item pushed is the first item out.
    Assert.NotNull(result);
}
```

**Impact:** O(1) undo/back.

| Pros | Cons |
|------|------|
| O(1) operations | Only the top item is available |
| Natural for undo |  |

### Concurrent collections / Channel<T>

Found **4** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Infrastructure/Caching/DistributedCacheService.cs` | 25 | `CacheEntry` | `Run` |
| `src/CustomLLMStudio.Infrastructure/Native/NativeModelStore.cs` | 19 | `NativeModelStore` | `Run` |
| `src/CustomLLMStudio.Infrastructure/Services/ChatGateway.cs` | 14 | `RateLimiter` | `Run` |

**Example from this repo**

```csharp
public sealed class MemoryDistributedCacheService : IDistributedCacheService
{
    private sealed record CacheEntry(byte[] Data, DateTime? ExpiresUtc);
    private readonly ConcurrentDictionary<string, CacheEntry> _store = new(StringComparer.Ordinal);

    public Task<byte[]?> GetAsync(string key, CancellationToken ct = default)
    {
        if (_store.TryGetValue(key, out var entry))
```

**When:** Use them when many threads read and write the same collection.

**Why:** They are thread-safe without your own locks.

**How:**

1. Use `ConcurrentDictionary.GetOrAdd` for caches.
2. Use `Channel<T>` for producer/consumer work.
3. Do not wrap them in `lock`.

**Use case in this repo:** `CacheEntry.Run` in `src/CustomLLMStudio.Infrastructure/Caching/DistributedCacheService.cs` uses this. Background tasks share data safely.

**Test example**

```csharp
[Fact]
public void Run_ParallelAdds_AllStored()
{
    // Arrange: create CacheEntry with test data. Adapt the arguments.
    var sut = new CacheEntry(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: all items added from many tasks are stored.
    Assert.NotNull(result);
}
```

**Impact:** Stops race conditions. Small extra CPU cost.

| Pros | Cons |
|------|------|
| Thread-safe | Slower than normal collections on one thread |
| No manual locks |  |

### Array (fixed size)

Found **39** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Api/Endpoints/DocumentText.cs` | 17 | `DocumentText` | `Run` |
| `src/CustomLLMStudio.Application/Guardrails/Grounding.cs` | 26 | `Grounding` | `Words` |
| `src/CustomLLMStudio.Application/Retrieval/QueryRewriter.cs` | 17 | `QueryRewriter` | `Run` |

**Example from this repo**

```csharp
/// </summary>
public static class DocumentText
{
    private static readonly string[] PlainText = { ".txt", ".md", ".markdown", ".csv", ".json", ".jsonl", ".xml", ".log", ".yaml", ".yml", ".html", ".htm" };
    private static readonly string[] AudioFormats = { ".wav", ".mp3", ".m4a", ".ogg", ".flac" };

    public static async Task<string> ExtractAsync(IFormFile file, IAudioTranscriptionService? audioTranscriber, CancellationToken ct)
    {
```

**When:** Use an array when the size does not change.

**Why:** Arrays are the fastest and smallest collection.

**How:**

1. Create it with the final size.
2. Use `Array.Sort` and `Array.BinarySearch` on it.
3. Use `Span<T>` to work on slices.

**Use case in this repo:** `DocumentText.Run` in `src/CustomLLMStudio.Api/Endpoints/DocumentText.cs` uses this. The class keeps a fixed set of values (grid, board, buffer).

**Test example**

```csharp
[Fact]
public void Run_Index_ReturnsStoredValue()
{
    // Arrange: create DocumentText with test data. Adapt the arguments.
    var sut = new DocumentText(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: the value at an index is the value that was stored.
    Assert.NotNull(result);
}
```

**Impact:** O(1) index access. No resize cost.

| Pros | Cons |
|------|------|
| Fast | Fixed size |
| Low memory |  |

### Span<T> / Memory<T> / stackalloc

Found **14** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Infrastructure/Inspection/ArtifactInspector.cs` | 79 | `ArtifactInspector` | `Sniff` |
| `src/CustomLLMStudio.Infrastructure/Runtime/HashingEmbedder.cs` | 41 | `HashingEmbedder` | `Add` |
| `src/CustomLLMStudio.Infrastructure/Runtime/ModelValidator.cs` | 51 | `ModelValidator` | `SniffFormat` |

**Example from this repo**

```csharp
public static string Sniff(byte[] h, string path)
{
    bool Starts(params byte[] m) => h.Length >= m.Length && h.AsSpan(0, m.Length).SequenceEqual(m);
    if (Starts((byte)'G', (byte)'G', (byte)'U', (byte)'F')) return "gguf";
    if (Starts((byte)'C', (byte)'L', (byte)'M', (byte)'S')) return "clms-envelope";
    if (Starts((byte)'M', (byte)'Z')) return "pe";
    if (Starts(0x7F, (byte)'E', (byte)'L', (byte)'F')) return "elf";
```

**When:** Use them in hot paths to read slices without copies.

**Why:** They stop extra allocations.

**How:**

1. Use `AsSpan()` on arrays and strings.
2. Use `stackalloc` only for small buffers (under 1 KB).
3. Do not store a Span in a field.

**Use case in this repo:** `ArtifactInspector.Sniff` in `src/CustomLLMStudio.Infrastructure/Inspection/ArtifactInspector.cs` uses this. The class parses or copies data without new arrays.

**Test example**

```csharp
[Fact]
public void Sniff_ParseSlice_ReturnsValue()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = ArtifactInspector.Sniff(/* input */);

    // Assert: the parsed value is correct.
    Assert.NotNull(result);
}
```

**Impact:** Less garbage collection.

| Pros | Cons |
|------|------|
| No copies | Cannot cross await |
| Fast | Harder to read |

### StringBuilder

Found **12** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Application/Chat/AgentChatService.cs` | 235 | `AgentChatService` | `Generate` |
| `src/CustomLLMStudio.Application/Reasoning/ReAct.cs` | 23 | `ReAct` | `Instructions` |
| `src/CustomLLMStudio.Infrastructure/Knowledge/AudioTranscriptionService.cs` | 45 | `AudioTranscriptionService` | `TranscribeAsync` |

**Example from this repo**

```csharp
async Task<string> Generate(List<ChatTurn> msgs)
{
    promptChars += msgs.Sum(m => m.Content.Length);
    var sb = new StringBuilder();
    await foreach (var token in runtime.GenerateAsync(new GenerationRequest(req.Model.FilePath, msgs, budget, temperature, req.Seed), ct))
        sb.Append(token);
    return sb.ToString().Trim();
}
```

**When:** Use it when you join many strings in a loop.

**Why:** `+` in a loop creates a new string each time.

**How:**

1. Create one `StringBuilder`.
2. Call `Append` in the loop.
3. Call `ToString` once.

**Use case in this repo:** `AgentChatService.Generate` in `src/CustomLLMStudio.Application/Chat/AgentChatService.cs` uses this. The class builds text output.

**Test example**

```csharp
[Fact]
public void Generate_Build_ReturnsJoinedText()
{
    // Arrange: create AgentChatService with test data. Adapt the arguments.
    var sut = new AgentChatService(/* test dependencies */);

    // Act
    var result = sut.Generate(/* input */);

    // Assert: the text contains all parts in order.
    Assert.NotNull(result);
}
```

**Impact:** O(n) instead of O(n²) for joins.

| Pros | Cons |
|------|------|
| Fast joins | Not needed for 2–3 joins |

### Sorting (Sort / OrderBy)

Found **29** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Api/Endpoints/McpEndpoints.cs` | 253 | `McpEndpoints` | `agentFilter` |
| `src/CustomLLMStudio.Api/Endpoints/StudioEndpoints.cs` | 335 | `StudioEndpoints` | `durationMs` |
| `src/CustomLLMStudio.Application/Chat/AgentChatService.cs` | 356 | `AgentChatService` | `Diversify` |

**Example from this repo**

```csharp
var agentFilter = (string?)args["agent"];
var query = db.InferenceRecords.AsNoTracking();
if (!string.IsNullOrEmpty(agentFilter)) query = query.Where(r => r.AgentId == agentFilter);
var records = await query.OrderByDescending(r => r.CreatedUtc).Take(50).ToListAsync(ct);

var totalPrompt = records.Sum(r => r.PromptTokens);
var totalCompletion = records.Sum(r => r.CompletionTokens);
var refusedCount = records.Count(r => r.Refused);
```

**When:** Use it to put data in order for display or for binary search.

**Why:** Built-in sort is O(n log n).

**How:**

1. Use `OrderBy` for a new sorted sequence.
2. Use `List.Sort` to sort in place.
3. Sort once. Do not sort inside a loop.

**Use case in this repo:** `McpEndpoints.agentFilter` in `src/CustomLLMStudio.Api/Endpoints/McpEndpoints.cs` uses this. The class shows items in order.

**Test example**

```csharp
[Fact]
public void agentFilter_Sort_ReturnsAscendingOrder()
{
    // Arrange: create McpEndpoints with test data. Adapt the arguments.
    var sut = new McpEndpoints(/* test dependencies */);

    // Act
    var result = sut.agentFilter(/* input */);

    // Assert: each item is less than or equal to the next item.
    Assert.NotNull(result);
}
```

**Impact:** O(n log n).

| Pros | Cons |
|------|------|
| Simple | Extra cost if repeated |
| Stable with OrderBy |  |

### LINQ queries

Found **226** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Api/Endpoints/Auth.cs` | 15 | `AuthExtensions` | `UseStudioAuthentication` |
| `src/CustomLLMStudio.Api/Endpoints/CompatEndpoints.cs` | 32 | `CompatEndpoints` | `MapCompatEndpoints` |
| `src/CustomLLMStudio.Api/Endpoints/DocumentText.cs` | 41 | `DocumentText` | `ExtractAsync` |

**Example from this repo**

```csharp
{
    var header = ctx.Request.Headers.Authorization.ToString();
    var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
    token ??= ctx.Request.Headers["X-Api-Key"].FirstOrDefault();
    token ??= ctx.Request.Headers["x-api-key"].FirstOrDefault();
    token ??= ctx.Request.Query["token"].FirstOrDefault();
    token ??= ctx.Request.Query["api_key"].FirstOrDefault();
```

**When:** Use LINQ for clear filter, map, and group code.

**Why:** It is short and easy to read.

**How:**

1. Use `Any()` instead of `Count() > 0`.
2. Call `ToList()` once if you read the result many times.
3. Avoid LINQ in very hot loops.

**Use case in this repo:** `AuthExtensions.UseStudioAuthentication` in `src/CustomLLMStudio.Api/Endpoints/Auth.cs` uses this. The class filters and maps data.

**Test example**

```csharp
[Fact]
public void UseStudioAuthentication_Filter_ReturnsMatchingItems()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = AuthExtensions.UseStudioAuthentication(/* input */);

    // Assert: only matching items are returned.
    Assert.NotNull(result);
}
```

**Impact:** Each pass is O(n). Repeated enumeration costs more.

| Pros | Cons |
|------|------|
| Readable | Hidden allocations |
| Composable | Deferred execution can repeat work |

### Cache (memoization)

Found **3** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Infrastructure/Caching/DistributedCacheService.cs` | 12 | `IDistributedCacheService` | `Run` |
| `src/CustomLLMStudio.Infrastructure/ServiceCollectionExtensions.cs` | 88 | `ServiceCollectionExtensions` | `AddStudio` |

**Example from this repo**

```csharp
    public int DefaultTtlSeconds { get; set; } = 300;
}

public interface IDistributedCacheService
{
    Task<byte[]?> GetAsync(string key, CancellationToken ct = default);
    Task SetAsync(string key, byte[] value, TimeSpan? expiry = null, CancellationToken ct = default);
    Task RemoveAsync(string key, CancellationToken ct = default);
```

**When:** Use a cache when the same result is asked for many times.

**Why:** It removes repeated work or I/O.

**How:**

1. Select a key.
2. Set an expiry and a size limit.
3. Remove the entry when the data changes.

**Use case in this repo:** `IDistributedCacheService.Run` in `src/CustomLLMStudio.Infrastructure/Caching/DistributedCacheService.cs` uses this. The class keeps recent results.

**Test example**

```csharp
[Fact]
public void Run_SecondCall_UsesCache()
{
    // Arrange: create IDistributedCacheService with test data. Adapt the arguments.
    var sut = new IDistributedCacheService(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: the second call does not call the data source again.
    Assert.NotNull(result);
}
```

**Impact:** Read time falls to O(1) after the first call.

| Pros | Cons |
|------|------|
| Fast repeat reads | Stale data risk |
|  | Uses memory |

### Hashing (SHA-256 etc.)

Found **15** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Application/Memory/MemoryManager.cs` | 124 | `MemoryManager` | `RecallAsync` |
| `src/CustomLLMStudio.Infrastructure/Audit/EfAuditSink.cs` | 44 | `EfAuditSink` | `Sequence` |
| `src/CustomLLMStudio.Infrastructure/Inspection/ArtifactInspector.cs` | 44 | `ArtifactInspector` | `Inspect` |

**Example from this repo**

```csharp
            .Where(m => m.Score > 0.2)
            .ToList();

    private static string Sha256(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
}
```

**When:** Use a hash to check integrity or to make a fixed-size key.

**Why:** A hash detects changes.

**How:**

1. Use SHA-256 or better.
2. Compare hashes with `CryptographicOperations.FixedTimeEquals`.

**Use case in this repo:** `MemoryManager.RecallAsync` in `src/CustomLLMStudio.Application/Memory/MemoryManager.cs` uses this. The class checks data or files for changes.

**Test example**

```csharp
[Fact]
public void RecallAsync_SameInput_SameHash()
{
    // Arrange: create MemoryManager with test data. Adapt the arguments.
    var sut = new MemoryManager(/* test dependencies */);

    // Act
    var result = sut.RecallAsync(/* input */);

    // Assert: the same input gives the same hash.
    Assert.NotNull(result);
}
```

**Impact:** O(n) in the data size.

| Pros | Cons |
|------|------|
| Detects tampering | Not encryption |

### Random / shuffle

Found **31** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/CustomLLMStudio.Cli/Program.cs` | 43 | `Cli` | `RunAsync` |
| `src/CustomLLMStudio.Infrastructure/Native/Autograd.cs` | 64 | `Mat` | `Randn` |
| `src/CustomLLMStudio.Infrastructure/Native/GptModel.cs` | 85 | `Block` | `GptModel` |

**Example from this repo**

```csharp
return args.FirstOrDefault() switch
{
    "status" => await StatusAsync(args),
    "keygen" => Print(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
    "protect" when args.Length >= 2 => Print(ConfigProtector.Encrypt(args[1], RequireKey())),
    "reveal" when args.Length >= 2 => Print(ConfigProtector.Decrypt(args[1], RequireKey())),
    "integrity" => Integrity(args),
    "train" when args.Length >= 3 => await TrainAsync(args),
```

**When:** Use random numbers for games, sampling, and shuffles.

**Why:** It gives variety.

**How:**

1. Use `Random.Shared` for games.
2. Use `RandomNumberGenerator` for tokens and keys.
3. Use Fisher–Yates for shuffle.

**Use case in this repo:** `Cli.RunAsync` in `src/CustomLLMStudio.Cli/Program.cs` uses this. The class makes random choices.

**Test example**

```csharp
[Fact]
public void RunAsync_Shuffle_KeepsAllItems()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = Cli.RunAsync(/* input */);

    // Assert: the shuffled list has the same items.
    Assert.NotNull(result);
}
```

**Impact:** O(1) per number.

| Pros | Cons |
|------|------|
| Simple | `Random` is not secure |

## Not used yet in this repository

| Item | Consider it when |
|------|------------------|
| PriorityQueue<T,P> (heap) | Use it when you always need the smallest (or highest priority) item next. |
| Sorted collections | Use them when you need items in key order all the time. |
| Binary search | Use it to find a value in sorted data. |
| Map / Set (JavaScript) | Use Map/Set for keyed or unique data. |
| Array methods (JavaScript) | Use array methods to transform lists. |
| dict / set / deque (Python) | Use dict/set for O(1) lookups, deque for queues, heapq for priority. |

---

## Reference (general rules)

The rules below apply to all repositories.


This file helps you select the correct data structure and algorithm.
Big-O gives the time cost as the data size (n) increases.

### Select a data structure

| Need | .NET type | Find | Add | Remove |
|------|-----------|------|-----|--------|
| Ordered list, index access | `List<T>` | O(n) | O(1)* | O(n) |
| Fast find by key | `Dictionary<TKey,TValue>` | O(1) | O(1) | O(1) |
| Unique values | `HashSet<T>` | O(1) | O(1) | O(1) |
| Sorted by key | `SortedDictionary<TKey,TValue>` | O(log n) | O(log n) | O(log n) |
| First in, first out | `Queue<T>` | - | O(1) | O(1) |
| Last in, first out | `Stack<T>` | - | O(1) | O(1) |
| Smallest item first | `PriorityQueue<T,TPriority>` | O(1) peek | O(log n) | O(log n) |
| Many threads | `ConcurrentDictionary`, `Channel<T>` | O(1) | O(1) | O(1) |
| Data that does not change | `FrozenDictionary`, `ImmutableArray<T>` | O(1) | - | - |

*Amortized.

### Rules

1. Use `Dictionary` or `HashSet` when you search by key in a loop.
2. Do not call `List.Contains()` inside a loop on large data. This gives O(n²).
3. Set the capacity when you know the size: `new List<T>(count)`.
4. Use `Span<T>` and `Memory<T>` to process slices without copies.
5. Use `StringBuilder` to join many strings in a loop.

### Common algorithms

| Problem | Algorithm | Cost |
|---------|-----------|------|
| Sort | `Array.Sort` / `List.Sort` (introsort) | O(n log n) |
| Search in sorted data | Binary search (`Array.BinarySearch`) | O(log n) |
| Shortest path, no weights | Breadth-first search | O(V + E) |
| Shortest path, weights | Dijkstra with `PriorityQueue` | O((V + E) log V) |
| Dependency order | Topological sort | O(V + E) |
| Repeated sub-problems | Dynamic programming with a cache | depends |
| Range sums | Prefix sum array | O(1) per query |
| Window over a sequence | Sliding window, two pointers | O(n) |

### Database rules

1. Add an index for each column in a frequent `WHERE` or `JOIN`.
2. Do not run a query inside a loop (N+1 problem).
3. Use paging for large lists.
4. Select only the columns that you need.

### Checklist

1. You know the Big-O cost of each loop on large data.
2. Lookups by key use a hash-based type.
3. Queries use indexes and paging.

