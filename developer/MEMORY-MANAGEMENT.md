# Memory Management: Blackchamber-X

This file uses code from branch `blackchamber-x` of this repository.
The generator scanned the code and found the examples below. Each example shows where, when, why, how, a test, the impact, and the pros and cons.
All text uses ASD-STE100 Simplified Technical English.

Code files scanned: 127. Languages: .cs (115), .xaml (12).

## Summary

| Item | Found | Main file |
|------|-------|-----------|
| IDisposable implementations | 9 | `src/BlackchamberX.Client/StudioClient.cs` |
| using / await using | 154 | `src/BlackchamberX.Api/Endpoints/DocumentText.cs` |
| Event subscriptions (+=) | 51 | `src/BlackchamberX.Application/Chat/AgentChatService.cs` |
| HttpClient creation | 2 | `src/BlackchamberX.Cli/Program.cs` |
| Static mutable collections | 13 | `src/BlackchamberX.Api/Endpoints/CompatEndpoints.cs` |
| Large byte arrays | 56 | `src/BlackchamberX.Infrastructure/Inspection/ArtifactInspector.cs` |
| Streams | 72 | `src/BlackchamberX.Api/Endpoints/DocumentText.cs` |

## Found in this repository

### IDisposable implementations

Found **9** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Client/StudioClient.cs` | 41 | `StudioClient` | `Run` |
| `src/BlackchamberX.Infrastructure/Native/MoeLayer.cs` | 120 | `MemoryMappedExpertStore` | `Run` |
| `src/BlackchamberX.Infrastructure/Training/DatasetVault.cs` | 69 | `PlainCopy` | `PlainCopy` |

**Example from this repo**

```csharp
/// Typed client for the Blackchamber-X REST API. Thread-safe; one instance per signed-in session.
/// The bearer token lives only in memory and is cleared on sign-out.
/// </summary>
public sealed class StudioClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
```

**When:** Use it when a class holds a stream, a connection, a timer, or a native handle.

**Why:** The GC does not release unmanaged resources on time.

**How:**

1. Implement `Dispose`.
2. Release each resource once.
3. Call `GC.SuppressFinalize(this)` only if you have a finalizer.

**Use case in this repo:** `StudioClient.Run` in `src/BlackchamberX.Client/StudioClient.cs` uses this. The class releases its resources.

**Test example**

```csharp
[Fact]
public void Run_Dispose_ReleasesResources()
{
    // Arrange: create StudioClient with test data. Adapt the arguments.
    var sut = new StudioClient(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: calling Dispose twice does not throw.
    sut.Dispose(); sut.Dispose();
}
```

**Impact:** Stops handle and memory leaks.

| Pros | Cons |
|------|------|
| Predictable cleanup | Callers must remember to dispose |

### using / await using

Found **154** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Endpoints/DocumentText.cs` | 23 | `DocumentText` | `ExtractAsync` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | 197 | `StudioEndpoints` | `durationMs` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | 209 | `WorkspaceEndpoints` | `MapWorkspaceEndpoints` |

**Example from this repo**

```csharp
public static async Task<string> ExtractAsync(IFormFile file, IAudioTranscriptionService? audioTranscriber, CancellationToken ct)
{
    var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
    await using var s = file.OpenReadStream();
    if (PlainText.Contains(ext))
    {
        using var reader = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = await reader.ReadToEndAsync(ct);
```

**When:** Use it for each disposable object with a short life.

**Why:** It disposes the object even if an exception occurs.

**How:**

1. Write `using var x = ...;`.
2. Use `await using` for `IAsyncDisposable`.

**Use case in this repo:** `DocumentText.ExtractAsync` in `src/BlackchamberX.Api/Endpoints/DocumentText.cs` uses this. The method releases resources at the end of scope.

**Test example**

```csharp
[Fact]
public void ExtractAsync_Run_ReleasesStream()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = DocumentText.ExtractAsync(/* input */);

    // Assert: the stream is closed after the call.
    Assert.NotNull(result);
}
```

**Impact:** No leaks.

| Pros | Cons |
|------|------|
| Automatic cleanup | None |

### Event subscriptions (+=)

Found **51** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Application/Chat/AgentChatService.cs` | 234 | `AgentChatService` | `Generate` |
| `src/BlackchamberX.Application/Guardrails/OutputGuard.cs` | 54 | `OutputGuard` | `Apply` |
| `src/BlackchamberX.Application/Retrieval/Ranking.cs` | 120 | `TokenBudget` | `Estimate` |

**Example from this repo**

```csharp
async Task<string> Generate(List<ChatTurn> msgs)
{
    promptChars += msgs.Sum(m => m.Content.Length);
    var sb = new StringBuilder();
    await foreach (var token in runtime.GenerateAsync(new GenerationRequest(req.Model.FilePath, msgs, budget, temperature, req.Seed), ct))
        sb.Append(token);
    return sb.ToString().Trim();
```

**When:** Use events to react to changes.

**Why:** A subscription keeps the subscriber alive.

**How:**

1. Subscribe with `+=`.
2. Unsubscribe with `-=` in `Dispose`, `OnDisappearing`, or `OnNavigatedFrom`.

**Use case in this repo:** `AgentChatService.Generate` in `src/BlackchamberX.Application/Chat/AgentChatService.cs` uses this. The class listens to an event.

**Test example**

```csharp
[Fact]
public void Generate_AfterDispose_HandlerNotCalled()
{
    // Arrange: create AgentChatService with test data. Adapt the arguments.
    var sut = new AgentChatService(/* test dependencies */);

    // Act
    var result = sut.Generate(/* input */);

    // Assert: the handler is not called after the subscriber is disposed.
    Assert.NotNull(result);
}
```

**Impact:** Missing `-=` causes leaks on pages that open many times.

| Pros | Cons |
|------|------|
| Decoupled | Leak risk |

### HttpClient creation

Found **2** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Cli/Program.cs` | 98 | `Cli` | `McpAsync` |
| `src/BlackchamberX.Infrastructure/Runtime/AnthropicModelRuntime.cs` | 38 | `AnthropicModelRuntime` | `AnthropicModelRuntime` |

**Example from this repo**

```csharp
var url = Opt(args, "--url", BlackchamberX.Domain.Common.Env.Get("API_URL") ?? "http://127.0.0.1:5000").TrimEnd('/');
var key = Opt(args, "--key", Opt(args, "--api-key", BlackchamberX.Domain.Common.Env.Get("API_KEY") ?? ""));

using var client = new HttpClient();
if (!string.IsNullOrWhiteSpace(key))
{
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
}
```

**When:** Create HttpClient through `IHttpClientFactory` or keep one static instance.

**Why:** A new HttpClient for each call can exhaust sockets.

**How:**

1. Register `AddHttpClient<T>()`.
2. Inject `HttpClient` or `IHttpClientFactory`.

**Use case in this repo:** `Cli.McpAsync` in `src/BlackchamberX.Cli/Program.cs` uses this. The class calls HTTP services.

**Test example**

```csharp
[Fact]
public void McpAsync_UsesSharedClient()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = Cli.McpAsync(/* input */);

    // Assert: the same handler is reused.
    Assert.NotNull(result);
}
```

**Impact:** Stops socket exhaustion.

| Pros | Cons |
|------|------|
| Reuse | Needs DI setup |

### Static mutable collections

Found **13** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Endpoints/CompatEndpoints.cs` | 268 | `CompatEndpoints` | `ReadMessages` |
| `src/BlackchamberX.Application/Chat/AgentChatService.cs` | 370 | `AgentChatService` | `BuildMessages` |
| `src/BlackchamberX.Application/Guardrails/Grounding.cs` | 6 | `Grounding` | `Run` |

**Example from this repo**

```csharp
private static string? SessionId(HttpContext ctx, JsonObject body)
    => (string?)body["session_id"] ?? ctx.Request.Headers["X-Session-Id"].FirstOrDefault();

internal static List<ChatTurn> ReadMessages(JsonNode? node)
{
    if (node is not JsonArray arr || arr.Count == 0) throw StudioException.BadRequest("'messages' must be a non-empty array");
    var list = new List<ChatTurn>();
    foreach (var m in arr.OfType<JsonObject>())
```

**When:** Avoid static collections that grow.

**Why:** Static data lives until the app closes.

**How:**

1. Move the data to a service with a known lifetime.
2. Add a size limit if it must stay static.

**Use case in this repo:** `CompatEndpoints.ReadMessages` in `src/BlackchamberX.Api/Endpoints/CompatEndpoints.cs` uses this. The class keeps app-wide data.

**Test example**

```csharp
[Fact]
public void ReadMessages_Collection_HasLimit()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = CompatEndpoints.ReadMessages(/* input */);

    // Assert: the collection does not grow past its limit.
    Assert.NotNull(result);
}
```

**Impact:** Can grow without limit.

| Pros | Cons |
|------|------|
| Global access | Leak risk |
|  | Not thread-safe |

### Large byte arrays

Found **56** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Infrastructure/Inspection/ArtifactInspector.cs` | 46 | `ArtifactInspector` | `Inspect` |
| `src/BlackchamberX.Infrastructure/Native/BpeTokenizer.cs` | 74 | `BpeTokenizer` | `Build` |
| `src/BlackchamberX.Infrastructure/Persistence/EncryptedSqlite.cs` | 102 | `EncryptedSqlite` | `EnsureEncrypted` |

**Example from this repo**

```csharp
string sha;
using (var fs = File.OpenRead(path)) sha = Convert.ToHexString(SHA384.HashData(fs));

var head = new byte[Math.Min(info.Length, 1 << 20)];
using (var fs = File.OpenRead(path)) _ = fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
var entropy = Entropy(head);

var kind = Sniff(head, path);
```

**When:** Avoid large `byte[]` allocations in loops.

**Why:** Arrays of 85 KB or more go to the Large Object Heap.

**How:**

1. Stream the data.
2. Use `ArrayPool<byte>` for temporary buffers.

**Use case in this repo:** `ArtifactInspector.Inspect` in `src/BlackchamberX.Infrastructure/Inspection/ArtifactInspector.cs` uses this. The class creates byte buffers.

**Test example**

```csharp
[Fact]
public void Inspect_BufferSize_IsBounded()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = ArtifactInspector.Inspect(/* input */);

    // Assert: the buffer size is under the limit.
    Assert.NotNull(result);
}
```

**Impact:** LOH allocations cause long GCs.

| Pros | Cons |
|------|------|
| Simple | GC pressure |

### Streams

Found **72** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Endpoints/DocumentText.cs` | 32 | `DocumentText` | `ExtractAsync` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | 183 | `WorkspaceEndpoints` | `MapWorkspaceEndpoints` |
| `src/BlackchamberX.Application/Abstractions/Ports.cs` | 108 | `ICryptoProvider` | `Run` |

**Example from this repo**

```csharp
}
if (ext == ".docx")
{
    using var ms = new MemoryStream();
    await s.CopyToAsync(ms, ct);
    using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
    var entry = zip.GetEntry("word/document.xml") ?? throw StudioException.BadRequest("not a valid .docx");
    if (entry.Length > 50 * 1024 * 1024) throw StudioException.BadRequest("document too large");
```

**When:** Use streams for files and large data.

**Why:** You do not load the full file into memory.

**How:**

1. Open with `using`.
2. Read in chunks.
3. Use `CopyToAsync` to copy.

**Use case in this repo:** `DocumentText.ExtractAsync` in `src/BlackchamberX.Api/Endpoints/DocumentText.cs` uses this. The class reads or writes data as a stream.

**Test example**

```csharp
[Fact]
public void ExtractAsync_LargeFile_StreamsWithoutError()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = DocumentText.ExtractAsync(/* input */);

    // Assert: a large input is processed.
    Assert.NotNull(result);
}
```

**Impact:** Constant memory use.

| Pros | Cons |
|------|------|
| Scales to large files | Must dispose |

## Not used yet in this repository

| Item | Consider it when |
|------|------------------|
| ArrayPool / buffer reuse | Use it for large temporary buffers in hot paths. |
| Timers | Stop and dispose each timer when the owner closes. |
| GC.Collect calls | Do not call GC.Collect in normal code. |

---

## Reference (general rules)

The rules below apply to all repositories.


.NET uses a garbage collector (GC) to release managed memory.
You must still release unmanaged resources and stop memory leaks.

### How the GC works

1. The GC puts new objects in generation 0.
2. Objects that stay alive move to generation 1 and then to generation 2.
3. Objects of 85,000 bytes or more go to the Large Object Heap (LOH).
4. A generation 2 collection takes more time. Keep long-life objects to a minimum.

### Release resources

1. Use `using` or `await using` for each `IDisposable` or `IAsyncDisposable` object.
2. Implement `IDisposable` if your class holds a stream, a connection, or a native handle.
3. Do not write a finalizer unless you hold a native handle directly. Use `SafeHandle`.

```csharp
await using var connection = new SqlConnection(connectionString);
await connection.OpenAsync(ct);
```

### Stop memory leaks

1. Unsubscribe from events when the subscriber closes.
2. Stop and dispose timers when the page or service stops.
3. Do not keep large objects in `static` fields.
4. Set a size limit and an expiry on each cache.
5. Use `IHttpClientFactory`. Do not create a new `HttpClient` for each call.
6. In MAUI and Blazor, release handlers in `OnDisappearing` or `Dispose`.

### Reduce allocations

1. Use `Span<T>`, `stackalloc`, and `ArrayPool<T>` in hot paths.
2. Use `StringBuilder` to join strings in loops.
3. Use `struct` only for small values (16 bytes or less).
4. Use `ValueTask` for async methods that often finish at once.
5. Stream large files. Do not load the full file into memory.

### Mobile rules (MAUI and Android)

1. Resize images before you show them.
2. Release bitmaps and media players when the screen closes.
3. Test on a low-memory device.

### Diagnose

1. Use `dotnet-counters` to watch GC and memory.
2. Use `dotnet-gcdump` or the Visual Studio memory profiler to find leaks.
3. Compare two snapshots. Look for objects that increase in count.

### Checklist

1. Each `IDisposable` object is disposed.
2. Each event subscription has an unsubscribe.
3. Each cache has a size limit.
4. Large files are streamed.

