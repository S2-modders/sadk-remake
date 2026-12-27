using System.Xml.Linq;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.LivingMap;

/// <summary>
/// core.game's <c>visuals/resource-hints.xml</c>: which goods in the ground sparkle and with which effect (the table
/// <c>CLandscape::ctor</c> S 0068ad40 makes of five good names), and which goods of a name count.
/// </summary>
/// <param name="Hints">the good names and their effects, in the document's order</param>
/// <param name="AllOfAName">every good of a name counts, not the first by id alone</param>
public sealed record ResourceHintLooks(IReadOnlyList<(string Good, string Effect)> Hints, bool AllOfAName)
{
    /// <summary>
    /// The presentation document's logical path.
    /// </summary>
    public const string DocumentPath = "visuals/resource-hints.xml";

    /// <summary>
    /// What the document gets wrong, in the game's log too.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The document of a render context, parsed once.
    /// </summary>
    public static ResourceHintLooks Of(RenderContext rc) => rc.Shared(() =>
    {
        var looks = Parse(rc.Document(DocumentPath), LookNames.Of(rc));
        rc.LogProblems(looks.Problems);
        return looks;
    });

    /// <param name="doc">the document; null: nothing sparkles</param>
    /// <param name="names">what it may name; null: anything</param>
    public static ResourceHintLooks Parse(XDocument? doc, LookNames? names = null)
    {
        var problems = new List<string>();
        var read = new LookReader(DocumentPath, problems, names);
        var hints = new List<(string Good, string Effect)>();
        foreach (var e in doc?.Root?.Elements("Hint") ?? [])
        {
            var (good, effect) = (e.Attribute("good"), e.Attribute("effect"));
            if (LookReader.Text(good) is null || LookReader.Text(effect) is null) read.Report(e, "a <Hint> without a good or an effect: left out");
            else if (read.Good(good, "<Hint>") is { } name && read.Effect(effect, $"<Hint good=\"{name}\">") is { } known) hints.Add((name, known));
        }
        var goods = doc?.Root?.Attribute("goods");
        if (LookReader.Text(goods) is not (null or "first" or "all")) read.Report(goods!, $"goods=\"{goods!.Value}\" is neither first nor all: first");
        var looks = new ResourceHintLooks(hints, LookReader.Text(goods) == "all");
        looks.Problems.AddRange(problems);
        return looks;
    }

    /// <summary>
    /// The effect of each good that sparkles. The original looks a name up once and takes the first good that carries it, walking
    /// its map of goods in ascending signed id order (<c>PropertiesDb::FindGoodIdByName</c> S 00545f50 → S 00545db0).
    /// <para>
    /// [original-bug] S 00545f50: three goods share each name, the common one the maps' ground is made of and one of each of two
    /// tribes, and for iron ore, gold, coal and stone a tribe's comes first, so those never match and only gemstones sparkle on
    /// the original's maps. core.game's document says <c>goods="all"</c>, so all five do; <c>goods="first"</c> is the original's.
    /// </para>
    /// Of two hints for one good the later counts, a mod's after the base game's.
    /// </summary>
    /// <param name="goodsById">the goods in ascending signed id order (<c>Registry.EntriesById</c>)</param>
    public IReadOnlyDictionary<int, string> EffectsOf(IEnumerable<(int Id, string Name)> goodsById)
    {
        var effects = new Dictionary<int, string>();
        var goods = goodsById as IReadOnlyCollection<(int Id, string Name)> ?? goodsById.ToList();
        foreach (var (name, effect) in Hints)
            foreach (var (id, _) in goods.Where(g => g.Name == name).Take(AllOfAName ? int.MaxValue : 1))
                effects[id] = effect;
        return effects;
    }
}

