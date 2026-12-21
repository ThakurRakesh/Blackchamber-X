# AI Models in .NET: Blackchamber-X

This file uses code from branch `blackchamber-x` of this repository.
The generator scanned the code and found the examples below. Each example shows where, when, why, how, a test, the impact, and the pros and cons.
All text uses ASD-STE100 Simplified Technical English.

Code files scanned: 127. Languages: .cs (115), .xaml (12).

## Summary

| Item | Found | Main file |
|------|-------|-----------|
| Ollama (local model server) | 76 | `src/BlackchamberX.Api/Endpoints/CompatEndpoints.cs` |
| LLamaSharp / llama.cpp | 19 | `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` |
| OpenAI-compatible HTTP API | 11 | `src/BlackchamberX.Api/Endpoints/CompatEndpoints.cs` |

## Found in this repository

### Ollama (local model server)

Found **76** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Endpoints/CompatEndpoints.cs` | 12 | `CompatEndpoints` | `Run` |
| `src/BlackchamberX.Api/Endpoints/StudioEndpoints.cs` | 20 | `OllamaModelDto` | `Run` |
| `src/BlackchamberX.Api/Program.cs` | 36 | `Program` | `Run` |

**Example from this repo**

```csharp
/// <summary>
/// Drop-in endpoints so existing tools can talk to Studio agents:
/// Ollama (/api/chat, /api/generate, /api/tags, /api/show, /api/embed, /api/embeddings, /api/ps, /api/version)
/// and OpenAI / LM Studio (/v1/models, /v1/chat/completions, /v1/completions, /v1/embeddings).
/// The "model" field names an AGENT (its slug). Every call goes through the governed pipeline:
/// answers are scope-checked and DLP-filtered before any byte is streamed, then streamed in chunks.
/// </summary>
```

**When:** Use Ollama for free, offline local models.

**Why:** No cloud cost and no data leaves the machine.

**How:**

1. Install Ollama and pull a model.
2. Point the client to http://localhost:11434.
3. Handle 'server not running' errors.

**Use case in this repo:** `CompatEndpoints.Run` in `src/BlackchamberX.Api/Endpoints/CompatEndpoints.cs` uses this. The app talks to a local Ollama server.

**Test example**

```csharp
[Fact]
public void Run_ServerDown_ShowsError()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = CompatEndpoints.Run(/* input */);

    // Assert: a clear error shows when the server is down.
    Assert.NotNull(result);
}
```

**Impact:** Offline AI.

| Pros | Cons |
|------|------|
| Free | Needs local resources |
| Private |  |

### LLamaSharp / llama.cpp

Found **19** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` | 128 | `WorkspaceEndpoints` | `MapWorkspaceEndpoints` |
| `src/BlackchamberX.Infrastructure/Inspection/ArtifactInspector.cs` | 55 | `ArtifactInspector` | `Inspect` |
| `src/BlackchamberX.Infrastructure/Runtime/ModelValidator.cs` | 36 | `ModelValidator` | `ValidateAsync` |

**Example from this repo**

```csharp
    await mm.DeleteAsync(ctx.Principal(), id, ctx.RequestAborted);
    return Results.NoContent();
});
// raw upload so multi-GB models stream straight to disk: POST ?kind=Image&fileName=model.gguf
g.MapPost("/media-models/import", async (HttpContext ctx, MediaModelKind kind, string fileName, string? name, MediaModelManager mm) =>
{
    var p = ctx.Principal();
    if (!p.IsPrivileged) throw StudioException.Forbidden("only an administrator can import models");
```

**When:** Use it to run GGUF models inside the process.

**Why:** No separate server.

**How:**

1. Load the model once.
2. Reuse the context.
3. Dispose on exit.

**Use case in this repo:** `WorkspaceEndpoints.MapWorkspaceEndpoints` in `src/BlackchamberX.Api/Endpoints/WorkspaceEndpoints.cs` uses this. The app runs a model in-process.

**Test example**

```csharp
[Fact]
public void MapWorkspaceEndpoints_LoadModel_Works()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = WorkspaceEndpoints.MapWorkspaceEndpoints(/* input */);

    // Assert: the model loads.
    Assert.NotNull(result);
}
```

