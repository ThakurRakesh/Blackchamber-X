# Design Patterns: Blackchamber-X

This file uses code from branch `blackchamber-x` of this repository.
The generator scanned the code and found the examples below. Each example shows where, when, why, how, a test, the impact, and the pros and cons.
All text uses ASD-STE100 Simplified Technical English.

Code files scanned: 127. Languages: .cs (115), .xaml (12).

## Summary

| Item | Found | Main file |
|------|-------|-----------|
| Factory | 5 | `src/BlackchamberX.Infrastructure/Native/MoeLayer.cs` |
| Singleton (DI) | 48 | `src/BlackchamberX.Infrastructure/ServiceCollectionExtensions.cs` |
| Observer (events / INotifyPropertyChanged) | 5 | `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` |
| Middleware (Chain of Responsibility) | 7 | `src/BlackchamberX.Api/Endpoints/Auth.cs` |
| Builder | 2 | `src/BlackchamberX.Api/Program.cs` |
| Strategy (one interface, many implementations) | 6 | `src/BlackchamberX.Application/Skills/SkillRouting.cs` |
| Adapter / Wrapper | 2 | `src/BlackchamberX.Client/StudioClient.cs` |
| State machine (enum + switch) | 8 | `src/BlackchamberX.Domain/Agents/Agent.cs` |

## Found in this repository

### Factory

Found **5** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Infrastructure/Native/MoeLayer.cs` | 131 | `MemoryMappedExpertStore` | `Create` |
| `src/BlackchamberX.Infrastructure/Workspace/MediaModels.cs` | 75 | `MediaModelManager` | `Run` |
| `tests/BlackchamberX.Tests/ApiIntegrationTests.cs` | 33 | `StudioFactory` | `Run` |

**Example from this repo**

```csharp
    _filePath = filePath;
}

public static MemoryMappedExpertStore Create(string filePath, IReadOnlyList<MoeExpert> experts)
{
    var dir = Path.GetDirectoryName(filePath);
    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
```

**When:** Use it when the caller must not know which concrete class to create.

**Why:** Creation logic stays in one place.

**How:**

1. Put the creation logic in a factory method or class.
2. Return the interface.

**Use case in this repo:** `MemoryMappedExpertStore.Create` in `src/BlackchamberX.Infrastructure/Native/MoeLayer.cs` uses this. Objects are created through this factory.

**Test example**

```csharp
[Fact]
public void Create_Create_ReturnsCorrectType()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = MemoryMappedExpertStore.Create(/* input */);

    // Assert: the factory returns the expected type.
    Assert.NotNull(result);
}
```

**Impact:** Fewer `new` calls spread across code.

| Pros | Cons |
|------|------|
| Central creation | Indirection |

### Singleton (DI)

Found **48** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Infrastructure/ServiceCollectionExtensions.cs` | 53 | `ServiceCollectionExtensions` | `AddStudio` |
| `src/BlackchamberX.Infrastructure/Workspace/MediaEngines.cs` | 20 | `MediaEngines` | `Run` |
| `src/BlackchamberX.Infrastructure/Workspace/MediaModels.cs` | 83 | `MediaModelManager` | `Run` |

**Example from this repo**

```csharp
{
    var o = new T();
    section.GetSection(name).Bind(o);
    services.AddSingleton(o!.GetType(), o);
    return o;
}

var paths = new StudioPaths { DataDirectory = section["DataDirectory"] ?? "data" };
```

**When:** Use it when the app needs exactly one instance.

**Why:** Shares one expensive object.

**How:**

1. Register with `AddSingleton`.
2. Make the class thread-safe.
3. Do not use a static `Instance` property.

**Use case in this repo:** `ServiceCollectionExtensions.AddStudio` in `src/BlackchamberX.Infrastructure/ServiceCollectionExtensions.cs` uses this. One shared instance serves the app.

**Test example**

```csharp
[Fact]
public void AddStudio_TwoResolves_SameInstance()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = ServiceCollectionExtensions.AddStudio(/* input */);

    // Assert: two resolves return the same instance.
    Assert.Same(result, result);
}
```

**Impact:** Less memory and setup time.

| Pros | Cons |
|------|------|
| One instance | Shared state risk |
|  | Hard to test if static |

### Observer (events / INotifyPropertyChanged)

Found **5** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | 16 | `OpenAiImageDto` | `Run` |
| `src/BlackchamberX.Infrastructure/Audit/EfAuditSink.cs` | 77 | `AuditVerifier` | `VerifyAsync` |
| `src/BlackchamberX.Infrastructure/Workspace/SchedulingService.cs` | 25 | `AvailabilityWindow` | `Run` |

**Example from this repo**

```csharp
/// <summary>
/// Workspace modules converted to .NET from the reference repos: OpenProject (projects / work
/// packages), cal.diy (event types, slots, bookings, .ics), open-seo (SEO audit), VoiceStudio (TTS),
/// open-higgsfield (image studio), openwhispr + Cap (recordings, transcripts, share links), plus
/// OpenAI-compatible audio / image endpoints.
/// </summary>
public static class WorkspaceEndpoints
```

**When:** Use it when many parts must react to a change.

