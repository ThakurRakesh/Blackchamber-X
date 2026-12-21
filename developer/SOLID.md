# SOLID Principles: Blackchamber-X

This file uses code from branch `feature/full-studio` of this repository.
The generator scanned the code and found the examples below. Each example shows where, when, why, how, a test, the impact, and the pros and cons.
All text uses ASD-STE100 Simplified Technical English.

Code files scanned: 108. Languages: .cs (97), .xaml (11).

## S: Single Responsibility

A class must have one reason to change. Large classes often do too much.

**Largest classes in this repo (candidates to split)**

| Class | File | Lines |
|-------|------|-------|
| `EvidenceEchoRuntime` | `tests/CustomLLMStudio.Tests/ApiIntegrationTests.cs` | 605 |
| `NativeEngineTests` | `tests/CustomLLMStudio.Tests/EngineTests.cs` | 567 |
| `Mat` | `src/CustomLLMStudio.Infrastructure/Native/Autograd.cs` | 474 |
| `CodeParser` | `src/CustomLLMStudio.Infrastructure/Knowledge/CodeGraphService.cs` | 421 |
| `GuardrailOptions` | `src/CustomLLMStudio.Application/Chat/AgentChatService.cs` | 417 |

**Example from this repo:** `EvidenceEchoRuntime` has 605 lines.

```csharp
namespace CustomLLMStudio.Tests;

/// <summary>Deterministic runtime: answers by quoting the first evidence line it was given.</summary>
internal sealed class EvidenceEchoRuntime : IModelRuntime
{
    public string Name => "test";
    public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(true);
```

**When:** Split a class when it has more than one job (UI, data, rules) or more than about 400 lines.
**Why:** Small classes are easier to test and to change.
**How:**

1. List the jobs of the class.
2. Move each job to a new class with an interface.
3. Inject the new classes.
4. Run the tests after each move.

**Test example**

```csharp
[Fact]
public void Run_SingleJob_WorksAlone()
{
    // Arrange: create EvidenceEchoRuntime with test data. Adapt the arguments.
    var sut = new EvidenceEchoRuntime(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: the new class does its one job without the others.
    Assert.NotNull(result);
}
```

**Impact:** Smaller, focused classes. More files.

| Pros | Cons |
|------|------|
| Easy to test | More files |
| Fewer merge conflicts | More DI setup |

## O: Open/Closed

Add new behavior with a new class. Do not edit tested code.

**Interfaces with more than one implementation in this repo**

| Interface | Implementations |
|-----------|-----------------|
| `IModelRuntime` | `NativeModelRuntime`, `AnthropicModelRuntime`, `OllamaModelRuntime`, `EvidenceEchoRuntime` |
| `ITool` | `WorkspaceToolBase`, `DateTimeTool`, `CalculatorTool`, `SqlTemplateTool` |
| `IArtifactStorage` | `FileSystemArtifactStorage`, `AzureBlobArtifactStorage` |
| `ITrainingBackend` | `NativeTrainer`, `SoupTrainer` |
| `IProcessRunner` | `ProcessRunner`, `FakeRunner` |

**Example from this repo**

```csharp
    int? Seed = null);

/// <summary>A local model runtime (built-in native transformer, Ollama, or any compatible backend).</summary>
public interface IModelRuntime
{
    string Name { get; }
    Task<bool> IsAvailableAsync(CancellationToken ct = default);
    IAsyncEnumerable<string> GenerateAsync(GenerationRequest request, CancellationToken ct = default);
```

**How:** To add a new behavior, add a new class that implements `IModelRuntime`. Register it. Do not change the existing classes.

**Test example**

```csharp
[Fact]
public void NativeModelRuntime_NewImplementation_Works()
{
    // Arrange: create IModelRuntime with test data. Adapt the arguments.
    var sut = new IModelRuntime(/* test dependencies */);

    // Act
    var result = sut.NativeModelRuntime(/* input */);

    // Assert: the new implementation works without changes to the old ones.
    Assert.NotNull(result);
}
```

**Impact:** New features do not break old ones.

| Pros | Cons |
|------|------|
| Safe extension | More classes |

## L: Liskov Substitution

A derived class must work in each place where its base class works.

**Possible violations in this repo:** 1 `throw new NotImplemented/NotSupported` statements.

| File | Line | Method |
|------|------|--------|
| `src/CustomLLMStudio.Infrastructure/Training/SoupTrainer.cs` | 62 | `TaskName` |

```csharp
    TrainingMethod.Ppo => "ppo",
    TrainingMethod.Ipo => "ipo",
    TrainingMethod.Pretrain => "pretrain",
    _ => throw new NotSupportedException($"Soup does not handle {method}")
};

/// <summary>Builds the soup.yaml using only documented keys (Soup ≥0.75 rejects unknown keys).</summary>
public static string BuildConfig(TrainingJob job, TrainingDataset dataset, string baseModel, string outputDir)
```

