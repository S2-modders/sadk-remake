using Core.Game.Rendering;
using Core.Game.Rendering.Terrain;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Base;

/// <summary>
/// Small made-up maps, and worlds on them.
/// </summary>
static class TestMaps
{
    /// <summary>
    /// <c>graphics.xml &lt;Map scaling&gt;</c> of the shipped game.
    /// </summary>
    public static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    /// <summary>
    /// The ground alone: the heights by fine vertex (0) and the patterns by cell (1).
    /// </summary>
    public static S2mMap Ground(int w, int h, Func<int, int, int>? height = null, Func<int, int, int>? pattern = null)
    {
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++) m.Heights[vy * m.VertexWidth + vx] = height?.Invoke(vx, vy) ?? 0;
        m.Patterns = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) m.Patterns[y * w + x] = pattern?.Invoke(x, y) ?? 1;
        return m;
    }

    /// <summary>
    /// Rolling hills with a few steep steps (<see cref="Ground"/>).
    /// </summary>
    public static int Hills(int vx, int vy) => (int)(2000 * MathF.Sin(vx * 0.37f) * MathF.Cos(vy * 0.23f)) + (vx % 7 == 0 ? 1500 : 0);

    /// <summary>
    /// The geometry of a map whose pattern 1 is grass, and the terrain's rules on it.
    /// </summary>
    public static (MapGeometry Geometry, TerrainMesher Mesher) Grass(S2mMap map)
    {
        var g = new MapGeometry(map, Scaling);
        var records = TerrainMesher.BuildRecords([(1, "grass")], [new TerrainPattern { Name = "grass", Rank = 0 }]);
        return (g, new TerrainMesher(g.Map, Scaling, records, g.Surface));
    }

    /// <summary>
    /// A map a match can start on: every cell with the grid bits <paramref name="bits"/>, no owner, no continent, nobody has
    /// explored it, eight computers without a tribe.
    /// </summary>
    public static S2mMap Flat(int w, int h, MapPos[] starts, uint bits = 0, Func<int, int, int>? height = null)
    {
        var m = Ground(w, h, height, (_, _) => 0);
        m.UidCounter = 1000;
        m.MinHeight = -100;
        m.GridStates = Enumerable.Repeat(bits, w * h).ToArray();
        m.GroundResources = Enumerable.Repeat(new GroundResource(0, -1), w * h).ToArray();
        m.Territory = Enumerable.Repeat(-1, w * h).ToArray();
        m.Exploration = Enumerable.Range(0, 8).Select(_ => new byte[w * h]).ToArray();
        m.Continent = Enumerable.Repeat(-1, w * h).ToArray();
        m.Info.Name = "fixture";
        m.Info.Width = w;
        m.Info.Height = h;
        m.Info.StartPositions.AddRange(starts.Select(s => new Cell(s.X, s.Y)));
        for (int i = 0; i < 8; i++) { m.Info.Players[i] = (-1, i, -1, 0); m.Info.PlayerNames[i] = "COMPUTER"; }
        return m;
    }

    /// <summary>
    /// The world of a match on <paramref name="map"/> with one human in slot 0, of tribe 0x101.
    /// </summary>
    public static World World(PropertiesHarness types, S2mMap map, int? startResources = null, SimulationCatalog? catalog = null)
    {
        var setup = new MatchSetup
        {
            Map = new MapRef("maps/fixture.sadkmap", ""),
            Slots = Enumerable.Range(0, 8).Select(i => i == 0 ? new MatchSlot(SlotKind.LocalHuman, 0x101, Name: "p0") : new MatchSlot(Colour: i)).ToArray(),
        };
        if (startResources is { } r) setup = setup with { StartResources = r };
        return new(catalog ?? MatchKit.Catalog(), setup, new WorldInputs(types.Registry, map));
    }
}
