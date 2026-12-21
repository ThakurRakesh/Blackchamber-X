# Object-Oriented Programming: Blackchamber-X

This file uses code from branch `blackchamber-x` of this repository.
The generator scanned the code and found the examples below. Each example shows where, when, why, how, a test, the impact, and the pros and cons.
All text uses ASD-STE100 Simplified Technical English.

Code files scanned: 127. Languages: .cs (115), .xaml (12).

## Summary

| Item | Found | Main file |
|------|-------|-----------|
| Encapsulation (private fields) | 142 | `src/BlackchamberX.Application/Chat/AgentChatService.cs` |
| Abstraction (interfaces) | 20 | `src/BlackchamberX.Application/Abstractions/Ports.cs` |
| Inheritance (base classes) | 47 | `src/BlackchamberX.Domain/Agents/Agent.cs` |
| Polymorphism (override) | 28 | `src/BlackchamberX.Application/Chat/AgentChatService.cs` |
| Abstract classes | 3 | `src/BlackchamberX.Domain/Common/Entity.cs` |
| Sealed classes | 152 | `src/BlackchamberX.Application/Chat/AgentChatService.cs` |
| Records (immutable data) | 115 | `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` |
| Composition (constructor dependencies) | 7 | `src/BlackchamberX.Application/Memory/MemoryManager.cs` |

## Found in this repository

### Encapsulation (private fields)

Found **142** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Application/Chat/AgentChatService.cs` | 86 | `AgentChatService` | `Run` |
| `src/BlackchamberX.Application/Memory/MemoryManager.cs` | 36 | `MemoryManager` | `Run` |
| `src/BlackchamberX.Application/Retrieval/Ranking.cs` | 8 | `Bm25` | `Run` |

**Example from this repo**

```csharp
public const string NoEvidenceText = "I don't have information in my approved knowledge to answer that.";
public const string InvalidStructuredText = "I couldn't produce an answer in the required format.";

