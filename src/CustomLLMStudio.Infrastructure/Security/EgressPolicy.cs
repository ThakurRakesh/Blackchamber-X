using System.Net;
using CustomLLMStudio.Application.Abstractions;

namespace CustomLLMStudio.Infrastructure.Security;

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

    public EgressPolicy(EgressOptions options) => _options = options;

    public bool IsAllowed(Uri destination)
    {
        if (destination.IsLoopback) return true;
        if (IPAddress.TryParse(destination.Host, out var ip) && IPAddress.IsLoopback(ip)) return true;
        if (_options.AirGapped) return false;
        return _options.AllowedHosts.Contains(destination.Host, StringComparer.OrdinalIgnoreCase);
    }
}
