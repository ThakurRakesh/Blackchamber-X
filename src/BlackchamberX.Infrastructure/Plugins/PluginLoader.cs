using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using BlackchamberX.Application.Skills;
using BlackchamberX.Infrastructure.Inspection;

namespace BlackchamberX.Infrastructure.Plugins;

public sealed class PluginOptions
{
    /// <summary>Folder scanned for plugin DLLs.</summary>
    public string Directory { get; set; } = "plugins";
    /// <summary>Allow-list: file name → expected SHA-384 (hex). Only listed, matching files load.</summary>
    public Dictionary<string, string> Allowed { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record PluginStatus(string File, bool Loaded, string Reason, IReadOnlyList<string> Tools);

/// <summary>
/// "Everything is a plugin" (deepseek-harness) — under supply-chain control. A plugin is a .NET
/// assembly with public ITool types. It loads only if (1) an administrator pinned its SHA-384 in
/// configuration, (2) the file still matches that hash, and (3) static inspection finds no native
/// code, P/Invoke, process spawning, raw networking, Reflection.Emit or dynamic assembly loading.
/// Loaded tools are still only reachable through AgentScopePolicy: an agent must list them.
/// </summary>
public static class PluginLoader
{
    private static readonly string[] SharedAssemblies = { "BlackchamberX.Application", "BlackchamberX.Domain" };

    /// <summary>Loads tool plugins from the plugins folder.</summary>
    /// <remarks>How it works: Checks each DLL's hash against the allow-list, loads it in its own context and collects ITool types. Purpose: Extend agents without trusting unknown code.</remarks>
    public static (IReadOnlyList<ITool> Tools, IReadOnlyList<PluginStatus> Status) Load(PluginOptions options)
    {
        var tools = new List<ITool>();
        var status = new List<PluginStatus>();
        if (!System.IO.Directory.Exists(options.Directory)) return (tools, status);

        foreach (var file in System.IO.Directory.EnumerateFiles(options.Directory, "*.dll"))
        {
            var name = Path.GetFileName(file);
            if (!options.Allowed.TryGetValue(name, out var pinned))
            {
                status.Add(new(name, false, "not in the plugin allow-list", Array.Empty<string>()));
                continue;
            }
            var report = ArtifactInspector.Inspect(file);
            if (!report.Sha384.Equals(pinned, StringComparison.OrdinalIgnoreCase))
            {
                status.Add(new(name, false, "hash does not match the pinned SHA-384", Array.Empty<string>()));
                continue;
            }
            if (report.Kind != "pe" || report.Metadata.GetValueOrDefault("managed") != "true" || report.HasErrors)
            {
                status.Add(new(name, false, "failed inspection: " + string.Join("; ", report.Findings.Where(f => f.Severity == "error").Select(f => f.Message)), Array.Empty<string>()));
                continue;
            }

            try
            {
                var context = new PluginContext(file);
                var asm = context.LoadFromAssemblyPath(Path.GetFullPath(file));
                var found = asm.GetExportedTypes()
                    .Where(t => typeof(ITool).IsAssignableFrom(t) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) is not null)
                    .Select(t => (ITool)Activator.CreateInstance(t)!)
                    .ToList();
                tools.AddRange(found);
                status.Add(new(name, true, "loaded", found.Select(t => t.Name).ToList()));
            }
            catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or ReflectionTypeLoadException or TargetInvocationException or MissingMethodException)
            {
                status.Add(new(name, false, "load failed: " + ex.Message, Array.Empty<string>()));
            }
        }
        return (tools, status);
    }

    /// <summary>Isolated load context that shares the Studio contract assemblies so ITool has one identity.</summary>
    private sealed class PluginContext(string mainPath) : AssemblyLoadContext(isCollectible: false)
    {
        private readonly AssemblyDependencyResolver _resolver = new(mainPath);

        /// <summary>Resolves a plugin dependency.</summary>
        /// <remarks>How it works: Shares host assemblies, loads the rest from the plugin folder. Purpose: Plugin isolation.</remarks>
        protected override Assembly? Load(AssemblyName name)
        {
            if (SharedAssemblies.Contains(name.Name)) return null;   // fall back to the host's copy
            var path = _resolver.ResolveAssemblyToPath(name);
            return path is null ? null : LoadFromAssemblyPath(path);
        }
    }
}