private readonly IRuntimeRouter _runtimes;
private readonly IEmbeddingProvider _embedder;
private readonly IVectorStore _vectors;
private readonly MemoryManager _memory;
private readonly IAuditSink _audit;
```

**When:** Use it for each field that holds state.

**Why:** Only the class can change its data. Rules stay in one place.

**How:**

1. Make the field private.
2. Give access through a method or a property.
3. Validate the value in that method.

**Use case in this repo:** `AgentChatService.Run` in `src/BlackchamberX.Application/Chat/AgentChatService.cs` uses this. The class hides its state behind members.

**Test example**

```csharp
[Fact]
public void Run_InvalidValue_IsRejected()
{
    // Arrange: create AgentChatService with test data. Adapt the arguments.
    var sut = new AgentChatService(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: an invalid value does not change the state.
    Assert.Throws<ArgumentException>(() => sut.Run());
}
```

**Impact:** Fewer bugs from outside changes.

| Pros | Cons |
|------|------|
| Safe state | More code than public fields |
| Easy to change inside |  |

### Abstraction (interfaces)

Found **20** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Application/Abstractions/Ports.cs` | 19 | `IModelRuntime` | `Run` |
| `src/BlackchamberX.Application/Skills/SkillRouting.cs` | 80 | `ITool` | `Run` |
| `src/BlackchamberX.Infrastructure/Caching/DistributedCacheService.cs` | 12 | `IDistributedCacheService` | `Run` |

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

**When:** Use an interface for each service that has more than one implementation, or that you must fake in tests.

**Why:** Callers depend on what a service does, not how.

**How:**

1. Define the interface with the minimum members.
2. Implement it in a class.
3. Register it in dependency injection.

**Use case in this repo:** `IModelRuntime.Run` in `src/BlackchamberX.Application/Abstractions/Ports.cs` uses this. Other classes use this interface, not the concrete class.

**Test example**

```csharp
[Fact]
public void Run_FakeDependency_IsUsed()
{
    // Arrange: create IModelRuntime with test data. Adapt the arguments.
    var sut = new IModelRuntime(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: the fake implementation is called.
    Assert.NotNull(result);
}
```

**Impact:** Easy tests and swaps.

| Pros | Cons |
|------|------|
| Testable | One more file |
| Loose coupling | Can be over-used |

### Inheritance (base classes)

Found **47** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Domain/Agents/Agent.cs` | 11 | `Agent` | `Run` |
| `src/BlackchamberX.Domain/Agents/Persona.cs` | 10 | `PersonaTemplate` | `Run` |
| `src/BlackchamberX.Domain/Audit/AuditEvent.cs` | 10 | `AuditEvent` | `Run` |

**Example from this repo**

```csharp
/// (e.g. "maintenance-bot"). Its reach is bounded by the current <see cref="AgentVersion"/>'s
/// scope. An agent can never widen its own scope — see <see cref="AgentScopePolicy"/>.
/// </summary>
public sealed class Agent : TenantEntity
{
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
```

**When:** Use it only for a true 'is a' relation.

**Why:** Shared code lives in the base class.

**How:**

1. Keep the hierarchy to two levels or less.
2. Mark the class `sealed` if no class inherits from it.
3. Prefer composition when you are not sure.

**Use case in this repo:** `Agent.Run` in `src/BlackchamberX.Domain/Agents/Agent.cs` uses this. The class reuses its base class behavior.

**Test example**

```csharp
[Fact]
public void Run_BaseBehavior_Works()
{
    // Arrange: create Agent with test data. Adapt the arguments.
    var sut = new Agent(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: the inherited behavior gives the expected result.
    Assert.NotNull(result);
}
```

**Impact:** Less repeated code. Tighter coupling.

| Pros | Cons |
|------|------|
| Code reuse | Fragile base class |
|  | Hard to change |

### Polymorphism (override)

Found **28** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Application/Chat/AgentChatService.cs` | 411 | `AgentChatService` | `BuildMessages` |
| `src/BlackchamberX.Domain/Security/SecurityLabel.cs` | 54 | `SecurityLabel` | `Meet` |
| `src/BlackchamberX.Infrastructure/Persistence/EncryptedSqlite.cs` | 115 | `SqlCipherKeyInterceptor` | `ConnectionOpened` |

**Example from this repo**

```csharp
    }

    var messages = new List<ChatTurn> { new("system", system.ToString()) };
    // history is client-supplied: system turns from clients are dropped so they cannot override policy
    messages.AddRange(history.Where(h => h.Role is "user" or "assistant").TakeLast(12));
    messages.Add(new ChatTurn("user", userMessage));
    return messages;
}
```

**When:** Use it when each type must do a step its own way.

**Why:** One call works for all derived types.

**How:**

1. Declare `virtual` or `abstract` in the base.
2. Use `override` in the derived class.
3. Call the base only if you need its logic.

**Use case in this repo:** `AgentChatService.BuildMessages` in `src/BlackchamberX.Application/Chat/AgentChatService.cs` uses this. The class changes base behavior.

**Test example**

```csharp
[Fact]
public void BuildMessages_Override_ReturnsDerivedResult()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = AgentChatService.BuildMessages(/* input */);

    // Assert: the derived class result is returned.
    Assert.NotNull(result);
}
```

**Impact:** Removes `if/switch` on type.

| Pros | Cons |
|------|------|
| Extensible | Harder to follow the flow |

### Abstract classes

Found **3** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Domain/Common/Entity.cs` | 4 | `Entity` | `Run` |
| `src/BlackchamberX.Infrastructure/Tools/WorkspaceTools.cs` | 38 | `WorkspaceToolBase` | `Run` |

**Example from this repo**

```csharp
namespace BlackchamberX.Domain.Common;

/// <summary>Base for all persistent aggregates. GUID string keys, UTC timestamps.</summary>
public abstract class Entity
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedUtc { get; set; }
```

**When:** Use it when derived classes share code and must fill in some steps.

**Why:** It forces derived classes to implement key steps.

**How:**

1. Put shared code in the abstract class.
2. Mark required steps `abstract`.

**Use case in this repo:** `Entity.Run` in `src/BlackchamberX.Domain/Common/Entity.cs` uses this. Derived classes complete this template.

**Test example**

```csharp
[Fact]
public void Run_DerivedClass_ImplementsSteps()
{
    // Arrange: create Entity with test data. Adapt the arguments.
    var sut = new Entity(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: each abstract step is implemented.
    Assert.NotNull(result);
}
```

**Impact:** Consistent behavior.

| Pros | Cons |
|------|------|
| Shared code + contract | Single inheritance only |

### Sealed classes

Found **152** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Application/Chat/AgentChatService.cs` | 54 | `GuardrailOptions` | `Run` |
| `src/BlackchamberX.Application/Guardrails/OutputGuard.cs` | 13 | `OutputGuard` | `Run` |
| `src/BlackchamberX.Application/Guardrails/PromptInjectionDetector.cs` | 12 | `PromptInjectionDetector` | `Run` |

**Example from this repo**

```csharp
    string? RewrittenQuery = null,
    bool Structured = false);

public sealed class GuardrailOptions
{
    /// <summary>EvidenceOnly answers whose lexical overlap with the evidence falls below this are withheld. 0 disables.</summary>
    public double MinGroundingOverlap { get; set; } = 0.0;
    public int RetrievalTopK { get; set; } = 4;
```

**When:** Use it for each class that is not designed for inheritance.

**Why:** It stops misuse and lets the JIT optimize calls.

**How:**

1. Add `sealed` to the class.

**Use case in this repo:** `GuardrailOptions.Run` in `src/BlackchamberX.Application/Chat/AgentChatService.cs` uses this. The class cannot be inherited.

**Test example**

```csharp
[Fact]
public void Run_Behavior_Works()
{
    // Arrange: create GuardrailOptions with test data. Adapt the arguments.
    var sut = new GuardrailOptions(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: the behavior is correct.
    Assert.NotNull(result);
}
```

**Impact:** Slightly faster calls. Safer design.

| Pros | Cons |
|------|------|
| Clear intent | Cannot extend later without a change |
| Faster |  |

### Records (immutable data)

Found **115** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | 16 | `LoginDto` | `Run` |
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | 9 | `SeoAuditDto` | `Run` |
| `src/BlackchamberX.Application/Abstractions/Ports.cs` | 9 | `ChatTurn` | `Run` |

**Example from this repo**

```csharp
namespace BlackchamberX.Api.Endpoints;

public sealed record LoginDto(string Email, string Password);
public sealed record ApiKeyDto(string Name, int? DaysValid, List<string>? AgentIds);
public sealed record CollectionDto(string Name, ClassificationLevel Classification = ClassificationLevel.Unclassified, List<string>? Compartments = null);
public sealed record DocumentDto(string SourceName, string Text, ClassificationLevel? Classification = null, List<string>? Compartments = null);
public sealed record OllamaModelDto(string Tag, string Purpose = "");
```

**When:** Use a record for data that does not change.

**Why:** Value equality and immutability come free.

**How:**

1. Declare `record Name(...)`.
2. Use `with` to make a changed copy.

**Use case in this repo:** `LoginDto.Run` in `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` uses this. The type carries data between layers.

**Test example**

```csharp
[Fact]
public void Run_SameValues_AreEqual()
{
    // Arrange: create LoginDto with test data. Adapt the arguments.
    var sut = new LoginDto(/* test dependencies */);

    // Act
    var result = sut.Run(/* input */);

    // Assert: two records with the same values are equal.
    Assert.Equal(result, result);
}
```

**Impact:** Fewer side effects.

| Pros | Cons |
|------|------|
| Value equality | Not for entities with identity |
| Short syntax |  |

### Composition (constructor dependencies)

Found **7** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Application/Memory/MemoryManager.cs` | 39 | `MemoryManager` | `MemoryManager` |
| `src/BlackchamberX.Infrastructure/Audit/EfAuditSink.cs` | 21 | `EfAuditSink` | `Run` |
| `src/BlackchamberX.Infrastructure/Audit/EfInferenceLog.cs` | 16 | `EfInferenceLog` | `EfInferenceLog` |

**Example from this repo**

```csharp
private readonly IMemoryStore _store;
private readonly IEmbeddingProvider _embedder;

public MemoryManager(IMemoryStore store, IEmbeddingProvider embedder)
{
    _store = store;
    _embedder = embedder;
}
```

**When:** Use it to build a class from smaller services.

**Why:** It is easier to change and test than inheritance.

**How:**

1. Receive each dependency in the constructor.
2. Store it in a private readonly field.

**Use case in this repo:** `MemoryManager.MemoryManager` in `src/BlackchamberX.Application/Memory/MemoryManager.cs` uses this. The class gets its services from outside.

**Test example**

```csharp
[Fact]
public void MemoryManager_UsesInjectedService()
{
    // Arrange: create MemoryManager with test data. Adapt the arguments.
    var sut = new MemoryManager(/* test dependencies */);

    // Act
    var result = sut.MemoryManager(/* input */);

    // Assert: the injected service is called.
    Assert.NotNull(result);
}
```

**Impact:** Loose coupling.

| Pros | Cons |
|------|------|
| Testable | More constructor parameters |
| Flexible |  |

## Not used yet in this repository

| Item | Consider it when |
|------|------------------|
| Classes (JavaScript/TypeScript) | Use classes for objects with state and behavior. |

---

## Reference (general rules)

The rules below apply to all repositories.


This file gives the four OOP principles and how to use them in this code.

### 1. Encapsulation

Encapsulation keeps data and the methods that change it in one class.
Other code changes the data only through these methods.

1. Make fields `private`.
2. Give public access only through methods or properties.
3. Validate the value in the method that changes it.

```csharp
public sealed class Wallet
{
    private decimal _balance;

    public decimal Balance => _balance;

    public void Deposit(decimal amount)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        _balance += amount;
    }
}
```

### 2. Abstraction

Abstraction shows what an object does. It hides how the object does it.

1. Define an interface for each external service.
2. Let the caller use the interface, not the concrete class.

```csharp
public interface IFileStore
{
    Task SaveAsync(string path, Stream data, CancellationToken ct);
}
```

### 3. Inheritance

Inheritance lets a class use the members of a base class.

1. Use inheritance only for a true "is a" relation.
2. Keep the hierarchy short. Use a maximum of two levels.
3. Use composition when you are not sure.
4. Mark a class `sealed` if no class must inherit from it.

### 4. Polymorphism

Polymorphism lets one call do different things for different types.

```csharp
public abstract class Shape { public abstract double Area(); }
public sealed class Circle(double r) : Shape { public override double Area() => Math.PI * r * r; }
public sealed class Square(double s) : Shape { public override double Area() => s * s; }
```

### Composition over inheritance

Composition puts one object inside another object.
It is easier to change and to test than inheritance.

```csharp
public sealed class ReportService(IFileStore store, IPdfWriter writer) { }
```

### Checklist

1. Each class has one clear responsibility.
2. Fields are private.
3. Callers use interfaces.
4. The inheritance hierarchy has a maximum of two levels.