/// <summary>
/// The sparkles over what lies in the ground (<c>CLandscape::CollectResourceParticleCandidates</c> S 0068b220,
/// <c>SpawnRandomResourceParticle</c> S 0068ac10; sadk-resurrected docs/sim/particles.md §3.14): when the time has come, every
/// terrain block in view draws one of its cells, the cells drawn that hold a resource with an effect are the candidates, and one of
/// them plays it. After a check with a candidate the next one is <c>minTime</c> to <c>maxTime</c> seconds away, without one half
/// of <c>minTime</c> to <c>minTime</c>.
/// <para>
/// The seconds are the game's, which run with the game speed: the check compares with <c>Scene::realTime</c>, which in spite of its
/// name is the simulation's accumulated time (<c>NLogic::System +0x7c</c>, copied by <c>Scene::UpdateDetailFlagsAndTime</c>
/// S 0067f6b0; <c>NLogic::System::Update</c> S 00527070 adds the frame's time times the game speed to it) [known]. At speed 20 the
/// ground sparkles twenty times as often as at speed 1.
/// </para>
/// </summary>
/// <param name="effects">the effect of each good that sparkles (<see cref="ResourceHintLooks.EffectsOf"/>)</param>
/// <param name="minTime">the seconds between two hints at least (<c>graphics.xml &lt;ResourceFX minTime&gt;</c>, S 00881554)</param>
/// <param name="maxTime">the seconds between two hints at most (<c>maxTime</c>, S 00881558)</param>
/// <param name="stream">the draws; the process's own (<see cref="Process"/>) when null</param>
public sealed class ResourceHints(IReadOnlyDictionary<int, string> effects, int minTime, int maxTime, ParticleRandom? stream = null)
{
    /// <summary>
    /// The seed of the hints' generator S 0088d47c.
    /// </summary>
    public const uint Seed = 0x400;

    /// <summary>
    /// The hints' own generator: seeded once per run of the program and drawn from by nothing else, so no two matches of a run
    /// sparkle alike.
    /// </summary>
    public static ParticleRandom Process { get; } = new(Seed);

    readonly ParticleRandom draws = stream ?? Process;
    readonly List<(MapPos Cell, string Effect)> candidates = new();

    /// <summary>
    /// The game time of the next check, in seconds (0 at the start: the first frame checks).
    /// </summary>
    public double NextCheck { get; private set; }

    /// <summary>
    /// The hint to play now, or null: nothing is due, or nothing that sparkles was drawn.
    /// </summary>
    /// <param name="clock">the renderer's clock: its game time counts, and nothing is due while it is paused</param>
    /// <param name="blocks">the blocks in view that are revealed and not all under water, each its cells with both corners
    /// (<c>TerrainCell x0..y1</c>, shared with its neighbours); asked for only when a check is due</param>
    /// <param name="at">what lies in the ground of a cell; <see cref="CellResource.None"/> off the map and where the viewing player
    /// has not explored</param>
    public (MapPos Cell, string Effect)? Check(IPresentationClock clock, Func<IReadOnlyList<GridRect>> blocks, Func<MapPos, CellResource> at)
    {
        double now = clock.Game;
        if (clock.Paused || now < NextCheck) return null;
        candidates.Clear();
        foreach (var b in blocks())
        {
            int x = draws.Range(b.X0, b.X1), y = draws.Range(b.Y0, b.Y1);
            var cell = new MapPos(x, y);
            var r = at(cell);
            if (r.Amount != 0 && r.Type != -1 && effects.TryGetValue(r.Type, out var effect)) candidates.Add((cell, effect));
        }
        NextCheck = now + (candidates.Count > 0 ? draws.Range(minTime, maxTime) : draws.Range(minTime / 2, minTime));
        return candidates.Count > 0 ? candidates[draws.Range(0, candidates.Count - 1)] : null;
    }
}

/// <summary>
/// <see cref="ResourceHints"/> over a match's shown map: the blocks of the camera's view that the fog of war reveals, the ground of
/// the grid mirror, the effect at the cell's centre as a one-shot. The match part <see cref="BaseMatchParts.ResourceHints"/> runs it
/// once per frame.
/// <para>
/// A block behind a mountain counts, which the original's horizon test (S 006db220) leaves out [deviation: presentation only, a hint
/// more behind a ridge].
/// </para>
/// </summary>
public sealed class ResourceHintView
{
    /// <summary>
    /// The blocks a side of a region, whose box is tested before its blocks'.
    /// </summary>
    public const int RegionBlocks = 16;

    readonly MatchContext match;
    readonly ResourceHints hints;
    readonly IParticles particles;
    readonly FogOfWar.IFogOfWar? fog;
    readonly FrustumPlanes frustum = new();
    readonly List<GridRect> inView = new();
    readonly Func<IReadOnlyList<GridRect>> blocks;
    readonly Func<MapPos, CellResource> at;