**Why:** The sender does not know the receivers.

**How:**

1. Raise an event or `PropertyChanged`.
2. Subscribe where you need the change.
3. Unsubscribe when the receiver closes.

**Use case in this repo:** `OpenAiImageDto.Run` in `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` uses this. The UI updates when the data changes.

**Test example**

```csharp
[Fact]
public void Run_PropertyChange_RaisesEvent()
{
    // Arrange: create OpenAiImageDto with test data. Adapt the arguments.
    var sut = new OpenAiImageDto(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: the PropertyChanged event is raised.
    Assert.NotNull(result);
}
```

**Impact:** Loose coupling. Leak risk if you do not unsubscribe.

| Pros | Cons |
|------|------|
| Decoupled updates | Memory leaks |
|  | Hard to trace |

### Middleware (Chain of Responsibility)

Found **7** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Endpoints/Auth.cs` | 11 | `AuthExtensions` | `UseStudioAuthentication` |
| `src/BlackchamberX.Api/Program.cs` | 47 | `Program` | `Run` |

**Example from this repo**

```csharp
/// <summary>Resolves "Authorization: Bearer &lt;session or clms_ API key&gt;" (or X-Api-Key or query token) on every request.</summary>
public static IApplicationBuilder UseStudioAuthentication(this IApplicationBuilder app)
    => app.Use(async (ctx, next) =>
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
        token ??= ctx.Request.Headers["X-Api-Key"].FirstOrDefault();
```

**When:** Use it for steps that each request must pass (auth, logging, rate limit).

**Why:** Each step stays small.

**How:**

1. Add middleware in `Program.cs` in the correct order.
2. Call `next` to continue.

**Use case in this repo:** `AuthExtensions.UseStudioAuthentication` in `src/BlackchamberX.Api/Endpoints/Auth.cs` uses this. Requests pass through this pipeline.

**Test example**

```csharp
[Fact]
public void UseStudioAuthentication_Request_PassesPipeline()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = AuthExtensions.UseStudioAuthentication(/* input */);

    // Assert: the response status is correct.
    Assert.NotNull(result);
}
```

**Impact:** Cross-cutting code in one place.

| Pros | Cons |
|------|------|
| Modular | Order mistakes cause bugs |

### Builder

Found **2** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Program.cs` | 19 | `Program` | `Run` |
| `src/BlackchamberX.Infrastructure/Workspace/MediaEngines.cs` | 46 | `MediaEngines` | `TranscribeAsync` |

**Example from this repo**

```csharp
    Environment.Exit(3);
}

var builder = WebApplication.CreateBuilder(args);

// ---- decrypt enc: config values (key from CLMS_CONFIG_KEY; never committed)
ConfigProtector.DecryptInPlace(builder.Configuration);
```

**When:** Use it when an object has many optional parts.

**Why:** Construction stays readable.

**How:**

1. Call setup methods one by one.
2. Call `Build()` at the end.

**Use case in this repo:** `Program.Run` in `src/BlackchamberX.Api/Program.cs` uses this. The app is set up step by step.

**Test example**

```csharp
[Fact]
public void Run_Build_ReturnsObject()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = Program.Run(/* input */);

    // Assert: Build returns a configured object.
    Assert.NotNull(result);
}
```

**Impact:** Clear setup code.

| Pros | Cons |
|------|------|
| Readable setup | Extra class |

### Strategy (one interface, many implementations)

Found **6** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Application/Skills/SkillRouting.cs` | 80 | `ITool` | `SeoAuditTool` |
| `src/BlackchamberX.Application/Abstractions/Ports.cs` | 19 | `IModelRuntime` | `NativeModelRuntime` |
| `src/BlackchamberX.Infrastructure/Storage/ArtifactStorage.cs` | 15 | `IArtifactStorage` | `FileSystemArtifactStorage` |

**Example from this repo**

```csharp
}

