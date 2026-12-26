namespace BlackchamberX.Infrastructure.Retrieval;

public static class VectorMath
{
    /// <summary>Cosine similarity of two vectors.</summary>
    /// <remarks>How it works: C++ kernel for vectors of 32+ values, otherwise a managed loop. Purpose: Semantic retrieval.</remarks>
    public static double Cosine(float[] a, float[] b)
    {
        if (a.Length == 0 || b.Length == 0 || a.Length != b.Length) return 0;
        if (a.Length >= 32 && LocalModels.BcxNative.IsAvailable) return LocalModels.BcxNative.bcx_cosine(a, b, a.Length); // C++ kernel
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        if (na == 0 || nb == 0) return 0;
        return dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }
}
