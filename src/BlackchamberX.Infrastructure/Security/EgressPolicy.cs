using System.Net;
using BlackchamberX.Application.Abstractions;

namespace BlackchamberX.Infrastructure.Security;

public sealed class EgressOptions
{
    /// <summary>Air-gapped: only loopback hosts are reachable (local Ollama). Default ON.</summary>
    public bool AirGapped { get; set; } = true;
    /// <summary>Extra hosts allowed when not air-gapped (e.g. an on-prem model server).</summary>
    public List<string> AllowedHosts { get; set; } = new();
}

/// <summary>Deny-by-default outbound policy applied by every component that opens a network connection.</summary>
public sealed class EgressPolicy : IEgressPolicy
{
    private readonly EgressOptions _options;

    /// <summary>Creates the egress policy.</summary>
    /// <remarks>How it works: Stores its dependencies (options). Purpose: Created by dependency injection or by its owner.</remarks>
    public EgressPolicy(EgressOptions options) => _options = options;

    /// <summary>Checks whether the server may call a URL.</summary>
    /// <remarks>How it works: Loopback always; in air-gapped mode nothing else; otherwise the allow-list. Purpose: No data leaves the building by default.</remarks>
    public bool IsAllowed(Uri destination)
    {
        if (destination.IsLoopback) return true;
        if (IPAddress.TryParse(destination.Host, out var ip) && IPAddress.IsLoopback(ip)) return true;
        if (_options.AirGapped) return false;
        return _options.AllowedHosts.Contains(destination.Host, StringComparer.OrdinalIgnoreCase);
    }
}