**Impact:** Offline, high memory.

| Pros | Cons |
|------|------|
| No server | Memory use |

### OpenAI-compatible HTTP API

Found **11** time(s) in this branch.

**Where (in this repo)**

| File | Line | Class | Method |
|------|------|-------|--------|
| `src/BlackchamberX.Api/Endpoints/CompatEndpoints.cs` | 13 | `CompatEndpoints` | `Run` |
| `src/BlackchamberX.Infrastructure/Services/AgentAdminService.cs` | 138 | `AgentAdminService` | `ResolveForChatAsync` |
| `src/BlackchamberX.UI/TutorialWindow.xaml.cs` | 173 | `TutorialWindow` | `Foreground` |

**Example from this repo**

```csharp
/// <summary>
/// Drop-in endpoints so existing tools can talk to Studio agents:
/// Ollama (/api/chat, /api/generate, /api/tags, /api/show, /api/embed, /api/embeddings, /api/ps, /api/version)
/// and OpenAI / LM Studio (/v1/models, /v1/chat/completions, /v1/completions, /v1/embeddings).
/// The "model" field names an AGENT (its slug). Every call goes through the governed pipeline:
/// answers are scope-checked and DLP-filtered before any byte is streamed, then streamed in chunks.
/// </summary>
public static class CompatEndpoints
```

**When:** Use it for an OpenAI-compatible server (local LM Studio or cloud).

**Why:** Many servers share this API.

**How:**

1. Put the base URL and key in config (`enc:`).
2. Set a timeout and retry.

**Use case in this repo:** `CompatEndpoints.Run` in `src/BlackchamberX.Api/Endpoints/CompatEndpoints.cs` uses this. The app calls an OpenAI-style endpoint.

**Test example**

```csharp
[Fact]
public void Run_Timeout_IsHandled()
{
    // Arrange: prepare the input. Adapt the arguments.

    // Act
    var result = CompatEndpoints.Run(/* input */);

    // Assert: a timeout returns a clear error.
    Assert.NotNull(result);
}
```

**Impact:** Flexible provider.

| Pros | Cons |
|------|------|
| Widely supported | Cloud cost if remote |

## Not used yet in this repository

| Item | Consider it when |
|------|------------------|
| Microsoft.Extensions.AI (IChatClient) | Use `IChatClient` for all chat model calls. |
| ONNX Runtime | Use ONNX Runtime for in-process models on mobile and desktop. |
| Semantic Kernel | Use it for agents with plugins and planners. |

---

## Reference (general rules)

The rules below apply to all repositories.


This file tells you how to call AI models (LLMs and embedding models) from .NET code.
Use local, free models first. Use a paid cloud model only as an optional switch.

NOTE: Package APIs change. Before you start, check the current version of each package on NuGet.

### 1. Select the model source

| Source | Cost | Network | Use it when |
|--------|------|---------|-------------|
| Ollama (local server) | Free | Offline | Default for desktop and server apps |
| ONNX Runtime GenAI (in-process) | Free | Offline | The app must run the model inside the process (mobile, no server) |
| LM Studio or another OpenAI-compatible local server | Free | Offline | You already run that server |
| OpenAI / Azure OpenAI | Paid | Online | Optional switch only, with user approval |

### 2. Use one abstraction: `IChatClient`

`Microsoft.Extensions.AI` gives one interface for all providers.
Write your code against `IChatClient`. Then you can change the provider in one place.

1. Add the package `Microsoft.Extensions.AI`.
2. Add a provider package. For Ollama, add `OllamaSharp`.
3. Register the client in dependency injection.

```csharp
using Microsoft.Extensions.AI;
using OllamaSharp;

builder.Services.AddChatClient(sp =>
    new OllamaApiClient(new Uri("http://localhost:11434/"), "llama3.2"))
    .UseFunctionInvocation()   // lets the model call your C# tools
    .UseLogging();             // logs each call (no secrets)
```

### 3. Send a prompt