/// <summary>An allow-listed capability an agent may invoke. Tools never execute model-written code.</summary>
public interface ITool
{
    string Name { get; }
    string Description { get; }
    Task<ToolResult> InvokeAsync(ToolInvocation invocation, CancellationToken ct = default);
```

**When:** Use it when the algorithm changes at runtime.

**Why:** Add a new behavior with a new class.

**How:**

1. Define the interface.
2. Make one class for each behavior.
3. Select the class at runtime or with DI.

**Use case in this repo:** `ITool.SeoAuditTool` in `src/BlackchamberX.Application/Skills/SkillRouting.cs` uses this. The app swaps behaviors through this interface.

**Test example**

```csharp
[Fact]
public void SeoAuditTool_EachStrategy_GivesOwnResult()
{
    // Arrange: create ITool with test data. Adapt the arguments.
    var sut = new ITool(/* test dependencies */);

    // Act
    var result = sut.SeoAuditTool(/* input */);

    // Assert: each implementation gives its own result.
    Assert.NotNull(result);
}
```

**Impact:** Open/closed design.

| Pros | Cons |
|------|------|
| Extensible | More classes |

### Adapter / Wrapper

Found **2** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Client/StudioClient.cs` | 41 | `StudioClient` | `Run` |
| `src/BlackchamberX.Infrastructure/Native/LoraAdapter.cs` | 60 | `LoraAdapter` | `Run` |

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

**When:** Use it to wrap a third-party API in your own interface.

**Why:** Your code does not depend on the vendor API.

**How:**

1. Define your interface.
2. Wrap the vendor API in a class that implements it.

**Use case in this repo:** `StudioClient.Run` in `src/BlackchamberX.Client/StudioClient.cs` uses this. External calls go through this class.

**Test example**

```csharp
[Fact]
public void Run_CallsUnderlyingApi()
{
    // Arrange: create StudioClient with test data. Adapt the arguments.
    var sut = new StudioClient(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: the wrapped API is called.
    Assert.NotNull(result);
}
```

**Impact:** Easy vendor change.

| Pros | Cons |
|------|------|
| Isolation | Extra layer |

### State machine (enum + switch)

Found **8** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Domain/Agents/Agent.cs` | 30 | `Agent` | `ToSlug` |
| `src/BlackchamberX.Domain/Inbox/Conversation.cs` | 5 | `Conversation` | `Run` |
| `src/BlackchamberX.Domain/Knowledge/Knowledge.cs` | 19 | `KnowledgeCollection` | `Run` |

**Example from this repo**

```csharp
    }
}

public enum RetrievalMode
{
    /// <summary>Embedding similarity only.</summary>
    Vector,
    /// <summary>BM25 keyword + embedding similarity fused with reciprocal-rank fusion.</summary>
```

**When:** Use it when behavior depends on the current state.

**Why:** Each state has clear rules.

**How:**

1. Define the states in an enum.
2. Handle each state in one place.
3. Block invalid transitions.

**Use case in this repo:** `Agent.ToSlug` in `src/BlackchamberX.Domain/Agents/Agent.cs` uses this. The class changes behavior with its state.

**Test example**

```csharp
[Fact]
public void ToSlug_InvalidTransition_IsBlocked()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = Agent.ToSlug(/* input */);

    // Assert: an invalid state change is refused.
    Assert.NotNull(result);
}
```

**Impact:** Fewer invalid states.

| Pros | Cons |
|------|------|
| Clear flow | Large switch blocks |

## Not used yet in this repository

| Item | Consider it when |
|------|------------------|
| Repository | Use it to hide data access behind an interface. |
| Command (ICommand / RelayCommand) | Use it to bind a button to an action in MVVM. |
| MVVM (ViewModels) | Use it for each MAUI, WPF, or Blazor screen with logic. |
| Options pattern | Use it for typed settings. |

---

## Reference (general rules)

The rules below apply to all repositories.


A design pattern is a tested solution to a common design problem.
Use a pattern only when it solves a real problem in the code.

### Creational patterns

| Pattern | Use it when | .NET example |
|---------|-------------|--------------|
| Factory Method | The caller must not know the concrete class. | `IHttpClientFactory` |
| Builder | An object has many optional parts. | `WebApplication.CreateBuilder()` |
| Singleton | The app needs exactly one instance. | `services.AddSingleton<T>()` |
| Options | A class needs typed settings. | `IOptions<T>` |

NOTE: Use the DI container for singletons. Do not write a static `Instance` property.

### Structural patterns

| Pattern | Use it when | Example |
|---------|-------------|---------|
| Adapter | You must use a class with a different interface. | Wrap a third-party SDK in your interface. |
| Decorator | You add behavior without a change to the class. | Caching or logging around a repository. |
| Facade | You give one simple entry to a complex subsystem. | `PaymentFacade` |
| Proxy | You control access to an object. | Lazy load, access check. |

```csharp
public sealed class CachedProductRepository(IProductRepository inner, IMemoryCache cache) : IProductRepository
{
    public Task<Product?> GetAsync(int id, CancellationToken ct) =>
        cache.GetOrCreateAsync($"product:{id}", _ => inner.GetAsync(id, ct));
}
```

### Behavioral patterns

| Pattern | Use it when | Example |
|---------|-------------|---------|
| Strategy | You select an algorithm at runtime. | Discount rules, payment methods. |
| Observer | Many objects must know about a change. | C# events, `IObservable<T>`. |
| Command | You queue, log, or undo actions. | Undo stack in an editor. |
| Mediator | Many components talk to each other. | In-house request dispatcher. |
| State | Behavior changes with the state. | Order status, game state. |
| Chain of Responsibility | Many handlers can process a request. | ASP.NET Core middleware. |
| Template Method | Steps are fixed but details change. | Base import class. |

### Patterns for distributed systems

| Pattern | Purpose |
|---------|---------|
| Repository | Hides data access behind an interface. |
| Result | Returns success or failure without exceptions. |
| Circuit Breaker | Stops calls to a failing service. |
| Retry with backoff | Retries a temporary failure. |
| Outbox | Sends messages safely after a database commit. |
| CQRS | Separates reads from writes. |
| Idempotency key | Makes a repeated request safe. |

### Anti-patterns to avoid

1. God class: one class does too much.
2. Service locator: classes get services from a static container.
3. Magic numbers: numbers with no name.
4. Deep inheritance: more than two levels.

