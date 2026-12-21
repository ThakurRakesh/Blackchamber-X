# Coding Standards: Blackchamber-X

This file uses code from branch `blackchamber-x` of this repository.
The generator scanned the code and found the examples below. Each example shows where, when, why, how, a test, the impact, and the pros and cons.
All text uses ASD-STE100 Simplified Technical English.

Code files scanned: 127. Languages: .cs (115), .xaml (12).

## Project settings

Projects with nullable reference types on: 1 of 8.

## Findings in this repository

| Check | Count | Example file |
|-------|-------|--------------|
| async void methods | 11 | `src/BlackchamberX.UI/LoginWindow.xaml.cs` |
| Blocking on tasks (.Result / .Wait()) | 12 | `src/BlackchamberX.Application/Chat/AgentChatService.cs` |
| Empty catch blocks | 17 | `src/BlackchamberX.Application/Structured/JsonSchemaValidator.cs` |
| Catch all exceptions | 25 | `src/BlackchamberX.Api/Endpoints/McpEndpoints.cs` |
| TODO / FIXME / HACK comments | 0 | - |
| Console.WriteLine in app code | 14 | `src/BlackchamberX.Cli/Program.cs` |
| Private fields without _ prefix | 0 | - |
| var (JavaScript) | 0 | - |

**Largest files**

| File | Lines |
|------|-------|
| `tests/BlackchamberX.Tests/ApiIntegrationTests.cs` | 776 |
| `tests/BlackchamberX.Tests/EngineTests.cs` | 567 |
| `src/BlackchamberX.Infrastructure/Native/Autograd.cs` | 474 |
| `src/BlackchamberX.Infrastructure/Workspace/MediaModels.cs` | 453 |
| `src/BlackchamberX.Infrastructure/Knowledge/CodeGraphService.cs` | 421 |

### async void methods

Found 11 time(s).

| File | Line | Method |
|------|------|--------|
| `src/BlackchamberX.UI/LoginWindow.xaml.cs` | 42 | `BtnSignIn_Click` |
| `src/BlackchamberX.UI/MainWindow.xaml.cs` | 58 | `RunAsync` |
| `src/BlackchamberX.UI/Views/AgentChatView.xaml.cs` | 59 | `TxtPrompt_KeyDown` |

**Example from this repo**

```csharp
    if (e.Key == Key.Enter) BtnSignIn_Click(sender, e);
}

private async void BtnSignIn_Click(object sender, RoutedEventArgs e)
{
    TxtError.Visibility = Visibility.Collapsed;
    if (!Uri.TryCreate(TxtServer.Text.Trim(), UriKind.Absolute, out var server) || server.Scheme is not ("http" or "https"))
    {
```

**Rule:** Use `async Task`. Use `async void` only for event handlers.

**Why:** Exceptions in async void crash the app.

**How to fix:** Change the return type to `Task` and await the call.

**Test example**

```csharp
[Fact]
public void BtnSignIn_Click_DoesNotThrow()
{
    // Arrange: create Settings with test data. Adapt the arguments.
    var sut = new Settings(/* test dependencies */);

    // Act
    var result = sut.BtnSignIn_Click(/* input */);

    // Assert: the method completes without an unhandled exception.
    Assert.NotNull(result);
}
```

**Impact:** Fewer crashes and clearer code.

| Pros of the fix | Cons of the fix |
|------|------|
| Safer, consistent code | Small refactor effort |

### Blocking on tasks (.Result / .Wait())

Found 12 time(s).

| File | Line | Method |
|------|------|--------|
| `src/BlackchamberX.Application/Chat/AgentChatService.cs` | 193 | `Refuse` |
| `src/BlackchamberX.Infrastructure/Native/GptModel.cs` | 181 | `SliceRows` |
| `src/BlackchamberX.Infrastructure/Workspace/MediaEngines.cs` | 33 | `Evict` |

**Example from this repo**

```csharp
    {
        var r = await InvokeToolAsync(req, route.Rule.Skill, req.UserMessage, effective, ct);
        if (r is null) continue;
        toolCalls.Add(new ToolCallRecord(r.Value.Tool, r.Value.Result.Success, r.Value.Result.Output));
        if (r.Value.Result.Success)
            evidence.Add(new RetrievedChunk($"tool:{r.Value.Tool}", r.Value.Result.Source, r.Value.Result.Output, 1.0, r.Value.Result.Label));
    }
}
```

**Rule:** Await the task.

**Why:** Blocking can deadlock the UI thread.

**How to fix:** Make the caller async and use `await`.

**Test example**

```csharp
[Fact]
public void Refuse_DoesNotThrow()
{
    // Arrange: create AgentChatService with test data. Adapt the arguments.
    var sut = new AgentChatService(/* test dependencies */);

    // Act
    var result = sut.Refuse(/* input */);

    // Assert: the method completes without an unhandled exception.
    Assert.NotNull(result);
}
```

**Impact:** Fewer crashes and clearer code.

| Pros of the fix | Cons of the fix |
|------|------|
| Safer, consistent code | Small refactor effort |

### Empty catch blocks

Found 17 time(s).

| File | Line | Method |
|------|------|--------|
| `src/BlackchamberX.Application/Structured/JsonSchemaValidator.cs` | 34 | `ExtractJson` |
| `src/BlackchamberX.Infrastructure/Persistence/EncryptedSqlite.cs` | 107 | `EnsureEncrypted` |
| `src/BlackchamberX.Infrastructure/Services/TrainingService.cs` | 107 | `UploadDatasetAsync` |

**Example from this repo**