```csharp
public sealed class SummaryService(IChatClient chat)
{
    public async Task<string> SummarizeAsync(string text, CancellationToken ct)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, "Write a summary in three short sentences."),
            new(ChatRole.User, text)
        ];

        ChatResponse response = await chat.GetResponseAsync(messages, cancellationToken: ct);
        return response.Text;
    }
}
```

### 4. Stream the answer

Stream the answer when the user waits for it. Show a loader until the first token arrives.

```csharp
await foreach (ChatResponseUpdate update in chat.GetStreamingResponseAsync(messages, cancellationToken: ct))
{
    output.Append(update.Text);
}
```

### 5. Get structured output

Ask for a typed result. Do not parse free text by hand.

```csharp
public sealed record Invoice(string Number, decimal Total, DateOnly Date);

ChatResponse<Invoice> result = await chat.GetResponseAsync<Invoice>(
    $"Extract the invoice data from this text: {text}", cancellationToken: ct);

Invoice invoice = result.Result;
```

Validate the result. A model can return wrong values.

### 6. Let the model call your code (tools)

1. Write a normal C# method.
2. Give it a `[Description]`.
3. Add it to `ChatOptions.Tools`.

```csharp
[Description("Gets the stock quantity for a product code.")]
static int GetStock(string productCode) => inventory.Quantity(productCode);

var options = new ChatOptions { Tools = [AIFunctionFactory.Create(GetStock)] };
ChatResponse answer = await chat.GetResponseAsync("How many units of P-100 are in stock?", options, ct);
```

WARNING: A tool runs with the permissions of your app. Validate each argument. Do not give the model a tool that deletes data or sends money without a user confirmation step.

### 7. Embeddings and search (RAG)

Use embeddings to find text that has the same meaning.

```csharp
IEmbeddingGenerator<string, Embedding<float>> embedder =
    new OllamaApiClient(new Uri("http://localhost:11434/"), "nomic-embed-text");

ReadOnlyMemory<float> vector = await embedder.GenerateVectorAsync("refund policy", cancellationToken: ct);
```

Procedure:

1. Split each document into chunks (300 to 800 tokens).
2. Make one embedding for each chunk.
3. Store the vector and the chunk text (local database or vector store).
4. Make an embedding for the user question.
5. Find the nearest chunks (cosine similarity).
6. Send only those chunks to the chat model, with the question.

### 8. Run a model in the process (ONNX Runtime GenAI)

Use this for offline mobile and desktop apps without a model server.

1. Add `Microsoft.ML.OnnxRuntimeGenAI` (CPU) or the DirectML / CUDA variant.
2. Put the ONNX model folder in local app storage. Do not put it in the app package if it is large.
3. Load the model once. Keep it as a singleton.
4. Dispose the model when the app closes.

CAUTION: Large models use much memory. Check the free memory before you load a model on a phone.

### 9. Change the provider

Change only the registration. The rest of the code stays the same.

```csharp
// Optional paid switch. Read the key from an encrypted config value or an environment variable.
builder.Services.AddChatClient(sp =>
    new OpenAI.OpenAIClient(config["Ai:ApiKey"]).GetChatClient("gpt-4o-mini").AsIChatClient());
```

### 10. Rules

1. Keep API keys as `enc:` values or environment variables. Do not commit them.
2. Pass a `CancellationToken` to each call. Set a timeout.
3. Add retry with backoff for temporary failures.
4. Add rate limiting for each user.
5. Cache answers for prompts that repeat.
6. Do not send personal or secret data to a cloud model.
7. Put user text in the user message. Do not join it into the system prompt (prompt injection).
8. Log the model name, token count, and time. Do not log the prompt if it holds personal data.
9. Show a loader while the model works. Let the user cancel.
10. Write tests with a fake `IChatClient`. Do not call a real model in unit tests.

### Flow

```mermaid
flowchart LR
  U[User] --> UI[Screen + loader]
  UI --> S[Service]
  S --> C[IChatClient]
  C -->|default| O[Ollama / ONNX local]
  C -.->|optional switch| P[Cloud model]
  S --> T[C# tools]
  S --> V[Vector store]
```

