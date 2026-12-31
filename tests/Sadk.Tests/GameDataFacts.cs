namespace Sadk.Tests;

/// <summary>
/// A fact over the converted original data (<see cref="TestPaths.Conversion"/> with its maps); skipped without one.
/// </summary>
public sealed class MatchFactAttribute : FactAttribute
{
    /// <summary>
    /// Why these tests are skipped; null where there is a conversion. A look at the folders only: the discovery loads no registry.
    /// </summary>
    internal static readonly string? Missing =
        TestPaths.Conversion(withMaps: true) is null ? $"no conversion with maps under {TestPaths.Converted}" : null;

    public MatchFactAttribute() => Skip = Missing;
}

/// <summary>
/// <see cref="MatchFactAttribute"/> for a theory.
/// </summary>
public sealed class MatchTheoryAttribute : TheoryAttribute
{
    public MatchTheoryAttribute() => Skip = MatchFactAttribute.Missing;
}

/// <summary>
/// A fact over the original installation (<see cref="TestPaths.Install"/>); skipped where it is absent.
/// </summary>
public sealed class InstallationFactAttribute : FactAttribute
{
    public static string Root => TestPaths.Install;

    public InstallationFactAttribute()
    {
        if (!Sadk.Convert.Installation.LooksLikeInstall(Root)) Skip = $"no installation at {Root}";
    }
}
