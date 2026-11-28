namespace BlackchamberX.Domain.Common;

/// <summary>
/// Environment variables: the Blackchamber-X name (BCX_*) wins; the pre-rename name (CLMS_*) still works
/// so existing deployments keep running after the rename.
/// </summary>
public static class Env
{
    public static string? Get(string suffix)
        => Environment.GetEnvironmentVariable("BCX_" + suffix) is { Length: > 0 } v ? v : Environment.GetEnvironmentVariable("CLMS_" + suffix);
}