    ResourceHintView(MatchContext match, ResourceHints hints, IParticles particles)
    {
        this.match = match;
        this.hints = hints;
        this.particles = particles;
        fog = match.Renderer.Services.Get<FogOfWar.IFogOfWar>();
        blocks = InView;
        at = At;
        // read once while the match loads: the map keeps both current from then on
        _ = match.Map.HeightRange;
    }

    /// <summary>
    /// The hints of a match; null when nothing sparkles in its mod set or the renderer draws no particles.
    /// </summary>
    public static ResourceHintView? Of(MatchContext c)
    {
        if (c.Renderer.Services.Get<IParticles>() is not { } particles) return null;
        var effects = ResourceHintLooks.Of(c.Render).EffectsOf(c.Map.Registry.EntriesById(BaseKinds.Good)
            .Select(e => (e.Id, (e.Definition as GoodDef)?.Name ?? "")).ToList());
        if (effects.Count == 0) return null;
        var settings = c.Map.Settings;
        return new(c, new ResourceHints(effects, settings.ResourceFxMinTime, settings.ResourceFxMaxTime), particles);
    }

    /// <summary>
    /// A frame: a check when its time has come, and its hint.
    /// </summary>
    public void Frame()
    {
        if (match.Grids is null || hints.Check(match.Renderer.Clock, blocks, at) is not { } hint) return;
        particles.OneShot(hint.Effect, match.Geometry.CellCenter(hint.Cell));
    }

    CellResource At(MapPos cell) =>
        match.Grids is { } grids && grids.InMap(cell) && fog?.ShowsCell(cell.X, cell.Y) != false ? grids.ResourceAt(cell) : CellResource.None;

    List<GridRect> InView()
    {
        BlocksInView(match.Map, frustum.Read(match.Renderer.Camera), fog, inView);
        return inView;
    }

    /// <summary>
    /// The terrain blocks a check draws a cell of (the visible cells of S 0068b220 with their two tests): in the frustum, revealed,
    /// and with something above the sea (<c>IsMaxHeightAtOrBelowSeaLevel</c> S 006b4f70), as the cells they span, both corners
    /// inclusive: a block's far corner is its neighbour's near one.
    /// </summary>
    /// <param name="map">the shown map, whose blocks have their boxes and heights (<see cref="MapData.Blocks"/>)</param>
    /// <param name="planes">the camera's frustum, its planes facing out</param>
    /// <param name="fog">the fog of war, or null without one</param>
    /// <param name="into">filled anew, row by row in each region</param>
    public static void BlocksInView(MapData map, ReadOnlySpan<Plane> planes, FogOfWar.IFogOfWar? fog, List<GridRect> into)
    {
        into.Clear();
        const int side = MapGeometry.BlockCells;
        var all = map.Blocks;
        int across = map.BlockColumns, down = all.Count / across, sea = map.Geometry.SeaLevel;
        int lastX = map.Map.Width - 1, lastY = map.Map.Height - 1;
        var (low, high) = map.HeightRange;
        float bottom = low * map.Geometry.HeightScale, height = high * map.Geometry.HeightScale - bottom;
        for (int ry = 0; ry < down; ry += RegionBlocks)
            for (int rx = 0; rx < across; rx += RegionBlocks)
            {
                int toX = Math.Min(rx + RegionBlocks, across), toY = Math.Min(ry + RegionBlocks, down);
                var region = all[ry * across + rx].Bounds.Merge(all[(toY - 1) * across + toX - 1].Bounds);
                region = new Aabb(region.Position with { Y = bottom }, region.Size with { Y = height });
                if (!MirrorRequests.InFrustum(planes, region)) continue;
                for (int by = ry; by < toY; by++)
                    for (int bx = rx; bx < toX; bx++)
                    {
                        if (fog?.ShowsBlock(bx, by) == false) continue;
                        var block = all[by * across + bx];
                        if (block.HighestHeight <= sea || !MirrorRequests.InFrustum(planes, block.Bounds)) continue;
                        into.Add(new(bx * side, by * side, Math.Min((bx + 1) * side, lastX), Math.Min((by + 1) * side, lastY)));
                    }
            }
    }
}
