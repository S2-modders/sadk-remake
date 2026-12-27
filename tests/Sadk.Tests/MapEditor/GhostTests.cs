using System.Reflection;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Rendering.Objects;
using Core.MapEditor;
using Core.MapEditor.Objects;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Tests.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// What Add's ghost object says before the click (docs/remake/map-editor.md §4.3): the place, turn and size are the ones the next
/// object gets, and <see cref="ObjectSection.Fits"/> gives the answer <see cref="ObjectSection.Place"/> then gives, for every section,
/// with and without replacements. Neither changes the map or takes a random number.
/// </summary>
public sealed class GhostTests(ITestOutputHelper output)
{
    const string Map = "MP_2P_steinfjord";

    static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }

    /// <summary>
    /// The generators looked at give what they then draw, and looking takes nothing.
    /// </summary>
    [Fact]
    public void TheNextDrawsAreLookedAtAndNotTaken()
    {
        var random = new SimRandom(SimRandom.DefaultSeed);
        for (int i = 0; i < 100; i++)
        {
            uint next = random.Peek();
            Assert.Equal((next, (long)i), (random.Peek(), random.Draws));
            Assert.Equal(next, random.Next());
        }

        static LandscapeElement Element(string name, float offset) => new()
        {
            Name = name, Mesh = name + ".kex", Shader = "x.fx", Type = "doodad", Rot = [10, 350], ScaleX = [0.5f, 1.5f], ScaleY = [0.8f, 1.2f],
            ScaleZ = [0.9f, 1.4f], Offset = [offset, -offset],
        };
        var elements = new Dictionary<string, LandscapeElement> { ["a"] = Element("a", 0), ["b"] = Element("b", 0.75f) };
        const int side = 4 * 64 + 1;
        var grid = new PlacementGrid(side, side, 1.5f, 1.2990375f, 0, 0, -0.1f, (_, _) => 1f);
        var placer = new MapObjectPlacer(elements, new PlacementNames(_ => null, id => id == 1 ? "a" : "b", _ => null, null, null), grid, null);
        for (int i = 0; i < 50; i++)
        {
            string name = i % 3 == 0 ? "a" : "b";
            int x = 7 + i * 5 % 200, y = 3 + i * 11 % 200;
            var ghost = placer.Peek(name, x, y)!;
            Assert.Equal(ghost, placer.Peek(name, x, y));
            var placed = placer.Place(new PlacementRequest(new ObjectId(i), MapObjectList.Doodad, i, name == "a" ? 1 : 2, x, y, "doodad"))!;
            Assert.Equal((placed.X, placed.Y, placed.Z, placed.Yaw, placed.ScaleX, placed.ScaleY, placed.ScaleZ),
                (ghost.X, ghost.Y, ghost.Z, ghost.Yaw, ghost.ScaleX, ghost.ScaleY, ghost.ScaleZ));
        }
        Assert.Null(placer.Peek("none", 1, 1));
        Assert.Empty(placer.Missing);
    }

    /// <summary>
    /// A deposit of a type with a random offset is put down at the vertex the ghost stands on.
    /// </summary>
    [Fact]
    public void ADepositStandsWhereItsGhostStood()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(Map));
        var type = MatchKit.Registry.Entries(BaseKinds.Deposit).First(e => e.Definition is DepositDef { RandomFinePosOffsetState: true, TreeTypes.Count: > 0 });
        var cells = Enumerable.Range(0, s.Edit.Map.Width * s.Edit.Map.Height).Select(i => new MapPos(i % s.Edit.Map.Width, i / s.Edit.Map.Width))
            .Where(c => s.Edit.CanPlaceDeposit(c, type)).Take(40).ToList();
        int beside = 0;
        s.Edit.Begin("deposits");
        foreach (var c in cells)
        {
            var ghost = s.Edit.NextDepositVertex(type, c);
            s.Edit.AddDeposit(type, c);
            Assert.Equal(ghost, s.Edit.DepositAt(c)!.FinePos);
            if (ghost != c.SampleVertex) beside++;
        }
        s.Edit.End();
        Assert.Equal(40, cells.Count);
        Assert.True(beside > 20, $"{beside} beside their cell's middle");
    }

    /// <summary>
    /// Every section of core.mapeditor over cells across the map, empty ones and ones that hold something of its kind: what
    /// <c>Fits</c> says is what <c>Place</c> does, and a place refused changes nothing (a replacement that does not fit leaves the old
    /// object). The buildings have their own test.
    /// </summary>
    [Fact]
    public void FitsIsWhatAPlaceAnswers()
    {
        if (!MatchKit.Available) return;
        using var spawnKind = TestScope.With(new SpawnPointEditKind());
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(Map));
        s.Format = MapFormat.Remake;
        var c = EditorKit.Context(s);
        var (edit, map) = (s.Edit, s.Edit.Map);
        c.Objects.ChestAmount = 5;
        // the editor's own data (the goods of Resources), which the test's file system does not hold
        var data = new ObjectData();
        data.Add(XDocument.Load(Path.Combine(TestPaths.Repository, "src", "Base", "core.mapeditor", "assets", "mapeditor", "objects.xml")).Root);
        typeof(EditorContext).GetField("objectData", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(c, data);
        var random = new Random(4711);
        // something to replace: two spawn points, chests, ships and buildings, the last by a player with a tribe
        edit.Begin("ground");
        edit.SetPlayerTribe(0, MatchKit.Registry.Entries(BaseKinds.Tribe)[0].Id);
        edit.SetPlayerTribe(1, MatchKit.Registry.Entries(BaseKinds.Tribe)[0].Id);
        edit.End();

        var problems = new List<string>();
        var tested = new List<string>();
        foreach (var section in ObjectParts.Sections.All().Where(x => x.Unavailable is null && x is not BuildingSection && x.Id != "core.mapeditor.objects.namedpoints"))
        {
            var entries = section.Entries(c).Where(e => e.Entry is not null || section is ShipSection).ToList();
            if (section.Id == "core.mapeditor.objects.spawns" && entries.Count == 0) continue;
            Assert.True(entries.Count > 0, section.Id);
            // the types it goes by, spread over the list
            var some = Enumerable.Range(0, 4).Select(i => entries[i * (entries.Count - 1) / 3]).Distinct().ToList();
            var cells = Enumerable.Range(0, 260).Select(_ => new MapPos(random.Next(map.Width), random.Next(map.Height))).ToList();
            int yes = 0, no = 0, replaced = 0;
            c.Objects.Player = 0;
            edit.Begin("fill");
            foreach (var cell in cells.Take(130)) section.Place(c, some[random.Next(some.Count)], ObjectPlace.OfCell(cell), false);
            edit.End();
            string held = System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Export(s.World)));
            foreach (bool replace in new[] { false, true })
                foreach (var cell in cells)
                {
                    c.Objects.Player = random.Next(2);
                    var entry = some[random.Next(some.Count)];
                    var at = ObjectPlace.OfCell(cell);
                    long draws = s.World.Random.Draws;
                    bool fits = section.Fits(c, entry, at, replace);
                    Assert.Equal(draws, s.World.Random.Draws);
                    bool there = section.At(c, at) is not null;
                    edit.Begin("place");
                    bool placed = section.Place(c, entry, at, replace);
                    var done = edit.End();
                    if (fits != placed)
                        problems.Add($"{section.Id} {entry.Id} at {cell} replace {replace} there {there}: fits {fits}, placed {placed}");
                    if (!placed && done is { IsEmpty: false }) problems.Add($"{section.Id} {entry.Id} at {cell}: refused, but {done.Changed} changes");
                    edit.Undo(done);
                    if (placed) yes++; else no++;
                    if (placed && there) replaced++;
                }
            Assert.Equal(held, System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Export(s.World))));
            output.WriteLine($"{section.Id}: {yes} placed ({replaced} in place of another), {no} refused");
            Assert.True(yes > 20 && no > 20 && replaced > 10, $"{section.Id}: {yes} placed, {replaced} in place of another, {no} refused");
            tested.Add(section.Id);
        }
        Assert.Equal(10, tested.Count);
        Assert.True(problems.Count == 0, $"{problems.Count}:\n" + string.Join("\n", problems.Take(30)));
    }

    /// <summary>
    /// The buildings around a headquarters and a second player's: on free ground <c>Fits</c> is what <c>Place</c> does; over a building that
    /// would give way a yes is a sure one, and what it does not say yes to is counted (a larger building, one beside the old one's cell).
    /// </summary>
    [Fact]
    public void ABuildingsYesIsSure()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(Map));
        s.Format = MapFormat.Remake;
        var c = EditorKit.Context(s);
        var (edit, map) = (s.Edit, s.Edit.Map);
        var tribe = MatchKit.Registry.Entries(BaseKinds.Tribe)[0];
        edit.Begin("tribe");
        edit.SetPlayerTribe(0, tribe.Id);
        edit.End();
        c.Objects.Player = 0;
        var section = ObjectParts.Sections.Get(BuildingSection.SectionId)!;
        var types = section.Entries(c).Where(e => e.Entry is not null).ToList();
        ObjectEntry Of(Func<BuildingDef, bool> which) => types.First(e => which(e.Entry!.As<BuildingDef>()));
        var castle = types.Where(e => e.Entry!.As<BuildingDef>().Military.TerritoryBuilding).MaxBy(e => e.Entry!.As<BuildingDef>().Size)!;
        var some = new[] { castle, Of(d => d.Military.TerritoryBuilding && d.Size < castle.Entry!.As<BuildingDef>().Size) }
            .Concat(types.Where(e => !e.Entry!.As<BuildingDef>().Military.TerritoryBuilding).GroupBy(e => e.Entry!.As<BuildingDef>().Size).SelectMany(g => g.Take(2))).ToList();
        var home = edit.StartPositions.SelectMany(p => HexGrid.Spiral(p, 8)).First(x => section.Fits(c, castle, ObjectPlace.OfCell(x), false));
        var random = new Random(7);
        edit.Begin("home");
        Assert.True(section.Place(c, castle, ObjectPlace.OfCell(home), false));
        var around = HexGrid.Spiral(home, 9).Where(map.InMap).ToList();
        // every cell is tried with every type in a random order, so the land fills up
        foreach (var cell in around)
            foreach (var entry in some.Skip(1).OrderBy(_ => random.Next()).ToList()) section.Place(c, entry, ObjectPlace.OfCell(cell), false);
        edit.End();
        output.WriteLine($"{edit.Buildings.Count} buildings stand");
        var before = Export(s.World);
        int yes = 0, no = 0, sure = 0, more = 0;
        foreach (bool replace in new[] { false, true })
            foreach (var cell in around)
                foreach (var entry in some)
                {
                    var at = ObjectPlace.OfCell(cell);
                    bool fits = section.Fits(c, entry, at, replace), there = section.At(c, at) is not null;
                    edit.Begin("place");
                    bool placed = section.Place(c, entry, at, replace);
                    edit.Undo(edit.End());
                    if (replace && there) Assert.True(placed || !fits, $"{entry.Id} at {cell}: fits, but not placed");
                    else Assert.True(fits == placed, $"{entry.Id} at {cell} replace {replace}: fits {fits}, placed {placed}");
                    if (placed) yes++; else no++;
                    if (placed && there) { if (fits) sure++; else more++; }
                }
        Assert.Equal(before, Export(s.World));
        output.WriteLine($"{yes} placed, {no} refused; in place of another {sure} said before, {more} not");
        Assert.True(yes > 50 && no > 50 && sure > 5, $"{yes} placed, {no} refused, {sure} sure");
    }
}
