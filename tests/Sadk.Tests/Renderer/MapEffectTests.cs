using System.Xml.Linq;
using Core.Game.MapScript;
using Core.Game.Rendering;
using Core.Game.Rendering.LivingMap;
using Core.Game.Rendering.Objects;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The particle effects the map itself has, without a scene tree (docs/remake/renderer.md §16.1; sadk-resurrected
/// docs/sim/particles.md §3.13, §3.14): the fire in a gate, a map script's effect, the sparkles over what lies in the ground.
/// </summary>
public sealed class MapEffectTests
{
    static void AssertNear(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, 4);
        Assert.Equal(expected.Y, actual.Y, 4);
        Assert.Equal(expected.Z, actual.Z, 4);
    }

    // ── the fire in a gate (S 006dc410, S 006dc310) ───────────────────────────────────────────────────────────────

    [Fact]
    public void AGateBurnsFromTheFirstTimeItIsShownUntilItGoes()
    {
        var particles = new FakeParticles();
        var fog = new FakeFog();
        var effects = new ObjectEffects(() => particles);
        var gate = new ObjectId(4, 0);
        effects.Add(gate, "Fire", new Vector3(10, 3, -10), (2, 2));
        effects.Update(fog);
        Assert.Empty(particles.Effects);
        Assert.Equal((1, 0), effects.Count);
        fog.Blocks.Add((2, 2));
        effects.Update(fog);
        effects.Update(fog);
        var fire = Assert.Single(particles.Effects);
        Assert.Equal(("Fire", new Vector3(10, 3, -10), Basis.Identity, (bool?)null), (fire.Name, fire.At.Origin, fire.At.Basis, fire.LetGo));
        // hidden again (a cinematic's fog) it burns on
        fog.Blocks.Clear();
        effects.Update(fog);
        Assert.Null(fire.LetGo);
        effects.Move(gate, new Vector3(10, 4, -10), (2, 2));
        Assert.Equal(new Vector3(10, 4, -10), fire.At.Origin);
        effects.Remove(gate);
        Assert.True(fire.LetGo);
        Assert.Equal((0, 0), effects.Count);
    }

    [Fact]
    public void AnEffectRefusedNowStartsLater()
    {
        // the particles are off, or their layer is not shown yet
        var particles = new FakeParticles { Refuses = true };
        var effects = new ObjectEffects(() => particles);
        effects.Add(new ObjectId(4, 0), "Fire", Vector3.Zero, (0, 0));
        effects.Update(null);
        particles.Refuses = false;
        effects.Update(null);
        Assert.Single(particles.Effects);
        effects.Clear();
        Assert.True(particles.Effects[0].LetGo);
    }

    static XDocument Visuals(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Sadk.sln"))) dir = dir.Parent;
        return XDocument.Load(Path.Combine(dir!.FullName, "src", "Base", "core.game", "assets", "visuals", name));
    }

    [Fact]
    public void OnlyTheGateOfTheMapObjectsBurns()
    {
        var looks = MapObjectVisuals.Parse(Visuals("map-objects.xml"));
        Assert.Equal("Fire", looks.EffectOf("gate"));
        Assert.Null(looks.EffectOf("tree"));
        Assert.Null(looks.EffectOf(null));
    }

    // ── a map script's effect (S 005aca40) ────────────────────────────────────────────────────────────────────────

    static MapGeometry Flat()
    {
        var m = new Sadk.Formats.Map.S2mMap { Width = 8, Height = 8, VertexWidth = 32, VertexHeight = 32, Heights = new int[32 * 32] };
        return new MapGeometry(m, (1.5f, 0.001f, 1.2990375f));
    }

    [Fact]
    public void AScriptsEffectStartsAtItsCellPlusItsOffset()
    {
        BaseSelection.Ensure();
        var (particles, geometry) = (new FakeParticles(), Flat());
        var ui = new ScriptUiPresenter(_ => { }, _ => true, 0) { Particles = particles, Geometry = geometry };
        ScriptUi Create(params object?[] args) => new(-1, "gfx.createParticel", args);
        // C08.lua names the effect and the cell; the offset is the function's own, in the axes of the original
        ui.Apply([Create("BuildingFireShort", 3.0, 2.0, -2.0, 4.0, 5.0), Create("Spawning", 3.0, 2.0, 0.0, 0.0, 0.0),
                  Create("Spawning", 80.0, 2.0, 0.0, 0.0, 0.0), Create("", 3.0, 2.0, 0.0, 0.0, 0.0)]);
        Assert.Equal(["BuildingFireShort", "Spawning"], particles.Effects.Select(e => e.Name));
        var cell = geometry.CellCenter(new MapPos(3, 2));
        AssertNear(cell + new Vector3(-2, 4, -5), particles.Effects[0].At.Origin);
        AssertNear(cell, particles.Effects[1].At.Origin);
        // let go without ending it: a finite effect runs out, an endless one stays
        Assert.All(particles.Effects, e => Assert.False(e.LetGo));
        // before the map is shown nothing starts
        new ScriptUiPresenter(_ => { }, _ => true, 0).Apply([Create("Spawning", 3.0, 2.0, 0.0, 0.0, 0.0)]);
    }

    // ── what lies in the ground (S 0068b220, S 0068ac10) ──────────────────────────────────────────────────────────

    static readonly GridRect[] FourBlocks = [new(0, 0, 4, 4), new(4, 0, 8, 4), new(0, 4, 4, 8), new(4, 4, 8, 8)];

    static ResourceHints Hints(uint seed = ResourceHints.Seed) => new(new Dictionary<int, string> { [5] = "Resource_Gemstones" }, 8, 25, new ParticleRandom(seed));

    // a clock whose game time stands at a value
    static PresentationClock At(double game)
    {
        var clock = new PresentationClock();
        clock.Advance(game, 0, paused: false);
        return clock;
    }

    [Fact]
    public void AHintComesEveryEightToTwentyFiveSecondsWhereGemstonesLie()
    {
        var hints = Hints();
        var gaps = new List<double>();
        double now = 0;
        for (int i = 0; i < 200; i++)
        {
            var hint = hints.Check(At(now), () => FourBlocks, c => c.X <= 4 ? new CellResource(3, 5) : new CellResource(3, 6));
            Assert.NotNull(hint);
            Assert.Equal("Resource_Gemstones", hint.Value.Effect);
            Assert.InRange(hint.Value.Cell.X, 0, 4);
            Assert.InRange(hint.Value.Cell.Y, 0, 8);
            // nothing until then, and the view is not even asked for
            Assert.Null(hints.Check(At(hints.NextCheck - 0.001), () => throw new InvalidOperationException(), _ => default));
            gaps.Add(hints.NextCheck - now);
            now = hints.NextCheck;
        }
        Assert.Equal((8.0, 25.0), (gaps.Min(), gaps.Max()));
        Assert.All(gaps, g => Assert.Equal(Math.Round(g), g, 9));
    }

    [Theory]
    [InlineData(0, 5)]                                           // mined out
    [InlineData(3, -1)]                                          // no kind
    [InlineData(3, 6)]                                           // a kind that does not sparkle
    public void WithoutACandidateTheNextCheckIsFourToEightSecondsAway(int amount, int type)
    {
        var hints = Hints();
        var gaps = new List<double>();
        double now = 0;
        for (int i = 0; i < 100; i++)
        {
            Assert.Null(hints.Check(At(now), () => FourBlocks, _ => new CellResource(amount, type)));
            gaps.Add(hints.NextCheck - now);
            now = hints.NextCheck;
        }
        Assert.Equal((4.0, 8.0), (gaps.Min(), gaps.Max()));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void TheSecondsBetweenTwoHintsAreTheGames(double speed)
    {
        // S 00527070 adds the frame's time times the speed to the time S 0068b220 compares: 1000 s of play at 60 frames a second
        const double frame = 1 / 60d;
        var (hints, clock, real, count) = (Hints(), new PresentationClock(), 0d, 0);
        void Frames(double seconds, bool paused)
        {
            for (double end = real + seconds; real < end; real += frame)
            {
                clock.Advance(frame * speed, real, paused);
                if (hints.Check(clock, () => FourBlocks, _ => new CellResource(3, 5)) is not null) count++;
            }
        }
        Frames(1000, paused: false);
        // whole seconds from 8 to 25, 16.5 on average, each waiting for the frame after it
        double expected = 1000 * speed / 16.5;
        Assert.InRange(count, expected * 0.9, expected * 1.1);
        int before = count;
        Frames(100, paused: true);
        Assert.Equal(before, count);
    }

    // a map of w × h cells whose west half lies under the sea, with a hill in the middle of the east half
    static MapData Coast(int w, int h)
    {
        int vw = 4 * w + 1, vh = 4 * h + 1;
        var map = new Sadk.Formats.Map.S2mMap
        {
            Width = w, Height = h, VertexWidth = vw, VertexHeight = vh, Heights = new int[vw * vh], Patterns = new int[w * h],
            GridStates = new uint[w * h], Territory = new int[w * h], Continent = new int[w * h],
        };
        int sea = new MapGeometry(map, (1.5f, 0.001f, 1.3f)).SeaLevel;
        for (int y = 0; y < vh; y++)
            for (int x = 0; x < vw; x++)
                map.Heights[y * vw + x] = x < vw / 2 ? sea - 500 : sea + 300 + (Math.Abs(x - 3 * vw / 4) < 20 && Math.Abs(y - vh / 2) < 20 ? 9000 : 0);
        return Rendering.MapDataTests.Shown(map);
    }

    static Plane[] Looking(Vector3 from, float pitch, float far)
    {
        var planes = new Plane[6];
        var camera = new Transform3D(new Basis(Vector3.Right, pitch), from);
        FrustumPlanes.ProjectionPlanes(Projection.CreatePerspective(45, 16f / 9f, 0.5f, far, flipFov: false), camera, planes);
        return planes;
    }

    [Fact]
    public void ACheckLooksAtTheRevealedBlocksInViewAboveTheSea()
    {
        using var map = Coast(200, 130);
        var g = map.Geometry;
        var fog = new FakeFog();
        for (int y = 0; y < 33; y++)
            for (int x = 0; x < 50; x++)
                if ((x + y) % 5 != 0) fog.Blocks.Add((x, y));
        var found = new List<GridRect>();
        foreach (var (cell, pitch, far) in new[] { (new MapPos(150, 90), -0.9f, 200f), (new MapPos(100, 129), -0.3f, 400f), (new MapPos(150, 65), -1.5f, 30f), (new MapPos(20, 60), -1.2f, 40f) })
        {
            var planes = Looking(g.CellCenter(cell) + new Vector3(0, 25, 0), pitch, far);
            // every block asked by itself, from the ground's own samples
            var expected = new HashSet<GridRect>();
            for (int by = 0; by * 4 < 130; by++)
                for (int bx = 0; bx * 4 < 200; bx++)
                {
                    var cells = new GridRect(bx * 4, by * 4, Math.Min(bx * 4 + 4, 199), Math.Min(by * 4 + 4, 129));
                    var block = map.Blocks[by * map.BlockColumns + bx];
                    if (fog.Blocks.Contains((bx, by)) && block.HighestHeight > g.SeaLevel && MirrorRequests.InFrustum(planes, block.Bounds)) expected.Add(cells);
                }
            ResourceHintView.BlocksInView(map, planes, fog, found);
            Assert.Equal(expected.Count, found.Count);
            Assert.Equal(expected, found.ToHashSet());
            Assert.All(found, b => Assert.True(b.X1 >= 100));
        }
        // the last view is over the sea alone; without a fog of war every block counts
        Assert.Empty(found);
        ResourceHintView.BlocksInView(map, Looking(g.CellCenter(new MapPos(150, 65)) + new Vector3(0, 25, 0), -1.5f, 200f), null, found);
        Assert.Contains(new GridRect(148, 64, 152, 68), found);
    }

    [Fact]
    public void GroundThatRisesIsFoundByTheNextCheck()
    {
        using var map = Coast(200, 130);
        var vertex = HexGrid.SampleVertex(new MapPos(22, 62));
        var planes = Looking(map.Geometry.CellCenter(new MapPos(22, 62)) + new Vector3(0, 25, 0), -1.5f, 200f);
        var found = new List<GridRect>();
        ResourceHintView.BlocksInView(map, planes, null, found);
        Assert.Empty(found);
        var (low, high) = map.HeightRange;
        map.Map.Heights[vertex.Y * map.Map.VertexWidth + vertex.X] = high + 100;
        map.HeightsChanged(vertex.X, vertex.Y, vertex.X, vertex.Y);
        Assert.Equal((low, high + 100), map.HeightRange);
        ResourceHintView.BlocksInView(map, planes, null, found);
        Assert.Equal([new GridRect(20, 60, 24, 64)], found);
    }

    [Fact]
    public void EveryBlockInViewDrawsOneCellXFirst()
    {
        var draws = new ParticleRandom(ResourceHints.Seed);
        var asked = new List<MapPos>();
        Hints().Check(At(0), () => FourBlocks, c =>
        {
            asked.Add(c);
            return CellResource.None;
        });
        Assert.Equal(FourBlocks.Select(b => new MapPos(draws.Range(b.X0, b.X1), draws.Range(b.Y0, b.Y1))), asked);
    }

    [Fact]
    public void ANameMeansItsFirstGoodByIdOrEveryOne()
    {
        // Goods.lua's three of each: the first by signed id is a tribe's for all but the gemstones
        var goods = new (uint Id, string Name)[]
        {
            (0xec5020be, "IronOre"), (0xaab683f3, "IronOre"), (0x55e952d3, "Stone"), (0x409ed753, "Stone"),
            (0xcb98c903, "Gemstones"), (0xd8021b93, "Gemstones"), (0x5afd26e3, "Gemstones"), (0x12345678, "Salt"),
        }.Select(g => (Id: unchecked((int)g.Id), g.Name)).OrderBy(g => g.Id).ToList();
        var looks = ResourceHintLooks.Parse(Visuals("resource-hints.xml"));
        Assert.Equal(["IronOre", "Gold", "Coal", "Stone", "Gemstones"], looks.Hints.Select(h => h.Good));
        Assert.False(looks.AllOfAName);
        var first = looks.EffectsOf(goods);
        Assert.Equal(new Dictionary<int, string>
        {
            [unchecked((int)0xaab683f3)] = "Resource_IronOre", [0x409ed753] = "Resource_Stone", [unchecked((int)0xcb98c903)] = "Resource_Gemstones",
        }, first);
        var all = (looks with { AllOfAName = true }).EffectsOf(goods);
        Assert.Equal(7, all.Count);
        Assert.Equal("Resource_IronOre", all[unchecked((int)0xec5020be)]);
        Assert.Empty(ResourceHintLooks.Parse(null).EffectsOf(goods));
    }

    /// <summary>
    /// Of what lies in a shipped map's ground only the gemstones sparkle, as in the original (kept by decision); with every good
    /// of a name iron ore, gold, coal and stone would too.
    /// </summary>
    [Fact]
    public void OnTheShippedMapsOnlyGemstonesSparkle()
    {
        if (!MatchKit.Available) return;
        var goods = MatchKit.Registry.EntriesById(BaseKinds.Good).Select(e => (e.Id, ((GoodDef)e.Definition).Name)).ToList();
        var looks = ResourceHintLooks.Parse(Visuals("resource-hints.xml"));
        var sparkling = looks.EffectsOf(goods);
        Assert.Equal(5, sparkling.Count);
        var common = (looks with { AllOfAName = true }).EffectsOf(goods);
        var types = MatchKit.Map("MP_2P_steinfjord").Map.GroundResources.Where(r => r.Amount != 0 && r.Type != -1).Select(r => r.Type).ToHashSet();
        Assert.All(types.Where(sparkling.ContainsKey), t => Assert.Equal("Resource_Gemstones", sparkling[t]));
        Assert.Superset(new HashSet<string> { "Resource_IronOre", "Resource_Gold", "Resource_Coal", "Resource_Stone" },
            types.Where(common.ContainsKey).Select(t => common[t]).ToHashSet());
        // the common goods the maps are made of
        foreach (uint id in new uint[] { 0xec5020be, 0x4f41c633, 0x7068dcd3, 0x55e952d3, 0xcb98c903 })
        {
            Assert.True(common.ContainsKey(unchecked((int)id)), $"{id:x8}");
            Assert.Equal(id == 0xcb98c903, sparkling.ContainsKey(unchecked((int)id)));
        }
    }
}
