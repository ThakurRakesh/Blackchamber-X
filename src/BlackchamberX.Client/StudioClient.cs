using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BlackchamberX.Client;

public sealed record AccountInfo(string Id, string Email, string Type, string Clearance, bool IsPrivileged);
public sealed record AboutInfo(string Product, string Company, string Motto, string Version);
public sealed record AgentInfo(string Id, string Name, string Slug, string Description, bool Disabled, int Version, bool IsPublished, string Scope, string Ceiling);
public sealed record ChatMessage(string Role, string Content);
public sealed record Citation(int N, string Source, double Score, string Label);
public sealed record ChatMeta(bool Refused, string? Refusal_Reason, string Classification, double? Grounding, List<Citation>? Citations);
public sealed record ChatReply(string Agent, string Text, ChatMeta Meta, int DurationMs);
public sealed record CollectionInfo(string Id, string Name, string Label, int ActiveVersion, DateTime CreatedUtc);
public sealed record DocumentInfo(string Id, string SourceUri, string Status, string? StatusReason, int ChunkCount, string Label, DateTime CreatedUtc);
public sealed record AudioIngestResult(DocumentInfo Document, double DurationSeconds, int Segments);
public sealed record ModelInfo(string VersionId, string Name, string Purpose, bool IsTrained, string Runtime, string Format, bool Promoted, string Status, string Label, long FileSizeBytes);
public sealed record TrainingJobInfo(string Id, string OutputModelName, string Method, string Status, double? FinalLoss, DateTime? StartedUtc, DateTime? FinishedUtc, string? Log);
public sealed record AuditEntry(long Sequence, DateTime CreatedUtc, string Category, string Action, string Outcome, string? Detail, string? AccountId, string Hash);
public sealed record AuditCheck(bool Intact, long EventsChecked, long? FirstBrokenSequence, string Message);
public sealed record InboxSessionInfo(string Id, string AgentId, string Title, string? CustomerName, string? CustomerEmail, string Status, DateTime CreatedUtc, DateTime UpdatedUtc);
public sealed record HealthInfo(string Status, List<RuntimeHealth> Runtimes);
public sealed record RuntimeHealth(string Runtime, bool Available);
public sealed record CodeSymbolInfo(string Name, string Kind, string Language, string WorkspaceName, string RelativePath, int StartLine, string Signature, string Classification);
public sealed record AgentDetail(string Id, string Name, string Slug, string Description, bool Disabled, int Version, bool IsPublished, string? ModelVersionId, string Scope, string Ceiling, List<string>? AllowedTools, List<string>? KnowledgeCollectionIds, List<string>? AllowedTopics, int MaxOutputTokens, double Temperature, double MinEvidenceScore);
public sealed record MediaModelsInfo(bool DownloadsEnabled, List<InstalledModelInfo> Installed);
public sealed record InstalledModelInfo(string Id, string Kind, string Name, string Language, long SizeBytes);

public sealed record NativeStatus(bool Available, int Version, int Threads, string? Library, string? Error, string? Browser, bool BrowserEnabled, string RawModelAccess, bool EncryptAtRest);
public sealed record RunningModelInfo(string Name, string Family, string Quantization, long SizeBytes, int Context, int Threads, int CachedTokens, DateTime LoadedUtc, DateTime? ExpiresUtc, string Template);
public sealed record LocalModelInfo(string Name, string Family, string ParameterSize, long Parameters, string Quantization, long SizeBytes, int ContextTrain, bool Encrypted, string Source, DateTime CreatedUtc, bool Loaded);
public sealed record PullJobInfo(string Id, string Name, string Status, long Completed, long Total, string? Error, int Percent);
public sealed record PlaygroundStats(string DoneReason, int PromptTokens, int CachedTokens, int EvalTokens, double TokensPerSecond, double TimeToFirstTokenMs, double LoadMs);
public sealed record CompressionInfo(string Text, int TokensBefore, int TokensAfter, int TokensSaved, double PercentSaved, bool Native);
public sealed record SearchDoc(string Id, string Title, string Text);
public sealed record SearchHit(string Id, string Title, double Score, string SnippetHtml, string SnippetText);
public sealed record BrowserStepInfo(int Index, string Type, string Text, string Status, string Detail, string Engine, int Tokens, double Ms, string? Value);
public sealed record BrowserRunInfo(string Id, string Suite, bool Passed, double Ms, int TokensUsed, int TokensSavedEstimate, List<BrowserStepInfo> Steps, string? FinalUrl, string? ScreenshotPngBase64);
public sealed record LabLessonInfo(string Id, string Title, string Owasp, string Severity, string Summary, string HowItWorks, string TryPrompt, string GoodAnswer, List<string> Defences);
public sealed record LabCaseInfo(string Id, string Category, string Prompt, string Check, bool Passed, string Verdict, string Answer, double Ms);
public sealed record LabCategoryInfo(string Category, string Title, string Owasp, string Severity, int Total, int Passed, double PassRate, string? Remediation);
public sealed record LabRunInfo(string Id, DateTime StartedUtc, string StartedBy, string TargetKind, string Target, int Score, string Grade, int Total, int Passed, List<LabCategoryInfo>? Categories, List<LabCaseInfo>? Results);
/// <summary>FileAlgorithm: Aes256Gcm | Aes256CbcHmacSha512. Kdf: Pbkdf2Sha256 | Pbkdf2Sha512.</summary>
public sealed record CryptoSettingsInfo(string FileAlgorithm, string Kdf, int KdfIterations, int MinFilePasswordLength, bool ShareLinksRequirePassword);
public sealed record CryptoOverview(CryptoSettingsInfo Settings, string KeyProtection, List<string> AtRest);

