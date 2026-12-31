namespace Sadk.Tests;

/// <summary>
/// Where the integration tests find the original installation and its conversion: <c>SADK_INSTALL</c> and
/// <c>SADK_CONVERTED</c> when set (a run on another machine, e.g. the game PC reading this machine's folders over the
/// network), else <c>~/sadk_game</c> and <c>~/.local/share/sadk-remake/converted</c>. A test that finds neither is
/// skipped (<see cref="MatchFactAttribute"/>) or passes without checking, so a run elsewhere must set both;
/// <c>GameDataTests</c> fails a run without a conversion unless <see cref="NoGameDataVariable"/> says the run is meant to be one.
/// </summary>
public static class TestPaths
{
    /// <summary>
    /// The repository's root (the folder with <c>Sadk.sln</c>), for the base game's documents under <c>src/Base</c>.
    /// </summary>
    public static string Repository
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Sadk.sln"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("the repository's root was not found");
        }
    }

    /// <summary>
    /// core.game's <c>visuals/buildings.xml</c> as the repository holds it.
    /// </summary>
    public static Core.Game.Rendering.Buildings.BuildingLooks BaseBuildingLooks =>
        Core.Game.Rendering.Buildings.BuildingLooks.Parse(System.Xml.Linq.XDocument.Load(Path.Combine(Repository, "src/Base/core.game/assets/visuals/buildings.xml")));

    /// <summary>
    /// The environment variable that, set to 1, says a test run has no game data on purpose (a runner without the original).
    /// </summary>
    public const string NoGameDataVariable = "SADK_NO_GAME_DATA";

    /// <summary>
    /// The original installation.
    /// </summary>
    public static string Install => Environment.GetEnvironmentVariable("SADK_INSTALL") is { Length: > 0 } e
        ? e : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "sadk_game");

    /// <summary>
    /// The folder holding the conversions, one subfolder per installation.
    /// </summary>
    public static string Converted => Environment.GetEnvironmentVariable("SADK_CONVERTED") is { Length: > 0 } e
        ? e : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/sadk-remake/converted");

    /// <summary>
    /// The first conversion that holds the property scripts (and, when asked, the maps); null without one.
    /// </summary>
    public static string? Conversion(bool withMaps = false) =>
        Directory.Exists(Converted)
            ? Directory.GetDirectories(Converted).Order(StringComparer.Ordinal)
                .FirstOrDefault(d => File.Exists(Path.Combine(d, "data/game/scripts/properties/data.lua"))
                                     && (!withMaps || Directory.Exists(Path.Combine(d, "data/maps"))))
            : null;

    /// <summary>
    /// A document of the conversion with maps by its path under <c>data</c>; null without it.
    /// </summary>
    public static System.Xml.Linq.XDocument? Document(string path) =>
        Conversion(withMaps: true) is { } c && File.Exists(Path.Combine(c, "data", path)) ? System.Xml.Linq.XDocument.Load(Path.Combine(c, "data", path)) : null;
}
