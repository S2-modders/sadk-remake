using System.Globalization;
using System.Xml.Linq;
using Sadk.Formats.Container;
using Sadk.Formats.Settings;

namespace Sadk.Viewer;

/// <summary>
/// One <c>&lt;Building&gt;</c> of <c>buildings.xml</c> (<c>BuildingDesc::LoadFromXml</c> S 006d3880): its name, its mesh and its
/// construction frame, null when absent.
/// </summary>
public sealed record BuildingGfx(string Name, string Mesh, string? Frame);

/// <summary>
/// What the model viewer reads of an installation's <c>settings\buildings.xml</c> (rendering.md §3.9): the types and the root's
/// colour map and variation count. The game's own reader is core.game's <c>BuildingDescriptors</c>.
/// </summary>
public sealed class BuildingGfxFile
{
    /// <summary>
    /// The types in the file's order, those without a mesh left out.
    /// </summary>
    public IReadOnlyList<BuildingGfx> Types { get; private init; } = [];

    /// <summary>
    /// The root's <c>colorMap</c>, the code's default without it.
    /// </summary>
    public string ColorMap { get; private init; } = GameSettings.DefaultBuildingColorMap;

    /// <summary>
    /// The root's <c>numVariations</c>; 1 without it (S 008819d0).
    /// </summary>
    public int Variations { get; private init; } = 1;

    /// <summary>
    /// The file of an installation's <c>data/game</c> folder (<see cref="GameSettings.GameData"/>); empty when it is not there.
    /// </summary>
    public static BuildingGfxFile Load(string gameData)
    {
        var path = Path.Combine(gameData, "settings", "buildings.xml");
        if (!File.Exists(path) || GameSettings.ParseXml(SadkContainer.ReadFile(path)).Descendants("Buildings").FirstOrDefault() is not { } root)
            return new BuildingGfxFile();
        return new BuildingGfxFile
        {
            ColorMap = root.Attribute("colorMap")?.Value ?? GameSettings.DefaultBuildingColorMap,
            Variations = root.Attribute("numVariations") is { } n ? (int)float.Parse(n.Value, CultureInfo.InvariantCulture) : 1,
            Types = root.Elements("Building").Where(b => b.Attribute("name") is not null && b.Attribute("mesh") is not null)
                .Select(b => new BuildingGfx(b.Attribute("name")!.Value, b.Attribute("mesh")!.Value, b.Attribute("frame")?.Value)).ToList(),
        };
    }
}