**How to fix:** Implement the member, or split the interface so the class does not need it.

**Test example**

```csharp
[Fact]
public void TaskName_DoesNotThrowNotImplemented()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = SoupTrainer.TaskName(/* input */);

    // Assert: the member works for this type.
    Assert.NotNull(result);
}
```

## I: Interface Segregation

Clients must not depend on methods that they do not use.

**Interfaces in this repo by member count**

| Interface | Members | File |
|-----------|---------|------|
| `ITelemetry` | 72 | `tests/CustomLLMStudio.Tests/EngineTests.cs` |
| `IArtifactStorage` | 4 | `src/CustomLLMStudio.Infrastructure/Storage/ArtifactStorage.cs` |
| `IVectorStore` | 3 | `src/CustomLLMStudio.Application/Abstractions/Ports.cs` |
| `ITrainingBackend` | 3 | `src/CustomLLMStudio.Application/Abstractions/Ports.cs` |
| `ITool` | 3 | `src/CustomLLMStudio.Application/Skills/SkillRouting.cs` |

**Advice:** Split `ITelemetry` into smaller interfaces (for example read and write).

## D: Dependency Inversion

High-level code depends on interfaces. DI supplies the concrete class.

DI registrations found: **52**. Direct `new ...Service/Repository(...)` calls found: **2**.

**Example registration from this repo**

```csharp
// security primitives
var keyRing = builderOptions.KeyRing ?? StudioKeyRing.LoadOrCreate(Path.Combine(paths.DataDirectory, "keys", "master.key"));
services.AddSingleton(keyRing);
services.AddSingleton<ICryptoProvider, AesGcmStreamingCrypto>();
services.AddSingleton<ISecretProtector, AesGcmSecretProtector>();
services.AddSingleton<IPasswordHasher, Argon2PasswordHasher>();
services.AddSingleton<IEgressPolicy, EgressPolicy>();
services.AddSingleton<IAuditSink, EfAuditSink>();
```

**Direct creation to review (replace with injection)**

| File | Line | Method |
|------|------|--------|
| `src/CustomLLMStudio.Cli/Program.cs` | 98 | `McpAsync` |
| `tests/CustomLLMStudio.Tests/SecurityTests.cs` | 296 | `Password_policy` |

```csharp
var url = Opt(args, "--url", Environment.GetEnvironmentVariable("CLMS_API_URL") ?? "http://127.0.0.1:5000").TrimEnd('/');
var key = Opt(args, "--key", Opt(args, "--api-key", Environment.GetEnvironmentVariable("CLMS_API_KEY") ?? ""));

using var client = new HttpClient();
if (!string.IsNullOrWhiteSpace(key))
{
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
}
```

**How to fix:**

1. Add an interface for the service.
2. Register it in DI.
3. Receive it in the constructor.

**Test example**

```csharp
[Fact]
public void McpAsync_WithFakeService_UsesFake()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = Cli.McpAsync(/* input */);

    // Assert: the class uses the injected fake, not a real service.
    Assert.NotNull(result);
}
```

| Pros | Cons |
|------|------|
| Testable code | Needs a DI container |
| Easy to swap parts | More interfaces |

---

## Reference (general rules)

The rules below apply to all repositories.


SOLID is a set of five design principles.
Use them to make code easy to change, test, and extend.

### S: Single Responsibility Principle

A class has one reason to change.

Bad: `UserService` validates input, saves to the database, and sends email.

Good: Use `UserValidator`, `UserRepository`, and `EmailSender`.

### O: Open/Closed Principle

A class is open for extension and closed for change.
Add new behavior with a new class. Do not edit tested code.

```csharp
public interface IDiscountRule { decimal Apply(decimal total); }
public sealed class FestivalDiscount : IDiscountRule { public decimal Apply(decimal t) => t * 0.9m; }
```

### L: Liskov Substitution Principle

A derived class must work in all places where its base class works.
A derived class must not throw for a call that the base class accepts.

Bad: `ReadOnlyList : List` that throws on `Add()`.

### I: Interface Segregation Principle

A client must not depend on methods that it does not use.
Make small interfaces.

Bad: `IRepository` with 20 methods.

Good: `IReader<T>` and `IWriter<T>`.

### D: Dependency Inversion Principle

High-level code depends on abstractions, not on concrete classes.
Use dependency injection to supply the concrete class.

```csharp
builder.Services.AddScoped<IInvoiceRepository, SqlInvoiceRepository>();

public sealed class InvoiceService(IInvoiceRepository repo) { }
```

### Review checklist

1. Each class has one reason to change.
2. New behavior uses a new class, not an edit to a tested class.
3. Derived classes do not break the base contract.
4. Interfaces are small.
5. Constructors receive interfaces, not concrete classes.

