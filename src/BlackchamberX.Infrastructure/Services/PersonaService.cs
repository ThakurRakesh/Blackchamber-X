using System.Text.Json;
using System.Text.RegularExpressions;
using BlackchamberX.Domain.Agents;
using BlackchamberX.Domain.Security;
using BlackchamberX.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace BlackchamberX.Infrastructure.Services;

public sealed record PersonaFrontMatter
{
    public string Name { get; set; } = string.Empty;
    public string? Slug { get; set; }
    public string? Role { get; set; }
    public string? Description { get; set; }
    public string? Author { get; set; }
    public string? Version { get; set; }
    public string? Instructions { get; set; }
    public string? ClassificationCeiling { get; set; }
    public string? ScopeMode { get; set; }
    public List<string>? AllowedTools { get; set; }
    public List<string>? Tools { get; set; }
    public List<string>? AllowedTopics { get; set; }
    public List<string>? BlockedTopics { get; set; }
    public double? MinEvidenceScore { get; set; }
    public int? MaxOutputTokens { get; set; }
    public double? Temperature { get; set; }
}

public sealed class PersonaService
{
    private readonly StudioDbContext _db;
    private readonly AgentAdminService _agents;
    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    /// <summary>Creates the persona service.</summary>
    /// <remarks>How it works: Stores its dependencies (db, agents). Purpose: Created by dependency injection or by its owner.</remarks>
    public PersonaService(StudioDbContext db, AgentAdminService agents)
    {
        _db = db;
        _agents = agents;
    }

    /// <summary>Splits a persona file into front matter and body.</summary>
    /// <remarks>How it works: Regex for the --- block, parses the YAML. Purpose: Agent persona import.</remarks>
    public static (PersonaFrontMatter Meta, string Body) ParseMarkdown(string markdown)
    {
        var match = Regex.Match(markdown, @"^---\r?\n(.*?)\r?\n---\r?\n(.*)$", RegexOptions.Singleline);
        if (!match.Success)
        {
            return (new PersonaFrontMatter { Name = "Untitled Persona" }, markdown.Trim());
        }

        var yaml = match.Groups[1].Value;
        var body = match.Groups[2].Value.Trim();
        var meta = Yaml.Deserialize<PersonaFrontMatter>(yaml) ?? new PersonaFrontMatter();
        if (string.IsNullOrWhiteSpace(meta.Name)) meta.Name = "Untitled Persona";
        return (meta, body);
    }