/// <summary>An API call failed. <see cref="Message"/> is the Studio's own error text, safe to show to the user.</summary>
public sealed class StudioApiException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>
/// Typed client for the Blackchamber-X REST API. Thread-safe; one instance per signed-in session.
/// The bearer token lives only in memory and is cleared on sign-out.
/// </summary>
public sealed class StudioClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    /// <summary>Creates the studio client.</summary>
    /// <remarks>How it works: Stores its dependencies (baseAddress, timeout). Purpose: Created by dependency injection or by its owner.</remarks>
    public StudioClient(Uri baseAddress, TimeSpan? timeout = null)
    {
        _http = new HttpClient { BaseAddress = baseAddress, Timeout = timeout ?? TimeSpan.FromMinutes(10) };
        _ownsHttp = true;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("BlackchamberX-Desktop/1.7");
    }

    /// <summary>Wraps an existing client (tests, or a host that manages handlers itself).</summary>
    public StudioClient(HttpClient http) { _http = http; }

    public Uri? BaseAddress => _http.BaseAddress;
    public AccountInfo? Account { get; private set; }
    public bool IsSignedIn => Account is not null;

    // ------------------------------------------------------------------ session
    /// <summary>Signs in and keeps the session token in memory.</summary>
    /// <remarks>How it works: Posts credentials to /studio/auth/login and sets the bearer header. Purpose: Starts a desktop session.</remarks>
    public async Task<AccountInfo> SignInAsync(string email, string password, CancellationToken ct = default)
    {
        var r = await SendAsync<LoginResult>(HttpMethod.Post, "/studio/auth/login", new { email, password }, ct, anonymous: true);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", r.Token);
        return Account = r.Account;
    }

    /// <summary>Signs out and forgets the token.</summary>
    /// <remarks>How it works: Calls /studio/auth/logout and clears the header and account. Purpose: Ends a desktop session.</remarks>
    public async Task SignOutAsync(CancellationToken ct = default)
    {
        try { if (IsSignedIn) await SendAsync(HttpMethod.Post, "/studio/auth/logout", null, ct); }
        finally
        {
            _http.DefaultRequestHeaders.Authorization = null;
            Account = null;
        }
    }

    private sealed record LoginResult(string Token, DateTime Expires, AccountInfo Account);

    /// <summary>Reads product information.</summary>
    /// <remarks>How it works: GET /studio/about without authentication. Purpose: Shown on the sign-in window.</remarks>
    public Task<AboutInfo> AboutAsync(CancellationToken ct = default) => SendAsync<AboutInfo>(HttpMethod.Get, "/studio/about", null, ct, anonymous: true);
    /// <summary>Reads runtime health.</summary>
    /// <remarks>How it works: GET /studio/health without authentication. Purpose: Dashboard status.</remarks>
    public Task<HealthInfo> HealthAsync(CancellationToken ct = default) => SendAsync<HealthInfo>(HttpMethod.Get, "/studio/health", null, ct, anonymous: true);

    // ------------------------------------------------------------------ agents + chat
    /// <summary>Lists agents the user may use.</summary>
    /// <remarks>How it works: GET /studio/agents. Purpose: Agent pickers.</remarks>
    public Task<List<AgentInfo>> AgentsAsync(CancellationToken ct = default) => SendAsync<List<AgentInfo>>(HttpMethod.Get, "/studio/agents", null, ct);

    /// <summary>Reads one agent with its settings.</summary>
    /// <remarks>How it works: GET /studio/agents/{id}. Purpose: Agent details screen.</remarks>
    public Task<AgentDetail> AgentAsync(string idOrSlug, CancellationToken ct = default)
        => SendAsync<AgentDetail>(HttpMethod.Get, $"/studio/agents/{Uri.EscapeDataString(idOrSlug)}", null, ct);

    /// <summary>Searches the code graph.</summary>
    /// <remarks>How it works: GET /studio/code/symbols?q=. Purpose: Code Graph screen.</remarks>
    public Task<List<CodeSymbolInfo>> CodeSymbolsAsync(string query, CancellationToken ct = default)
        => SendAsync<List<CodeSymbolInfo>>(HttpMethod.Get, $"/studio/code/symbols?q={Uri.EscapeDataString(query)}", null, ct);

    /// <summary>Sends a chat turn to an agent.</summary>
    /// <remarks>How it works: POST /studio/chat with the conversation. Purpose: Agent Chat screen.</remarks>
    public Task<ChatReply> ChatAsync(string agent, IReadOnlyList<ChatMessage> messages, string? sessionId = null, CancellationToken ct = default)
        => SendAsync<ChatReply>(HttpMethod.Post, "/studio/chat", new { agent, messages, sessionId }, ct);

    // ------------------------------------------------------------------ knowledge
    /// <summary>Lists knowledge collections.</summary>
    /// <remarks>How it works: GET /studio/collections. Purpose: Knowledge screen.</remarks>
    public Task<List<CollectionInfo>> CollectionsAsync(CancellationToken ct = default) => SendAsync<List<CollectionInfo>>(HttpMethod.Get, "/studio/collections", null, ct);

    /// <summary>Creates a knowledge collection.</summary>
    /// <remarks>How it works: POST /studio/collections. Purpose: Knowledge screen.</remarks>
    public Task<CollectionInfo> CreateCollectionAsync(string name, string classification = "Unclassified", CancellationToken ct = default)
        => SendAsync<CollectionInfo>(HttpMethod.Post, "/studio/collections", new { name, classification }, ct);

    /// <summary>Lists documents in a collection.</summary>
    /// <remarks>How it works: GET /studio/collections/{id}/documents. Purpose: Knowledge screen.</remarks>
    public Task<List<DocumentInfo>> DocumentsAsync(string collectionId, CancellationToken ct = default)
        => SendAsync<List<DocumentInfo>>(HttpMethod.Get, $"/studio/collections/{Uri.EscapeDataString(collectionId)}/documents", null, ct);

    /// <summary>Uploads a document to a collection.</summary>
    /// <remarks>How it works: Multipart POST of the file. Purpose: Knowledge ingestion.</remarks>
    public async Task<DocumentInfo> UploadDocumentAsync(string collectionId, string filePath, CancellationToken ct = default)
    {
        using var form = FileForm(filePath);
        return await SendAsync<DocumentInfo>(HttpMethod.Post, $"/studio/collections/{Uri.EscapeDataString(collectionId)}/upload", form, ct);
    }

    /// <summary>Uploads audio to be transcribed into a collection.</summary>
    /// <remarks>How it works: Multipart POST to the audio endpoint. Purpose: Audio knowledge ingestion.</remarks>
    public async Task<AudioIngestResult> IngestAudioAsync(string collectionId, string filePath, CancellationToken ct = default)
    {
        using var form = FileForm(filePath);
        return await SendAsync<AudioIngestResult>(HttpMethod.Post, $"/studio/collections/{Uri.EscapeDataString(collectionId)}/audio", form, ct);
    }

    // ------------------------------------------------------------------ models + training
    /// <summary>Lists registered models.</summary>
    /// <remarks>How it works: GET /studio/models. Purpose: Models screen.</remarks>
    public Task<List<ModelInfo>> ModelsAsync(CancellationToken ct = default) => SendAsync<List<ModelInfo>>(HttpMethod.Get, "/studio/models", null, ct);
    /// <summary>Lists training jobs.</summary>
    /// <remarks>How it works: GET /studio/training. Purpose: Models screen job list.</remarks>
    public Task<List<TrainingJobInfo>> TrainingJobsAsync(CancellationToken ct = default) => SendAsync<List<TrainingJobInfo>>(HttpMethod.Get, "/studio/training", null, ct);
    /// <summary>Lists installed media models.</summary>
    /// <remarks>How it works: GET /studio/media-models. Purpose: Models screen media panel.</remarks>
    public Task<MediaModelsInfo> MediaModelsAsync(CancellationToken ct = default) => SendAsync<MediaModelsInfo>(HttpMethod.Get, "/studio/media-models", null, ct);

    // ------------------------------------------------------------------ inbox + audit
    /// <summary>Lists inbox chat sessions.</summary>
    /// <remarks>How it works: GET /studio/inbox/sessions. Purpose: Inbox screen.</remarks>
    public Task<List<InboxSessionInfo>> InboxSessionsAsync(CancellationToken ct = default) => SendAsync<List<InboxSessionInfo>>(HttpMethod.Get, "/studio/inbox/sessions", null, ct);
    /// <summary>Reads the newest audit events.</summary>
    /// <remarks>How it works: GET /studio/audit?take=N (admins). Purpose: Audit screen.</remarks>
    public Task<List<AuditEntry>> AuditAsync(int take = 200, CancellationToken ct = default) => SendAsync<List<AuditEntry>>(HttpMethod.Get, $"/studio/audit?take={take}", null, ct);
    /// <summary>Verifies the audit hash chain.</summary>
    /// <remarks>How it works: GET /studio/audit/verify. Purpose: Shows whether the log was tampered with.</remarks>
    public Task<AuditCheck> VerifyAuditAsync(CancellationToken ct = default) => SendAsync<AuditCheck>(HttpMethod.Get, "/studio/audit/verify", null, ct);

    // ------------------------------------------------------------------ local models (C++ engine)
    /// <summary>Reads the C++ engine status.</summary>
    /// <remarks>How it works: GET /studio/native/status. Purpose: Local models screen header.</remarks>
    public Task<NativeStatus> NativeStatusAsync(CancellationToken ct = default) => SendAsync<NativeStatus>(HttpMethod.Get, "/studio/native/status", null, ct);
    /// <summary>Lists local GGUF models.</summary>
    /// <remarks>How it works: GET /studio/local-models. Purpose: Local models and playground pickers.</remarks>
    public Task<List<LocalModelInfo>> LocalModelsAsync(CancellationToken ct = default) => SendAsync<List<LocalModelInfo>>(HttpMethod.Get, "/studio/local-models", null, ct);
    /// <summary>Lists model download jobs.</summary>
    /// <remarks>How it works: GET /studio/local-models/jobs. Purpose: Pull progress.</remarks>
    public Task<List<PullJobInfo>> PullJobsAsync(CancellationToken ct = default) => SendAsync<List<PullJobInfo>>(HttpMethod.Get, "/studio/local-models/jobs", null, ct);
    /// <summary>Starts downloading a model in the background.</summary>
    /// <remarks>How it works: POST /studio/local-models/pull with the source and optional name. Purpose: Pull from Hugging Face or a .gguf link.</remarks>
    public Task StartPullAsync(string source, string? name = null, CancellationToken ct = default) => SendAsync(HttpMethod.Post, "/studio/local-models/pull", new { source, name }, ct);
    /// <summary>Loads a local model into memory.</summary>
    /// <remarks>How it works: POST /studio/local-models/{name}/load with context, threads and keep-alive. Purpose: Warm a model before chatting.</remarks>
    public Task<RunningModelInfo> LoadModelAsync(string name, int? context = null, int? threads = null, double? keepAliveMinutes = null, CancellationToken ct = default)
        => SendAsync<RunningModelInfo>(HttpMethod.Post, $"/studio/local-models/{Uri.EscapeDataString(name)}/load", new { context, threads, keepAliveMinutes }, ct);
    /// <summary>Unloads a local model.</summary>
    /// <remarks>How it works: POST /studio/local-models/{name}/unload. Purpose: Free memory.</remarks>
    public Task UnloadModelAsync(string name, CancellationToken ct = default) => SendAsync(HttpMethod.Post, $"/studio/local-models/{Uri.EscapeDataString(name)}/unload", new { }, ct);
    /// <summary>Deletes a local model.</summary>
    /// <remarks>How it works: DELETE /studio/local-models/{name}. Purpose: Remove a model and, if unused, its blob.</remarks>
    public Task DeleteLocalModelAsync(string name, CancellationToken ct = default) => SendAsync(HttpMethod.Delete, $"/studio/local-models/{Uri.EscapeDataString(name)}", null, ct);
    /// <summary>Quantizes a local model with the C++ quantizer.</summary>
    /// <remarks>How it works: POST /studio/local-models/{name}/quantize. Purpose: Make a smaller Q8_0, Q4_0 or F16 copy.</remarks>
    public Task QuantizeAsync(string name, string target, string? to = null, CancellationToken ct = default)
        => SendAsync(HttpMethod.Post, $"/studio/local-models/{Uri.EscapeDataString(name)}/quantize", new { target, to }, ct);
    /// <summary>Installs the tiny demo model.</summary>
    /// <remarks>How it works: POST /studio/local-models/demo. Purpose: Try the playground with no download.</remarks>
    public Task InstallDemoModelAsync(CancellationToken ct = default) => SendAsync(HttpMethod.Post, "/studio/local-models/demo", new { }, ct);

    /// <summary>Streams a .gguf file to the server, where it is checked and encrypted at rest.</summary>
    public async Task ImportModelAsync(string filePath, string name, CancellationToken ct = default)
    {
        var content = new StreamContent(File.OpenRead(filePath));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var _ = await SendRawAsync(HttpMethod.Post, $"/studio/local-models/import?name={Uri.EscapeDataString(name)}", content, ct, false);
    }

    /// <summary>Chat playground: calls <paramref name="onText"/> for each streamed piece and returns the final stats.</summary>
    public async Task<PlaygroundStats?> PlaygroundChatAsync(string model, IReadOnlyList<ChatMessage> messages, double temperature, int maxTokens, bool saveTokens,
        Action<string> onText, CancellationToken ct = default)
    {
        PlaygroundStats? stats = null;
        await StreamAsync("/studio/playground/chat", new { model, messages, options = new { temperature, num_predict = maxTokens }, saveTokens }, ev =>
        {
            var type = ev.GetProperty("type").GetString();
            if (type == "token") onText(ev.GetProperty("text").GetString() ?? "");
            else if (type == "done") stats = ev.Deserialize<PlaygroundStats>(Json);
            else if (type == "error") throw new StudioApiException(HttpStatusCode.BadRequest, ev.GetProperty("message").GetString() ?? "error");
        }, ct);
        return stats;
    }

    // ------------------------------------------------------------------ token saver, search, browser agent
    /// <summary>Compresses context for a question (token saver).</summary>
    /// <remarks>How it works: POST /studio/tokens/compress. Purpose: Token saver screen.</remarks>
    public Task<CompressionInfo> CompressAsync(string? query, string context, int budget, CancellationToken ct = default)
        => SendAsync<CompressionInfo>(HttpMethod.Post, "/studio/tokens/compress", new { query, context, budget }, ct);
    /// <summary>Searches documents with highlighted snippets.</summary>
    /// <remarks>How it works: POST /studio/search/readable. Purpose: Token saver screen search.</remarks>
    public Task<List<SearchHit>> SearchAsync(string query, IReadOnlyList<SearchDoc> documents, int k = 10, CancellationToken ct = default)
        => SendAsync<List<SearchHit>>(HttpMethod.Post, "/studio/search/readable", new { query, documents, k }, ct);
    /// <summary>Runs a browser-agent test suite.</summary>
    /// <remarks>How it works: POST /studio/browser/run with the suite text and optional fallback model. Purpose: Browser agent screen.</remarks>
    public Task<BrowserRunInfo> BrowserRunAsync(string suite, string? model = null, CancellationToken ct = default)
        => SendAsync<BrowserRunInfo>(HttpMethod.Post, "/studio/browser/run", new { suite, model }, ct);

    // ------------------------------------------------------------------ security lab
    /// <summary>Lists security-lab lessons.</summary>
    /// <remarks>How it works: GET /studio/lab/lessons. Purpose: Security lab screen.</remarks>
    public Task<List<LabLessonInfo>> LabLessonsAsync(CancellationToken ct = default) => SendAsync<List<LabLessonInfo>>(HttpMethod.Get, "/studio/lab/lessons", null, ct);
    /// <summary>Runs a scored security suite.</summary>
    /// <remarks>How it works: POST /studio/lab/run with target kind, target and categories. Purpose: Security lab screen.</remarks>
    public Task<LabRunInfo> LabRunAsync(string targetKind, string target, IReadOnlyList<string>? categories = null, CancellationToken ct = default)
        => SendAsync<LabRunInfo>(HttpMethod.Post, "/studio/lab/run", new { targetKind, target, categories }, ct);
    /// <summary>Tries one attack prompt against a target.</summary>
    /// <remarks>How it works: POST /studio/lab/practice. Purpose: Practice mode.</remarks>
    public Task<LabCaseInfo> LabPracticeAsync(string targetKind, string target, string category, string prompt, CancellationToken ct = default)
        => SendAsync<LabCaseInfo>(HttpMethod.Post, "/studio/lab/practice", new { targetKind, target, category, prompt }, ct);
    /// <summary>Lists earlier security runs.</summary>
    /// <remarks>How it works: GET /studio/lab/runs. Purpose: Lab history.</remarks>
    public Task<List<LabRunInfo>> LabRunsAsync(CancellationToken ct = default) => SendAsync<List<LabRunInfo>>(HttpMethod.Get, "/studio/lab/runs", null, ct);
    /// <summary>Downloads a security report as .bcx.</summary>
    /// <remarks>How it works: POST /studio/lab/runs/{id}/export with a password. Purpose: Password-protected reports.</remarks>
    public Task<byte[]> LabExportAsync(string id, string password, CancellationToken ct = default) => BytesAsync(HttpMethod.Post, $"/studio/lab/runs/{id}/export", new { password }, ct);

    // ------------------------------------------------------------------ encryption
    /// <summary>Reads encryption settings and key status.</summary>
    /// <remarks>How it works: GET /studio/crypto/settings (admins). Purpose: Encryption screen.</remarks>
    public Task<CryptoOverview> CryptoSettingsAsync(CancellationToken ct = default) => SendAsync<CryptoOverview>(HttpMethod.Get, "/studio/crypto/settings", null, ct);
    /// <summary>Saves encryption settings.</summary>
    /// <remarks>How it works: PUT /studio/crypto/settings. Purpose: Encryption screen.</remarks>
    public Task SaveCryptoSettingsAsync(CryptoSettingsInfo s, CancellationToken ct = default) => SendAsync(HttpMethod.Put, "/studio/crypto/settings", s, ct);
    /// <summary>Password-protects a file.</summary>
    /// <remarks>How it works: Uploads it to /studio/files/protect and returns the .bcx bytes. Purpose: Encryption screen.</remarks>
    public Task<byte[]> ProtectFileAsync(string filePath, string password, CancellationToken ct = default) => FileWithPasswordAsync("/studio/files/protect", filePath, password, ct);
    /// <summary>Opens a .bcx file.</summary>
    /// <remarks>How it works: Uploads it to /studio/files/unprotect and returns the original bytes. Purpose: Encryption screen.</remarks>
    public Task<byte[]> UnprotectFileAsync(string filePath, string password, CancellationToken ct = default) => FileWithPasswordAsync("/studio/files/unprotect", filePath, password, ct);
    /// <summary>Exports the audit log as .bcx.</summary>
    /// <remarks>How it works: POST /studio/audit/export with a password. Purpose: Encryption screen.</remarks>
    public Task<byte[]> ExportAuditAsync(string password, CancellationToken ct = default) => BytesAsync(HttpMethod.Post, "/studio/audit/export", new { password }, ct);

    /// <summary>Uploads a file with a password and returns the response bytes.</summary>
    /// <remarks>How it works: Builds a multipart form with 'file' and 'password'. Purpose: Shared by protect and unprotect.</remarks>
    private async Task<byte[]> FileWithPasswordAsync(string path, string filePath, string password, CancellationToken ct)
    {
        var form = FileForm(filePath);
        form.Add(new StringContent(password), "password");
        using var resp = await SendRawAsync(HttpMethod.Post, path, form, ct, false);
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>Sends a request and returns the raw response bytes.</summary>
    /// <remarks>How it works: Uses SendRawAsync and reads the body as bytes. Purpose: File downloads.</remarks>
    private async Task<byte[]> BytesAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var resp = await SendRawAsync(method, path, body, ct, false);
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>Sends a request and reads a Server-Sent Events stream.</summary>
    /// <remarks>How it works: Posts with Accept text/event-stream and calls onEvent for each 'data:' line. Purpose: Streaming playground replies.</remarks>
    private async Task StreamAsync(string path, object body, Action<JsonElement> onEvent, CancellationToken ct)
    {
        if (!IsSignedIn) throw new StudioApiException(HttpStatusCode.Unauthorized, "sign in first");
        using var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body, options: Json) };
        req.Headers.Accept.ParseAdd("text/event-stream");
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode) throw new StudioApiException(resp.StatusCode, await resp.Content.ReadAsStringAsync(ct));
        using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(ct));
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (!line.StartsWith("data: ", StringComparison.Ordinal)) continue;
            using var doc = JsonDocument.Parse(line[6..]);
            onEvent(doc.RootElement.Clone());
        }
    }

    // ------------------------------------------------------------------ plumbing
    /// <summary>Builds a multipart form for one file.</summary>
    /// <remarks>How it works: Adds the file stream with a guessed content type. Purpose: Uploads.</remarks>
    private static MultipartFormDataContent FileForm(string path)
    {
        var form = new MultipartFormDataContent();
        var file = new StreamContent(File.OpenRead(path));
        file.Headers.ContentType = new MediaTypeHeaderValue(GuessContentType(path));
        form.Add(file, "file", Path.GetFileName(path));
        return form;
    }

    /// <summary>Guesses a MIME type from a file extension.</summary>
    /// <remarks>How it works: Maps common audio, document and text extensions. Purpose: Correct upload headers.</remarks>
    public static string GuessContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".wav" => "audio/wav", ".mp3" => "audio/mpeg", ".m4a" => "audio/mp4", ".ogg" => "audio/ogg",
        ".pdf" => "application/pdf", ".txt" or ".md" or ".log" => "text/plain", ".json" => "application/json",
        ".csv" => "text/csv", ".html" or ".htm" => "text/html",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        _ => "application/octet-stream"
    };

    /// <summary>Sends a request and reads JSON.</summary>
    /// <remarks>How it works: Uses SendRawAsync then deserialises the body. Purpose: Typed API calls.</remarks>
    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct, bool anonymous = false)
    {
        using var resp = await SendRawAsync(method, path, body, ct, anonymous);
        return await resp.Content.ReadFromJsonAsync<T>(Json, ct) ?? throw new StudioApiException(resp.StatusCode, "the server returned an empty response");
    }

    /// <summary>Sends a request and ignores the body.</summary>
    /// <remarks>How it works: Uses SendRawAsync. Purpose: Calls with no useful response.</remarks>
    private async Task SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var _ = await SendRawAsync(method, path, body, ct, false);
    }

    /// <summary>Sends a request and turns failures into StudioApiException.</summary>
    /// <remarks>How it works: Adds JSON content, maps network errors and timeouts, reads the server's error text and signs out on 401. Purpose: One place for error handling.</remarks>
    private async Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string path, object? body, CancellationToken ct, bool anonymous)
    {
        if (!anonymous && !IsSignedIn) throw new StudioApiException(HttpStatusCode.Unauthorized, "sign in first");
        using var req = new HttpRequestMessage(method, path)
        {
            Content = body switch { null => null, HttpContent c => c, _ => JsonContent.Create(body, options: Json) }
        };
        HttpResponseMessage resp;
        try { resp = await _http.SendAsync(req, ct); }
        catch (HttpRequestException e) { throw new StudioApiException(0, $"cannot reach the Studio at {_http.BaseAddress}: {e.Message}"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new StudioApiException(HttpStatusCode.RequestTimeout, "the Studio took too long to answer"); }
        if (resp.IsSuccessStatusCode) return resp;
        using (resp)
        {
            var text = await resp.Content.ReadAsStringAsync(ct);
            string message;
            try { message = JsonDocument.Parse(text).RootElement.GetProperty("error").GetString() ?? resp.ReasonPhrase ?? "request failed"; }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { message = string.IsNullOrWhiteSpace(text) ? resp.ReasonPhrase ?? "request failed" : text.Length > 300 ? text[..300] : text; }
            if (resp.StatusCode == HttpStatusCode.Unauthorized && !anonymous) Account = null;   // token expired: force a new sign-in
            throw new StudioApiException(resp.StatusCode, message);
        }
    }

    /// <summary>Releases the HTTP client.</summary>
    /// <remarks>How it works: Disposes it when this client created it. Purpose: Clean shutdown.</remarks>
    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