```csharp
        var c = candidate[end - 1];
        if (c != '}' && c != ']') continue;
        try { return JsonNode.Parse(candidate[start..end]); }
        catch (JsonException) { }
    }
    return null;
}
```

**Rule:** Log or handle each exception.

**Why:** Empty catch hides errors.

**How to fix:** Log the exception. Show a clear message.

**Test example**

```csharp
[Fact]
public void ExtractJson_DoesNotThrow()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = JsonSchemaValidator.ExtractJson(/* input */);

    // Assert: the method completes without an unhandled exception.
    Assert.NotNull(result);
}
```

**Impact:** Fewer crashes and clearer code.

| Pros of the fix | Cons of the fix |
|------|------|
| Safer, consistent code | Small refactor effort |

### Catch all exceptions

Found 25 time(s).

| File | Line | Method |
|------|------|--------|
| `src/BlackchamberX.Api/Endpoints/McpEndpoints.cs` | 148 | `name` |
| `src/BlackchamberX.Api/Program.cs` | 65 | `Run` |
| `src/BlackchamberX.Application/Chat/AgentChatService.cs` | 340 | `Generate` |

**Example from this repo**

```csharp
        result = result
    });
}
catch (Exception ex)
{
    return Results.Json(new
    {
        jsonrpc = "2.0",
```

**Rule:** Catch only exceptions you can handle. Keep one global handler.

**Why:** Broad catches can hide real bugs.

**How to fix:** Catch a specific type, or rethrow after logging.

**Test example**

```csharp
[Fact]
public void name_DoesNotThrow()
{
    // Arrange: create McpEndpoints with test data. Adapt the arguments.
    var sut = new McpEndpoints(/* test dependencies */);

    // Act
    var result = sut.name(/* input */);

    // Assert: the method completes without an unhandled exception.
    Assert.NotNull(result);
}
```

**Impact:** Fewer crashes and clearer code.

| Pros of the fix | Cons of the fix |
|------|------|
| Safer, consistent code | Small refactor effort |

### Console.WriteLine in app code

Found 14 time(s).

| File | Line | Method |
|------|------|--------|
| `src/BlackchamberX.Cli/Program.cs` | 63 | `Print` |

**Example from this repo**

```csharp
private static int Print(string s, int code = 0)
{
    Console.WriteLine(s);
    return code;
}

private static byte[] RequireKey()
```

**Rule:** Use `ILogger`.

**Why:** Console output is lost in apps and services.

**How to fix:** Inject `ILogger<T>` and log with levels.

**Test example**

```csharp
[Fact]
public void Print_DoesNotThrow()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = Cli.Print(/* input */);

    // Assert: the method completes without an unhandled exception.
    Assert.NotNull(result);
}
```

**Impact:** Fewer crashes and clearer code.

| Pros of the fix | Cons of the fix |
|------|------|
| Safer, consistent code | Small refactor effort |

---

## Reference (general rules)

The rules below apply to all repositories.


These rules apply to all code in this repository.
C# rules come first. JavaScript and TypeScript rules follow.

### General rules

1. Keep the code simple. Do not write 1000 lines when 100 lines do the task.
2. Write one responsibility in one class.
3. Keep a method short. Try to keep it below 30 lines.
4. Give each name a clear meaning. Do not use abbreviations.
5. Do not repeat code. Move shared code into one method.
6. Use the standard library before you write new code.
7. Use in-house or free code before paid or restricted packages.

### C# naming

| Item | Style | Example |
|------|-------|---------|
| Class, record, struct | PascalCase | `InvoiceService` |
| Interface | `I` + PascalCase | `IInvoiceRepository` |
| Method | PascalCase verb | `CalculateTotal()` |
| Async method | ends with `Async` | `SaveAsync()` |
| Property | PascalCase | `CreatedOn` |
| Local variable, parameter | camelCase | `invoiceId` |
| Private field | `_` + camelCase | `_logger` |
| Constant | PascalCase | `MaxRetryCount` |

### C# rules

1. Turn on nullable reference types (`<Nullable>enable</Nullable>`).
2. Use `async` and `await` for all I/O. Do not use `.Result` or `.Wait()`.
3. Pass a `CancellationToken` to each async method that can take a long time.
4. Use dependency injection. Do not use `new` for services.
5. Use `record` for data that does not change.
6. Use `using` or `await using` for each `IDisposable` object.
7. Catch only the exceptions that you can handle.
8. Log each exception with structured logging. Do not log secrets.
9. Validate all input at the boundary (API, UI, file).
10. Write XML doc comments on public types and methods.

### Error handling

1. Do not let the app crash. Add a global exception handler.
2. Show a clear message to the user when an error occurs.
3. Return `ProblemDetails` from APIs for errors.
4. Use the Result pattern for expected failures. Use exceptions for unexpected failures.

### JavaScript and TypeScript

1. Use TypeScript with `strict` mode when possible.
2. Use `const` by default. Use `let` only when the value changes.
3. Do not use `var`.
4. Use `async` and `await`. Do not chain long `.then()` calls.
5. Use camelCase for variables and functions. Use PascalCase for components and classes.

### UI rules

1. Make each screen fit phones, tablets, desktops, and screens up to 8K.
2. Give each screen a Back button and a Home button.
3. Make the phone Back button go to the previous screen. It must not close the app.
4. Do not close a screen automatically.
5. Show the hand cursor on each clickable item.
6. Show a loader while a process runs. Remove the loader when the process stops.

### Tests

1. Write unit tests for business logic.
2. Write tests that start the app and check that it does not crash.
3. Name a test `Method_Condition_Result`. Example: `Save_EmptyName_ReturnsError`.
4. Use the Arrange, Act, Assert layout.