    /// <summary>Imports a persona template.</summary>
    /// <remarks>How it works: Parses and validates the Markdown, stores the template. Purpose: Ready-made agent personalities.</remarks>
    public async Task<PersonaTemplate> ImportAsync(string markdown, StudioPrincipal caller, CancellationToken ct = default)
    {
        var (meta, body) = ParseMarkdown(markdown);
        var slug = !string.IsNullOrWhiteSpace(meta.Slug)
            ? meta.Slug.Trim().ToLowerInvariant()
            : Regex.Replace(meta.Name.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');

        var ceiling = Enum.TryParse<ClassificationLevel>(meta.ClassificationCeiling, true, out var cl)
            ? cl : ClassificationLevel.Unclassified;

        var scopeMode = Enum.TryParse<ScopeMode>(meta.ScopeMode, true, out var sm)
            ? sm : ScopeMode.EvidenceOnly;

        var tools = meta.AllowedTools ?? meta.Tools ?? new List<string>();
        var instructions = !string.IsNullOrWhiteSpace(meta.Instructions) ? meta.Instructions : body;

        var existing = await _db.Personas
            .FirstOrDefaultAsync(p => p.OrganizationId == caller.OrganizationId && p.Slug == slug, ct);

        if (existing != null)
        {
            existing.Name = meta.Name;
            existing.Description = meta.Description ?? existing.Description;
            existing.Author = meta.Author ?? existing.Author;
            existing.Version = meta.Version ?? existing.Version;
            existing.ClassificationCeiling = ceiling;
            existing.ScopeMode = scopeMode;
            existing.Instructions = instructions;
            existing.RawMarkdown = markdown;
            existing.AllowedToolsJson = JsonSerializer.Serialize(tools);
            existing.AllowedTopicsJson = JsonSerializer.Serialize(meta.AllowedTopics ?? new List<string>());
            existing.BlockedTopicsJson = JsonSerializer.Serialize(meta.BlockedTopics ?? new List<string>());
            existing.MinEvidenceScore = meta.MinEvidenceScore ?? 0.25;
            existing.MaxOutputTokens = meta.MaxOutputTokens ?? 512;
            existing.Temperature = meta.Temperature ?? 0.2;
            await _db.SaveChangesAsync(ct);
            return existing;
        }

        var template = new PersonaTemplate
        {
            OrganizationId = caller.OrganizationId,
            Slug = slug,
            Name = meta.Name,
            Description = meta.Description ?? string.Empty,
            Author = meta.Author ?? "Blackchamber-X",
            Version = meta.Version ?? "1.0.0",
            ClassificationCeiling = ceiling,
            ScopeMode = scopeMode,
            Instructions = instructions,
            RawMarkdown = markdown,
            AllowedToolsJson = JsonSerializer.Serialize(tools),
            AllowedTopicsJson = JsonSerializer.Serialize(meta.AllowedTopics ?? new List<string>()),
            BlockedTopicsJson = JsonSerializer.Serialize(meta.BlockedTopics ?? new List<string>()),
            MinEvidenceScore = meta.MinEvidenceScore ?? 0.25,
            MaxOutputTokens = meta.MaxOutputTokens ?? 512,
            Temperature = meta.Temperature ?? 0.2
        };

        _db.Personas.Add(template);
        await _db.SaveChangesAsync(ct);
        return template;
    }

    /// <summary>Lists persona templates.</summary>
    /// <remarks>How it works: Organisation and built-in templates. Purpose: Persona picker.</remarks>
    public async Task<IReadOnlyList<PersonaTemplate>> ListAsync(StudioPrincipal caller, CancellationToken ct = default)
    {
        var list = await _db.Personas.AsNoTracking()
            .Where(p => p.OrganizationId == caller.OrganizationId && p.ClassificationCeiling <= caller.Clearance.Level)
            .OrderBy(p => p.Name)
            .ToListAsync(ct);

        return list.Where(p => MandatoryAccess.CanRead(caller.Clearance, p.CeilingLabel)).ToList();
    }

    /// <summary>Creates an agent from a persona.</summary>
    /// <remarks>How it works: Uses the persona's prompt, tools and topics with the chosen model and knowledge. Purpose: Quick agent set-up.</remarks>
    public async Task<(Agent Agent, AgentVersion Version)> InstallAsync(
        string templateId, string modelVersionId, List<string>? knowledgeCollectionIds, StudioPrincipal caller, CancellationToken ct = default)
    {
        var template = await _db.Personas.FirstOrDefaultAsync(
            p => p.OrganizationId == caller.OrganizationId && (p.Id == templateId || p.Slug == templateId), ct)
            ?? throw StudioException.NotFound($"Persona template '{templateId}' not found");

        if (!MandatoryAccess.CanRead(caller.Clearance, template.CeilingLabel))
        {
            throw StudioException.Forbidden($"Clearance {caller.Clearance.Marking} cannot install persona with ceiling {template.CeilingLabel.Marking}");
        }

        var allowedTools = JsonSerializer.Deserialize<List<string>>(template.AllowedToolsJson) ?? new List<string>();
        var allowedTopics = JsonSerializer.Deserialize<List<string>>(template.AllowedTopicsJson) ?? new List<string>();
        var blockedTopics = JsonSerializer.Deserialize<List<string>>(template.BlockedTopicsJson) ?? new List<string>();

        var spec = new AgentSpec(
            Name: template.Name,
            Description: template.Description,
            ModelVersionId: modelVersionId,
            Instructions: template.Instructions,
            ScopeMode: template.ScopeMode,
            MaxOutputTokens: template.MaxOutputTokens,
            Temperature: template.Temperature,
            AllowedTools: allowedTools,
            KnowledgeCollectionIds: knowledgeCollectionIds ?? new List<string>(),
            AllowedDatabaseConnectionIds: null,
            AllowedTopics: allowedTopics,
            BlockedTopics: blockedTopics,
            MinEvidenceScore: template.MinEvidenceScore,
            ClassificationCeiling: template.ClassificationCeiling
        );

        var resolved = await _agents.CreateAsync(caller, spec, ct);
        var agent = resolved.Agent;
        var version = resolved.Version;

        template.InstallCount++;
        template.LastInstalledAgentId = agent.Id;
        await _db.SaveChangesAsync(ct);

        return (agent, version);
    }
}
