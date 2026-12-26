namespace BlackchamberX.Domain.Common;

/// <summary>
/// Environment variables: the Blackchamber-X name (BCX_*) wins; the pre-rename name (CLMS_*) still works
/// so existing deployments keep running after the rename.
/// </summary>
public static class Env
{
    /// <summary>Reads a Blackchamber-X environment variable.</summary>
    /// <remarks>How it works: Prefers BCX_{name} and falls back to the old CLMS_{name}. Purpose: Keeps old deployments working after the rename.</remarks>
    public static string? Get(string suffix)
        => Environment.GetEnvironmentVariable("BCX_" + suffix) is { Length: > 0 } v ? v : Environment.GetEnvironmentVariable("CLMS_" + suffix);
}
