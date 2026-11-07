using System.Text.Json;
using CustomLLMStudio.Application.Abstractions;
using CustomLLMStudio.Application.Chat;
using CustomLLMStudio.Application.Guardrails;
using CustomLLMStudio.Application.Memory;
using CustomLLMStudio.Application.Skills;
using CustomLLMStudio.Infrastructure.Audit;
using CustomLLMStudio.Infrastructure.Knowledge;
using CustomLLMStudio.Infrastructure.Memory;
using CustomLLMStudio.Infrastructure.Native;
using CustomLLMStudio.Infrastructure.Persistence;
using CustomLLMStudio.Infrastructure.Plugins;
using CustomLLMStudio.Infrastructure.Retrieval;
using CustomLLMStudio.Infrastructure.Runtime;
using CustomLLMStudio.Infrastructure.Caching;
using CustomLLMStudio.Infrastructure.Security;
using CustomLLMStudio.Infrastructure.Storage;
using CustomLLMStudio.Infrastructure.Services;
using CustomLLMStudio.Infrastructure.Tools;
using CustomLLMStudio.Infrastructure.Training;
using CustomLLMStudio.Infrastructure.Workspace;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CustomLLMStudio.Infrastructure;

public sealed class BootstrapOptions
{
    public string OrganizationName { get; set; } = "🛡 ZARQEV TECHNOLOGIES";
    public string Motto { get; set; } = "Intelligence Innovation Beyond Limits";
    public string AdminEmail { get; set; } = string.Empty;
    /// <summary>Should be an enc: value (AES-256-GCM); see ConfigProtector.</summary>
    public string AdminPassword { get; set; } = string.Empty;
    public Domain.Security.ClassificationLevel AdminClearance { get; set; } = Domain.Security.ClassificationLevel.TopSecret;
    public List<string> AdminCompartments { get; set; } = new();
}

