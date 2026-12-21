# SOLID Principles: Blackchamber-X

This file uses code from branch `blackchamber-x` of this repository.
The generator scanned the code and found the examples below. Each example shows where, when, why, how, a test, the impact, and the pros and cons.
All text uses ASD-STE100 Simplified Technical English.

Code files scanned: 127. Languages: .cs (115), .xaml (12).

## S: Single Responsibility

A class must have one reason to change. Large classes often do too much.

**Largest classes in this repo (candidates to split)**

| Class | File | Lines |
|-------|------|-------|
| `EvidenceEchoRuntime` | `tests/BlackchamberX.Tests/ApiIntegrationTests.cs` | 776 |
| `NativeEngineTests` | `tests/BlackchamberX.Tests/EngineTests.cs` | 567 |
| `Mat` | `src/BlackchamberX.Infrastructure/Native/Autograd.cs` | 474 |
| `MediaModelCatalog` | `src/BlackchamberX.Infrastructure/Workspace/MediaModels.cs` | 453 |
| `CodeParser` | `src/BlackchamberX.Infrastructure/Knowledge/CodeGraphService.cs` | 421 |

**Example from this repo:** `EvidenceEchoRuntime` has 776 lines.

```csharp
namespace BlackchamberX.Tests;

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
| `ITool` | `SeoAuditTool`, `WorkspaceToolBase`, `DateTimeTool`, `CalculatorTool`, `SqlTemplateTool` |
| `IModelRuntime` | `NativeModelRuntime`, `AnthropicModelRuntime`, `OllamaModelRuntime`, `EvidenceEchoRuntime` |
| `IArtifactStorage` | `FileSystemArtifactStorage`, `AzureBlobArtifactStorage` |
| `ITrainingBackend` | `NativeTrainer`, `SoupTrainer` |
| `IProcessRunner` | `ProcessRunner`, `FakeRunner` |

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

**How:** To add a new behavior, add a new class that implements `ITool`. Register it. Do not change the existing classes.

**Test example**

```csharp
[Fact]
public void SeoAuditTool_NewImplementation_Works()
{
    // Arrange: create ITool with test data. Adapt the arguments.
    var sut = new ITool(/* test dependencies */);

    // Act
    var result = sut.SeoAuditTool(/* input */);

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
| `src/BlackchamberX.Infrastructure/Training/SoupTrainer.cs` | 62 | `TaskName` |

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
| `ITelemetry` | 72 | `tests/BlackchamberX.Tests/EngineTests.cs` |
| `IArtifactStorage` | 4 | `src/BlackchamberX.Infrastructure/Storage/ArtifactStorage.cs` |
| `IVectorStore` | 3 | `src/BlackchamberX.Application/Abstractions/Ports.cs` |
| `ITrainingBackend` | 3 | `src/BlackchamberX.Application/Abstractions/Ports.cs` |
| `ITool` | 3 | `src/BlackchamberX.Application/Skills/SkillRouting.cs` |

**Advice:** Split `ITelemetry` into smaller interfaces (for example read and write).

## D: Dependency Inversion

High-level code depends on interfaces. DI supplies the concrete class.

DI registrations found: **62**. Direct `new ...Service/Repository(...)` calls found: **4**.

**Example registration from this repo**

```csharp
// security primitives: the master key comes first because every database is encrypted with it
var keyRing = builderOptions.KeyRing ?? StudioKeyRing.LoadOrCreate(Path.Combine(paths.DataDirectory, "keys", "master.key"));
services.AddSingleton(keyRing);
services.AddSingleton<CryptoSettingsStore>();
services.AddSingleton<DatasetVault>();

// SQLCipher (AES-256) databases; plain databases from older versions are converted on start
var dbPath = builderOptions.DatabasePath ?? Path.Combine(paths.DataDirectory, "studio.db");
```

**Direct creation to review (replace with injection)**

| File | Line | Method |
|------|------|--------|
| `src/BlackchamberX.Cli/Program.cs` | 98 | `McpAsync` |
| `src/BlackchamberX.UI/LoginWindow.xaml.cs` | 58 | `BtnSignIn_Click` |
| `tests/BlackchamberX.Tests/MediaEngineTests.cs` | 203 | `Piper_voice_round_trips_through_whisper_when_models_present` |

```csharp
var url = Opt(args, "--url", BlackchamberX.Domain.Common.Env.Get("API_URL") ?? "http://127.0.0.1:5000").TrimEnd('/');
var key = Opt(args, "--key", Opt(args, "--api-key", BlackchamberX.Domain.Common.Env.Get("API_KEY") ?? ""));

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

