namespace BlackchamberX.Domain.Security;

/// <summary>Hierarchical sensitivity levels (ordered). Values are comparable: higher = more sensitive.</summary>
public enum ClassificationLevel
{
    Unclassified = 0,
    Restricted = 1,
    Confidential = 2,
    Secret = 3,
    TopSecret = 4
}

/// <summary>
/// A multi-level-security label: a hierarchical level plus a set of need-to-know compartments.
/// Labels form a lattice; <see cref="Dominates"/> is the partial order used for every
/// access decision (Bell-LaPadula style).
/// </summary>
public sealed record SecurityLabel(ClassificationLevel Level, IReadOnlyCollection<string> Compartments)
{
    public static readonly SecurityLabel Unclassified = new(ClassificationLevel.Unclassified, Array.Empty<string>());

    /// <summary>Creates a label from a level and compartments.</summary>
    /// <remarks>How it works: Normalises the compartments. Purpose: Labels for data and people.</remarks>
    public static SecurityLabel Of(ClassificationLevel level, IEnumerable<string>? compartments = null)
        => new(level, Normalize(compartments));

    /// <summary>True when this label is at least as high as <paramref name="other"/> in level AND holds every compartment of it.</summary>
    public bool Dominates(SecurityLabel other)
        => Level >= other.Level
           && other.Compartments.All(c => Compartments.Contains(c, StringComparer.OrdinalIgnoreCase));

    /// <summary>Least upper bound: the label any output derived from both inputs must carry.</summary>
    public SecurityLabel Join(SecurityLabel other)
        => new((ClassificationLevel)Math.Max((int)Level, (int)other.Level),
               Normalize(Compartments.Concat(other.Compartments)));

    /// <summary>Greatest lower bound: the most an entity limited by both may handle.</summary>
    public SecurityLabel Meet(SecurityLabel other)
        => new((ClassificationLevel)Math.Min((int)Level, (int)other.Level),
               Normalize(Compartments.Intersect(other.Compartments, StringComparer.OrdinalIgnoreCase)));

    /// <summary>Banner marking such as "SECRET//ALPHA/BRAVO".</summary>
    public string Marking
    {
        get
        {
            var level = Level switch
            {
                ClassificationLevel.TopSecret => "TOP SECRET",
                _ => Level.ToString().ToUpperInvariant()
            };
            return Compartments.Count == 0 ? level : $"{level}//{string.Join('/', Compartments)}";
        }
    }

    /// <summary>Returns the marking text.</summary>
    /// <remarks>How it works: Returns Marking. Purpose: Readable labels in logs.</remarks>
    public override string ToString() => Marking;

    /// <summary>Normalises compartment names.</summary>
    /// <remarks>How it works: Trims, upper-cases, removes duplicates and sorts. Purpose: Labels compare reliably.</remarks>
    public static IReadOnlyCollection<string> Normalize(IEnumerable<string>? compartments)
        => (compartments ?? Array.Empty<string>())
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim().ToUpperInvariant())
            .Distinct()
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToArray();
}

/// <summary>Reasons a mandatory-access-control check can fail.</summary>
public static class MandatoryAccess
{
    /// <summary>Simple-security property: a subject may read an object only if its clearance dominates the object's label (no read-up).</summary>
    public static bool CanRead(SecurityLabel subjectClearance, SecurityLabel objectLabel)
        => subjectClearance.Dominates(objectLabel);

    /// <summary>*-property: information may flow into a container only if the container's label dominates the source (no write-down).</summary>
    public static bool CanWrite(SecurityLabel sourceLabel, SecurityLabel destinationLabel)
        => destinationLabel.Dominates(sourceLabel);
}