public static class ServiceCollectionExtensions
{
    /// <summary>Registers the whole Studio. Configuration lives under the "Studio" section.</summary>
    public static IServiceCollection AddStudio(this IServiceCollection services, IConfiguration configuration,
        Action<StudioBuilderOptions>? tweak = null)
    {
        var section = configuration.GetSection("Studio");
        var builderOptions = new StudioBuilderOptions();
        tweak?.Invoke(builderOptions);

        T Bind<T>(string name) where T : new()
        {
            var o = new T();
            section.GetSection(name).Bind(o);
            services.AddSingleton(o!.GetType(), o);
            return o;
        }

        var paths = new StudioPaths { DataDirectory = section["DataDirectory"] ?? "data" };
        services.AddSingleton(paths);
        Directory.CreateDirectory(paths.DataDirectory);

        var egress = Bind<EgressOptions>("Egress");
        var ollama = Bind<OllamaOptions>("Ollama");
        Bind<SoupOptions>("Soup");
        Bind<SecurityOptions>("Security");
        Bind<GuardrailOptions>("Guardrails");
        Bind<IngestionOptions>("Ingestion");
        Bind<BootstrapOptions>("Bootstrap");
        Bind<WorkspaceOptions>("Files");
        Bind<AnthropicOptions>("Anthropic");
        Bind<StorageOptions>("Storage");
        Bind<CacheOptions>("Cache");
        var media = Bind<MediaOptions>("Media");
        Bind<BotProtectionOptions>("BotProtection");
        _ = egress; _ = ollama;

        var dbPath = builderOptions.DatabasePath ?? Path.Combine(paths.DataDirectory, "studio.db");
        services.AddDbContext<StudioDbContext>(o => o.UseSqlite($"Data Source={dbPath}"));
        var workspaceDbPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath))!, "workspace.db");
        services.AddDbContext<WorkspaceDbContext>(o => o.UseSqlite($"Data Source={workspaceDbPath}"));

        // security primitives
        var keyRing = builderOptions.KeyRing ?? StudioKeyRing.LoadOrCreate(Path.Combine(paths.DataDirectory, "keys", "master.key"));
        services.AddSingleton(keyRing);
        services.AddSingleton<ICryptoProvider, AesGcmStreamingCrypto>();
        services.AddSingleton<ISecretProtector, AesGcmSecretProtector>();
        services.AddSingleton<IPasswordHasher, Argon2PasswordHasher>();
        services.AddSingleton<IEgressPolicy, EgressPolicy>();
        services.AddSingleton<IAuditSink, EfAuditSink>();
        services.AddSingleton<IInferenceLog, EfInferenceLog>();
        services.AddSingleton<PromptInjectionDetector>();
        services.AddSingleton<OutputGuard>();
        services.AddSingleton<RateLimiter>();
        services.AddSingleton<IDistributedCacheService, MemoryDistributedCacheService>();
        services.AddSingleton<IArtifactStorage, FileSystemArtifactStorage>();
        services.AddSingleton<BotProtectionService>();

        // runtimes and embeddings
        services.AddSingleton<NativeModelStore>();
        services.AddSingleton<NativeModelRuntime>();
        services.AddHttpClient<OllamaModelRuntime>();
        services.AddHttpClient<EmbeddingProvider>();
        services.AddSingleton<IModelRuntime>(sp => sp.GetRequiredService<NativeModelRuntime>());
        services.AddTransient<IModelRuntime>(sp => sp.GetRequiredService<OllamaModelRuntime>());
        services.AddHttpClient<AnthropicModelRuntime>();
        services.AddTransient<IModelRuntime>(sp => sp.GetRequiredService<AnthropicModelRuntime>());
        services.AddTransient<IRuntimeRouter, RuntimeRouter>();
        services.AddTransient<IEmbeddingProvider>(sp =>
        {
            var e = sp.GetRequiredService<EmbeddingProvider>();
            e.UseOllama = builderOptions.UseOllamaEmbeddings;
            return e;
        });
        services.AddSingleton<IModelValidator, ModelValidator>();

        // stores and pipelines
        services.AddScoped<IVectorStore, SqliteVectorStore>();
        services.AddScoped<IMemoryStore, SqliteMemoryStore>();
        services.AddScoped<IIngestionPipeline, IngestionPipeline>();
        services.AddSingleton<MediaModelManager>();
        services.AddHttpClient("media-models", c => { c.Timeout = Timeout.InfiniteTimeSpan; c.DefaultRequestHeaders.UserAgent.ParseAdd("CustomLLMStudio-ModelManager/1.6"); });
        services.AddSingleton<WhisperTranscriber>();
        services.AddSingleton<IAudioTranscriptionService, AudioTranscriptionService>();
        services.AddScoped<MemoryManager>();

        // skills / tools (routing table in reverse-skill format)
        var routingPath = builderOptions.RoutingTablePath ?? Path.Combine(AppContext.BaseDirectory, "Skills", "routing.json");
        var table = JsonSerializer.Deserialize<SkillRoutingTable>(File.ReadAllText(routingPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new SkillRoutingTable();
        services.AddSingleton(new SkillRouter(table));
        services.AddSingleton<ITool, DateTimeTool>();
        services.AddSingleton<ITool, CalculatorTool>();
        services.AddScoped<ITool, SqlTemplateTool>();
        services.AddSingleton<ITool, FilesListTool>();
        services.AddSingleton<ITool, FilesReadTool>();
        services.AddSingleton<ITool, FilesSearchTool>();
        services.AddScoped<CodebaseMemoryService>();
        services.AddScoped<ITool, CodeSymbolsTool>();
        services.AddScoped<ITool, CodeCallersTool>();
        services.AddScoped<ITool, CodeOutlineTool>();
        services.AddSingleton<ITool, SeoAuditTool>();

        // supply-chain-controlled plugins (pinned SHA-384 + static inspection)
        var pluginOptions = new PluginOptions { Directory = Path.Combine(paths.DataDirectory, "plugins") };
        section.GetSection("Plugins").Bind(pluginOptions);
        var (pluginTools, pluginStatus) = PluginLoader.Load(pluginOptions);
        services.AddSingleton<IReadOnlyList<PluginStatus>>(pluginStatus);
        foreach (var t in pluginTools) services.AddSingleton<ITool>(t);
        services.AddScoped<AgentChatService>();

        // training
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<ITrainingBackend, NativeTrainer>();
        services.AddSingleton<ITrainingBackend, SoupTrainer>();
        services.AddSingleton<TrainingQueue>();
        services.AddSingleton<TrainingWorker>();
        if (builderOptions.RunTrainingWorker)
            services.AddHostedService(sp => sp.GetRequiredService<TrainingWorker>());

        // application services
        services.AddScoped<AuthService>();
        services.AddScoped<AgentAdminService>();
        services.AddScoped<PersonaService>();
        services.AddScoped<KnowledgeService>();
        services.AddScoped<ModelService>();
        services.AddScoped<DatabaseService>();
        services.AddScoped<TrainingService>();
        services.AddScoped<InboxService>();
        services.AddScoped<ChatGateway>();

        // workspace modules: projects (OpenProject), scheduling (cal.diy), media (VoiceStudio / open-higgsfield / Cap)
        services.AddScoped<ProjectService>();
        services.AddScoped<SchedulingService>();
        services.AddScoped<MediaLibrary>();
        services.AddSingleton<SpeechSynthesisService>();
        services.AddHttpClient<ImageGenerationService>(c => c.Timeout = TimeSpan.FromSeconds(Math.Max(30, media.ImageTimeoutSeconds + 10)));
        var redteamPath = builderOptions.RedTeamSuitePath ?? Path.Combine(AppContext.BaseDirectory, "Skills", "redteam.json");
        services.AddScoped(sp => new RedTeamService(sp.GetRequiredService<ChatGateway>(), sp.GetRequiredService<IAuditSink>(), redteamPath));
        return services;
    }

    /// <summary>Creates the schema and the first organization + super administrator when the database is empty.</summary>
    public static async Task InitializeStudioAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudioDbContext>();
        await db.Database.EnsureCreatedAsync(ct);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
        var workspace = scope.ServiceProvider.GetRequiredService<WorkspaceDbContext>();
        await workspace.Database.EnsureCreatedAsync(ct);
        await workspace.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);

        var boot = scope.ServiceProvider.GetRequiredService<BootstrapOptions>();
        if (!string.IsNullOrWhiteSpace(boot.AdminEmail) && !string.IsNullOrWhiteSpace(boot.AdminPassword))
        {
            if (boot.AdminPassword.StartsWith(ConfigProtector.Prefix))
                throw new InvalidOperationException($"Bootstrap:AdminPassword is still encrypted: set {ConfigProtector.KeyVariable}");
            await scope.ServiceProvider.GetRequiredService<AuthService>()
                .BootstrapAsync(boot.OrganizationName, boot.AdminEmail, boot.AdminPassword, boot.AdminClearance, boot.AdminCompartments, ct);
        }
    }
}

/// <summary>Knobs for hosts and tests.</summary>
public sealed class StudioBuilderOptions
{
    public string? DatabasePath { get; set; }
    public StudioKeyRing? KeyRing { get; set; }
    public bool UseOllamaEmbeddings { get; set; } = true;
    public bool RunTrainingWorker { get; set; } = true;
    public string? RoutingTablePath { get; set; }
    public string? RedTeamSuitePath { get; set; }
}
