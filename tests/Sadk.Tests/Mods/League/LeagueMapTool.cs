using System.Text;
using System.Xml.Linq;
using Core.Game;
using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.MapScript;
using Core.Game.Village;
using Core.MapEditor;
using Core.MapEditor.Content;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;
using Design = Sadk.Tests.Mods.League.LeagueMapDesign;
using Paint = Sadk.Tests.Mods.League.LeagueMapGround;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// Makes the map "League of Settlers" (src/Mods/League/README.md) as one package that carries the mod <c>league</c>. A tool hosted
/// by the test project, which has the map editor's code and the converted installation at hand; it runs only when asked:
/// <code><![CDATA[
/// LEAGUE_MAP=1   dotnet test tests/Sadk.Tests --no-build --filter "FullyQualifiedName~LeagueMapTool"   # the map from nothing
/// LEAGUE_MAP=mod dotnet test ...   # the same map with the mod, the script and the texts as they are now
/// ]]></code>
/// <para>
/// The mod is packed as the game folder has it (<c>src/Sadk.Game/mods/league</c>, after <c>tools/build.sh all</c>). The files go to
/// <c>~/scratch/league/map</c>, or to the folder <c>LEAGUE_MAP_OUT</c> names; <c>LEAGUE_MAP_PREVIEW</c> names a picture that becomes the
/// package's preview in place of the drawn one (the map editor's File, Render map, 128 x 128).
/// </para>
/// <para>
/// The ground of the lane is the map's own (<see cref="LeagueMapGround"/>), carried beside the mod as the map's content mod. What
/// marks the lane is ground too, since nothing stands where one walks: the road along it, a ring of flagstones where a tower's reach
/// ends (<c>TowerRange</c> of <c>defs/lane.xml</c>: a changed range asks for the map made anew), a line and a circle at the middle.
/// </para>
/// </summary>
public sealed class LeagueMapTool(ITestOutputHelper output)
{
    public const string Name = "League of Settlers";

    static string? Mode => Environment.GetEnvironmentVariable("LEAGUE_MAP");

    static string Out => Environment.GetEnvironmentVariable("LEAGUE_MAP_OUT")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scratch/league/map");

    static string PackageFile => Path.Combine(Out, Name + ".sadkmap");

    // the map's identity: the same map however often it is made
    static readonly Guid Identity = new("6c656167-7565-4d61-9000-736574746c72");

    static readonly Lazy<OwnContent> own = new(() => Paint.Content(Identity));

    // the base game's registry with the map's own grounds
    static readonly Lazy<Sadk.Engine.Registry.Registry> registry = new(() => MatchKit.RegistryWith(to =>
        Assert.Empty(XmlDefinitions.Apply(to, own.Value.ModId, DataSubStage.Definitions, [("defs/content.xml", own.Value.Files()["defs/content.xml"])])))!);

    [Fact]
    public void Make()
    {
        if (Mode is null) return;
        Assert.True(MatchKit.Available, "the tool needs the converted installation");
        Directory.CreateDirectory(Out);
        if (Mode == "mod") Repack();
        else Generate();
        Check();
    }

    // ── the map ──────────────────────────────────────────────────────────────────────────────────────────────────────

    // what a cell is, for what is put on it and for the drawn picture
    enum Ground { Road, Yard, Flags, Verge, Wild, Rock, Mesa, Ice, Water, Peak, Oasis }

    static readonly string[] Tribes = ["scots", "egyptians"], Towers = ["tower", "towerClay"];

    readonly Dictionary<MapPos, Ground> grounds = new();

    void Generate()
    {
        var reg = registry.Value;
        var problems = new List<string>();
        RegistryEntry Entry(string kind, string key)
        {
            if (reg.Entries(kind).FirstOrDefault(e => e.Key == key) is { } e) return e;
            problems.Add($"the converted installation has no {kind} {key}");
            return reg.Entries(kind)[0];
        }
        int[] P(params string[] keys) => keys.Select(k => Entry(BaseKinds.Pattern, "pattern_" + k).Id).ToArray();
        int[] Own(string key) => [reg.Get(BaseKinds.Pattern, own.Value.KeyOf(key)).Id];
        RegistryEntry[] Doodads(params string[] keys) => keys.Select(k => Entry(BaseKinds.Doodad, "doodad_" + k)).ToArray();
        RegistryEntry[] Trees(params string[] keys) => keys.Select(k => Entry(BaseKinds.Deposit, "tree_" + k)).ToArray();

        var textures = new Dictionary<Ground, (int[] West, int[] Middle, int[] East)>
        {
            [Ground.Road] = (Own(Paint.Ice), Own(Paint.Path), Own(Paint.Sand)),
            [Ground.Yard] = (Own(Paint.Snow), P("meadow3"), Own(Paint.Sand)),
            [Ground.Flags] = (Own(Paint.IceFlags), Own(Paint.MeadowFlags), Own(Paint.SandFlags)),
            [Ground.Verge] = (Own(Paint.Snow), P("meadow3", "meadow1", "meadow7"), P("sand3")),
            [Ground.Wild] = ([.. Own(Paint.Snow), .. Own(Paint.Snow), .. P("s_rock_00")], P("meadow", "meadow1", "meadow3", "meadow7"), P("sand2", "sand2", "sand4")),
            [Ground.Rock] = (Own(Paint.Glacier), P("rock1", "rock7"), Own(Paint.RedRock)),
            [Ground.Mesa] = (P("snow"), P("rock1"), P("m_ground_00")),
            [Ground.Ice] = (P("s_ice_00", "s_ice_02", "s_ice_01"), P("s_ice_00"), P("s_ice_00")),
            [Ground.Water] = (P("seaground4"), P("seaground1", "seaground3"), P("seaground1")),
            [Ground.Peak] = (P("snow"), P("snow"), P("snow")),
            [Ground.Oasis] = (P("meadow3"), P("meadow3"), P("meadow3", "meadow1", "meadow")),
        };
        var forests = (West: Trees("21", "22", "23", "24", "25", "26"), Middle: Trees("28", "29", "30", "31", "32", "33", "34", "35", "14", "14"), East: Trees("09", "10"), Shore: Trees("27", "28", "14"));
        var walls = (West: Doodads("rockHighland_00", "rockHighland_01", "rockHighland_02", "rockHighland_03"), Middle: Doodads("rock_0", "rock_1", "rock_2", "rock_3"),
            East: Doodads("medrock_0", "medrock_1", "medrock_2", "medrock_3"));
        // the stones along the lane's edge: one large, the smaller ones between
        var posts = (West: Doodads("rockHighland_03", "rockHighland_01"), Middle: Doodads("rock_3", "rock_1"), East: Doodads("medrock_3", "medrock_1"));
        var pebbles = (West: Doodads("stoneHighland_00", "stoneHighland_01", "stoneHighland_02", "stoneHighland_03", "stoneHighland_04"), Middle: Doodads("stones_4", "stones_5", "stones_6", "stones_7"),
            East: Doodads("stones_0", "stones_1", "stones_2", "stones_3"));
        var verge = (West: Doodads("stoneHighland_00", "stoneHighland_01", "stoneHighland_02", "fernHighland_02"),
            Middle: Doodads("greenery_3", "greenery_4", "greenery_6", "greenery_7", "greenery_9", "greenery_10", "greenery_12", "greenery_13", "greenery_15", "greenery_16", "plants_7", "bush_0"),
            East: Doodads("agave_0", "agave_1", "agave_2", "bones_0", "bones_1", "bones_2", "stones_0", "plants_0", "plants_1", "med_greenery_0"));
        var wild = (West: Doodads("fernHighland_00", "stoneHighland_00", "deadtree_0"), Middle: Doodads("plants_5", "plants_3", "plants_8", "plants_10", "bush_0", "greenery_16"),
            East: Doodads("plants_0", "plants_1", "plants_2", "plants_12", "agave_0", "agave_1", "bones_3", "deadtree_1"));
        var reeds = Doodads("swamp_2", "swamp_3", "swamp_4", "waterplant_0", "waterplant_1", "waterplant_2");
        var lilies = Doodads("waterlily_0", "waterlily_1");
        var floes = Doodads("ice_01static", "ice_02static", "ice_03static", "ice_04static", "ice_05static", "ice_06moving", "ice_07moving", "ice_08moving", "ice_09moving");
        var bergs = Doodads("iceberg_00", "iceberg_01");
        var ducks = Doodads("duck_00", "duck_01");
        RegistryEntry tent = Doodads("tent")[0], chest = Doodads("chest")[0], gate = Doodads("gate_0")[0], wreck = Doodads("wreck_1")[0], toEast = Doodads("fingerpost_0")[0], toWest = Doodads("fingerpost_4")[0];
        var tribes = Tribes.Select(k => Entry(BaseKinds.Tribe, k)).ToArray();
        var towers = Towers.Select(k => Entry(BaseKinds.Building, k)).ToArray();
        var castle = Entry(BaseKinds.Building, "castle");
        var token = Entry(BaseKinds.Good, "water");
        Assert.True(problems.Count == 0, string.Join("\n", problems));

        // ── heights and textures ─────────────────────────────────────────────────────────────────────────────────────
        const int w = Design.Width, h = Design.Height;
        var m = NewMaps.Create(reg, Name, w, h, textures[Ground.Yard].Middle[0]);
        m.Info.Guid = Identity.ToByteArray();
        Parallel.For(0, m.VertexHeight, vy =>
        {
            for (int vx = 0; vx < m.VertexWidth; vx++)
            {
                var (u, v) = Design.Of(new FinePos(vx, vy));
                m.Heights[vy * m.VertexWidth + vx] = (int)Design.HeightAt(u, v);
            }
        });
        MapPos[] bases = [Design.CellFor(0, Design.BaseAlong, 0), Design.CellFor(1, Design.BaseAlong, 0)];
        MapPos[] towerAt = [Design.CellFor(0, Design.TowerAlong, Design.TowerAcross), Design.CellFor(1, Design.TowerAlong, Design.TowerAcross)];
        int reach = TowerRange;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = new MapPos(x, y);
                grounds[c] = GroundAt(m, c, bases, towerAt, reach);
            }
        // a cell of road that the marks cut off from the rest is no road
        foreach (var c in grounds.Keys.Where(c => grounds[c] == Ground.Road && HexGrid.Neighbours(c).Count(n => grounds.GetValueOrDefault(n) == Ground.Road) < 2).ToList()) grounds[c] = Ground.Verge;
        foreach (var (c, g) in grounds)
        {
            var (u, v) = Design.Of(c);
            m.Patterns[c.Y * w + c.X] = Pick(Side(textures[g], u, v), u / 3.5f, v / 3.5f, 901, Design.Hash(c.X, c.Y, 902));
        }

        var s = NewMaps.Session(MatchKit.Catalog(), reg, m);
        var edit = s.Edit;
        edit.Begin("league");

        // ── the players, their buildings and the named points ────────────────────────────────────────────────────────
        foreach (var t in reg.Entries(BaseKinds.Tribe)) edit.SetInitialGoods(t.Id, [(token.Id, 1)]);   // nothing to build with
        for (int team = 0; team < 2; team++)
        {
            edit.AddStartPosition(bases[team]);
            edit.SetPlayerKind(team, team == 0 ? SlotKind.LocalHuman : SlotKind.Computer);
            edit.SetPlayerTribe(team, tribes[team].Id);
            edit.SetPlayerAiLevel(team, 0);
            Assert.Equal(BuildingCheck.Ok, edit.CheckBuilding(castle, team, bases[team]));
            Assert.True(edit.AddBuilding(castle, team, bases[team]).IsValid);
            Assert.Equal(BuildingCheck.Ok, edit.CheckBuilding(towers[team], team, towerAt[team]));
            Assert.True(edit.AddBuilding(towers[team], team, towerAt[team]).IsValid);
        }
        var points = new List<(string Name, MapPos Cell)>();
        for (int team = 0; team < 2; team++)
        {
            points.Add(("base" + team, bases[team]));
            points.Add(("tower" + team, towerAt[team]));
            points.Add(("spawn" + team, Design.CellFor(team, Design.BaseAlong + 6, 0)));
            points.Add(("shop" + team, Design.CellFor(team, Design.BaseAlong + 0.5f, 6)));
        }
        for (int i = 0; i <= 6; i++)
            points.Add(("lane" + i, i <= 3 ? Design.CellFor(0, -24 + 8 * i, 0) : Design.CellFor(1, -24 + 8 * (6 - i), 0)));
        foreach (var (name, cell) in points) Assert.True(edit.AddPoint(name, cell), $"the point {name} at {cell}");
        for (int team = 0; team < 2; team++)
        {
            // the shop: a tent behind the point, chests beside it
            Put(tent, Design.CellFor(team, Design.BaseAlong + 0.5f, 7.6f).SampleVertex);
            foreach (float at in new[] { -1.4f, 2.2f }) Put(chest, Design.CellFor(team, Design.BaseAlong + at, 7).SampleVertex);
        }

        // ── the rim closed: what one could still walk out by gets a rock ─────────────────────────────────────────────
        int plugs = 0;
        HashSet<MapPos> lane;
        while (true)
        {
            lane = Reachable(edit.Map, points.First(p => p.Name == "spawn0").Cell);
            var leaks = lane.Where(c => Beyond(c) > 0.75f).OrderBy(Beyond).ThenBy(c => c.Y).ThenBy(c => c.X).ToList();
            if (leaks.Count == 0) break;
            var at = leaks[0];
            var (u, v) = Design.Of(at);
            var rocks = Side(walls, u, v);
            Assert.True(Put(rocks[plugs % rocks.Length], at.SampleVertex), $"no rock on {at}");
            Assert.True(++plugs < 200, "the rim leaks everywhere");
        }

        // ── the marks beside the lane ────────────────────────────────────────────────────────────────────────────────
        // the cells just outside of what one can walk on, along the lane
        var rim = Cells().Where(c => !lane.Contains(c) && HexGrid.Neighbours(c).Any(lane.Contains)).OrderBy(c => Place(c).Along).ThenBy(c => c.Y).ThenBy(c => c.X).ToList();
        var marked = new List<MapPos>();
        int trees = 0, doodads = 0, marks = 0;
        // the middle: the gate on the wall behind it, a rock at both ends of its line, the way in both directions
        Mark(gate, Design.CellFor(0, 0, Design.GateAcross));
        foreach (float across in new[] { 7f, -7f }) Mark(walls.Middle[2], Nearest(Design.CellFor(0, 0, across)));
        Mark(toEast, Nearest(Design.CellFor(0, 2.5f, 7)));
        Mark(toWest, Nearest(Design.CellFor(0, -2.5f, 7)));
        // where a tower's reach ends at the lane's edge: a large rock on both sides of the ring's ends
        foreach (var tower in towerAt)
            foreach (var c in rim.Where(c => HexGrid.Distance(c, tower) == reach))
                if (Clear(c, 3)) Mark(Side(walls, c)[0], c);
        // a stone every few cells, every third a large one
        foreach (bool north in new[] { true, false })
        {
            int n = 0;
            foreach (var c in rim.Where(c => Design.Seaward(Design.Of(c).U, Design.Of(c).V) <= 0 == north))
            {
                if (!Clear(c, 3) || points.Min(p => HexGrid.Distance(p.Cell, c)) <= 1) continue;
                bool large = n % 3 == 0;
                Mark(large ? Side(posts, c)[n / 3 % 2] : Side(pebbles, c)[n % 4], c, lean: !large);
                n++;
            }
        }

        // ── the dressing: beyond the lane only ───────────────────────────────────────────────────────────────────────
        foreach (var c in Cells())
        {
            if (lane.Contains(c)) continue;
            var (u, v) = Design.Of(c);
            float beyond = Beyond(c), roll = Design.Hash(c.X, c.Y, 911), pick = Design.Hash(c.X, c.Y, 912), sea = Design.Seaward(u, v);
            var g = grounds[c];
            int height = edit.Map.SampleHeight(c);
            T One<T>(T[] of) => of[(int)(pick * of.Length)];
            // trees: woods behind the wall, thick at its edge in the meadow; palms on the oasis, few in the desert
            float grove = Design.Fbm(u / 6, v / 6, 2, 921);
            var (snow, sand) = Design.Biome(u, v);
            bool gateStands = HexGrid.Distance(c, Design.CellFor(0, 0, Design.GateAcross)) <= 2;
            float chance = g is Ground.Peak or Ground.Ice or Ground.Water || gateStands ? 0
                : g == Ground.Oasis ? 0.55f
                : sand > 0.5f ? (beyond < 4 ? 0.13f : grove > 0.1f ? 0.10f : 0.02f)
                : snow > 0.5f ? (beyond < 1.2f ? 0.25f : grove > -0.25f ? 0.55f : 0.20f)
                : beyond < 4 ? 0.62f : grove > -0.25f ? 0.5f : 0.2f;
            if (roll < chance && Clear(c, 1))
            {
                var type = One(g != Ground.Oasis && snow <= 0.5f && sand <= 0.5f && sea > 0 ? forests.Shore : Side(forests.West, forests.Middle, forests.East, u, v));
                if (edit.CanPlaceDepositOnLand(c, (DepositDef)type.Definition!)) { edit.AddDeposit(type, c); trees++; continue; }
            }
            roll = Design.Hash(c.X, c.Y, 915);
            if (g == Ground.Water)
            {
                if (snow > 0.35f)
                {
                    if (roll < 0.10f && beyond > 9) Drop(One(bergs));
                    else if (roll < 0.62f) Drop(One(floes));
                }
                else if (height > -900 && roll < 0.40f) Drop(One(reeds));
                else if ((sand < 0.5f || u > 84) && roll < 0.15f) Drop(One(lilies));
                else if ((sand < 0.5f || u > 84) && roll < 0.17f) Drop(One(ducks));
            }
            else if (g == Ground.Ice) { if (roll < 0.035f && beyond > 2) Drop(One(bergs)); else if (roll < 0.06f) Drop(One(pebbles.West)); }
            else if (g == Ground.Oasis) { if (roll < 0.6f) Drop(One(pick < 0.5f ? verge.Middle : reeds)); }
            else if (g == Ground.Peak) { }
            else if (snow > 0.5f && beyond > 1.4f && roll < 0.035f) Drop(One(bergs));
            else if (sand > 0.5f && beyond > 1.4f && roll < 0.05f) Drop(One(walls.East));
            else if (beyond < 1.6f) { if (roll < (snow > 0.5f ? 0.08f : sand > 0.5f ? 0.22f : 0.55f)) Drop(One(Side(verge, c))); }
            else if (roll < 0.16f) Drop(One(Side(wild, c)));

            void Drop(RegistryEntry type)
            {
                bool blocks = ((DoodadDef)type.Definition!).Blocking;
                if (blocks && !Clear(c, 2)) return;
                if (Put(type, blocks ? c.SampleVertex : new FinePos(c.SampleVertex.X + (int)(Design.Hash(c.X, c.Y, 913) * 4) - 1, c.SampleVertex.Y + (int)(Design.Hash(c.X, c.Y, 914) * 4) - 1))) doodads++;
            }
        }
        // what the lake kept
        var (wu, wv) = Design.Beside(5, -13);
        Put(wreck, Design.CellAt(wu, wv).SampleVertex);

        edit.RefreshForSave();
        edit.End();
        Assert.True(lane.SetEquals(Reachable(edit.Map, points.First(p => p.Name == "spawn0").Cell)), "the dressing changed the lane");

        // ── the package ──────────────────────────────────────────────────────────────────────────────────────────────
        var exported = EditorWorlds.ExportMap(s.World, s.Opened);
        output.WriteLine($"{w} x {h} cells, {lane.Count} on the lane and in the yards, {plugs} rocks close the rim; {marks} marks beside it; {trees} trees, {doodads} doodads");
        int uneven = lane.Count(c => !lane.Contains(Design.Turned(c)));
        output.WriteLine($"cells of the lane the other team has not at the same place (buildings and tents included): {uneven}");
        foreach (var (name, cell) in points) output.WriteLine($"  {name} {cell.X},{cell.Y}");
        output.WriteLine($"  castle {castle.Key}, towers {towers[0].Key} and {towers[1].Key}");
        File.WriteAllBytes(Path.Combine(Out, "preview-drawn.png"), LeagueMapPicture.Draw(exported, 1024, Colour, trees: exported.Deposits.Select(d => (d.Cell.X, d.Cell.Y))));
        byte[] preview = PreviewFile() ?? LeagueMapPicture.Draw(exported, 128, Colour, trees: []);
        Write(exported, preview, Surroundings(m), null);

        IEnumerable<MapPos> Cells() => Enumerable.Range(1, h - 2).SelectMany(y => Enumerable.Range(1, w - 2).Select(x => new MapPos(x, y)));

        MapPos Nearest(MapPos to) => rim.MinBy(c => (HexGrid.Distance(c, to), c.Y, c.X));

        bool Clear(MapPos c, int cells) => marked.All(at => HexGrid.Distance(at, c) >= cells);

        // a mark never stands on the lane; the smaller ones lean to it from their cell
        void Mark(RegistryEntry type, MapPos c, bool lean = false)
        {
            Assert.DoesNotContain(c, lane);
            var at = c.SampleVertex;
            if (lean && HexGrid.Neighbours(c).Where(lane.Contains).ToList() is { Count: > 0 } beside)
                at = new FinePos(at.X + Math.Sign(beside.Sum(n => n.SampleVertex.X) - beside.Count * at.X), at.Y + Math.Sign(beside.Sum(n => n.SampleVertex.Y) - beside.Count * at.Y));
            if (Put(type, at)) { marks++; marked.Add(c); }
        }

        bool Put(RegistryEntry type, FinePos at)
        {
            if (!edit.CanPlaceDoodad(type, at)) return false;
            edit.AddDoodad(type, at);
            return true;
        }
    }

    static float Beyond(MapPos c)
    {
        var (u, v) = Design.Of(c);
        return Design.Rim(u, v).Beyond;
    }

    // how far a tower shoots, in cells, as the lane war's data has it
    static int TowerRange => (int)XDocument.Load(Path.Combine(Repository, "src/Mods/League/defs/lane.xml")).Descendants("LeagueLane").Single().Attribute("TowerRange")!;

    static (float Along, float Across) Place(MapPos c)
    {
        var (u, v) = Design.Of(c);
        return Place(u, v);
    }

    // what the ground of a cell is
    static Ground GroundAt(S2mMap m, MapPos c, MapPos[] bases, MapPos[] towers, int reach)
    {
        var (u, v) = Design.Of(c);
        var (beyond, _) = Design.Rim(u, v);
        var (snow, sand) = Design.Biome(u, v);
        int height = m.HeightAt(c.SampleVertex.X, c.SampleVertex.Y);
        bool sea = Design.Seaward(u, v) > 0;
        if (Design.OnIce(u, v, beyond, snow) && snow > 0.3f && height > m.MinHeight) return Ground.Ice;
        if (height < m.MinHeight) return Ground.Water;
        float edge = 0.25f * Design.Noise(u, v, 931);
        if (beyond < 0.15f)
        {
            // the marks in the ground: where a tower's reach ends, the line across the middle and the circle around it
            if (towers.Any(t => HexGrid.Distance(t, c) == reach)) return Ground.Flags;
            int middle = HexGrid.Distance(Design.Centre, c);
            var (along, across) = Place(u, v);
            if (middle is 0 or 3 || middle > 3 && MathF.Abs(along) <= 0.5f) return Ground.Flags;
            // firm ground around the buildings, the road along the middle from yard to yard, the biome's own beside it
            if (bases.Min(b => HexGrid.Distance(b, c)) <= 4 || towers.Min(t => HexGrid.Distance(t, c)) <= 1) return Ground.Yard;
            if (MathF.Abs(across) < Design.RoadHalf + 2 * edge && MathF.Abs(along) < Design.Half) return Ground.Road;
            return Ground.Verge;
        }
        if (sea) return snow <= 0.5f && Design.Oasis(u, v, beyond) > 0 ? Ground.Oasis : Ground.Wild;
        bool wall = beyond < 1.5f + edge;
        int steep = Steep(m, c);
        if (snow > 0.5f) return height > 12500 + 900 * edge ? Ground.Peak : wall || steep > 2600 ? Ground.Rock : Ground.Wild;
        if (sand > 0.5f)
        {
            // the mesas' sides are red rock wherever they rise, their tops red earth
            float table = Design.Table(u, v, beyond);
            return wall || table is > 4.1f and < 6.4f or > 7.7f and < 10 ? Ground.Rock : table >= 6.4f ? Ground.Mesa : Ground.Wild;
        }
        return wall || steep > 1700 ? Ground.Rock : Ground.Wild;
    }

    static (float Along, float Across) Place(float u, float v)
    {
        var (_, along) = Design.Rim(u, v);
        var (lu, lv) = Design.Beside(along, 0);
        return (along, MathF.Sqrt((u - lu) * (u - lu) + (v - lv) * (v - lv)));
    }

    // the greatest step to a neighbour
    static int Steep(S2mMap m, MapPos c)
    {
        int here = m.HeightAt(c.SampleVertex.X, c.SampleVertex.Y), most = 0;
        for (int dir = 0; dir < HexGrid.Directions; dir++)
        {
            var n = HexGrid.Step(c, dir);
            if (n.X >= 0 && n.Y >= 0 && n.X < m.Width && n.Y < m.Height) most = Math.Max(most, Math.Abs(m.HeightAt(n.SampleVertex.X, n.SampleVertex.Y) - here));
        }
        return most;
    }

    static T Side<T>((T West, T Middle, T East) of, float u, float v) => Side(of.West, of.Middle, of.East, u, v);

    static T Side<T>((T West, T Middle, T East) of, MapPos c)
    {
        var (u, v) = Design.Of(c);
        return Side(of, u, v);
    }

    static T Side<T>(T west, T middle, T east, float u, float v)
    {
        var (snow, sand) = Design.Biome(u, v);
        return snow > 0.5f ? west : sand > 0.5f ? east : middle;
    }

    // one of a set in patches with ragged edges, the first the most
    static int Pick(int[] of, float x, float y, uint seed, float roll)
    {
        float at = Math.Clamp(MathF.Abs(Design.Fbm(x, y, 2, seed)) * 1.7f + (roll - 0.5f) * 0.25f, 0, 0.999f);
        return of[(int)(at * of.Length)];
    }

    // the cells one can walk to from a cell, by the bits a settler's step asks (MapGrid.IsWalkable)
    static HashSet<MapPos> Reachable(MapSystem map, MapPos from)
    {
        var seen = new HashSet<MapPos> { from };
        var open = new Queue<MapPos>([from]);
        while (open.TryDequeue(out var c))
            for (int dir = 0; dir < HexGrid.Directions; dir++)
            {
                var n = HexGrid.Step(c, dir);
                if (map.InMap(n) && map.Grid.IsWalkable(MapGrid.Of(n)) && seen.Add(n)) open.Enqueue(n);
            }
        return seen;
    }

    (int R, int G, int B) Colour(MapPos c)
    {
        var (u, v) = Design.Of(c);
        return grounds[c] switch
        {
            Ground.Road => Side((150, 200, 232), (158, 128, 88), (226, 190, 124), u, v),
            Ground.Flags => Side((112, 128, 150), (150, 146, 130), (176, 112, 78), u, v),
            Ground.Yard or Ground.Verge => Side((238, 243, 249), (128, 178, 70), (240, 212, 142), u, v),
            Ground.Wild => Side((228, 236, 246), (96, 150, 58), (232, 206, 124), u, v),
            Ground.Rock => Side((132, 180, 212), (126, 122, 108), (178, 92, 58), u, v),
            Ground.Mesa => (206, 124, 70),
            Ground.Ice => (176, 214, 234),
            Ground.Water => Side((46, 96, 138), (58, 124, 158), (52, 140, 150), u, v),
            Ground.Peak => (252, 253, 255),
            _ => (84, 160, 60),
        };
    }

    // ── the environment: snow falls on the western half, dust blows over the eastern ─────────────────────────────────

    // the map's own light with a cold zone around the west, its water pale, and a warm one around the east, its water turquoise; only
    // the picture, never the match
    static byte[] Surroundings(S2mMap m)
    {
        // the original's world units: graphics.xml <Map scaling="1.5 0.001 1.2990375">, 4 steps a cell, the origin in the middle
        const float cell = 6, row = 4 * 1.2990375f;
        var env = Look([0.80f, 0.90f, 1.00f], [0.55f, 0.52f, 0.58f], [0.98f, 0.96f, 0.90f], [200, 335]);
        (env.Skydome, env.Heading, env.Elevation) = (2, 45, 52);
        var west = Look([0.82f, 0.88f, 0.97f], [0.55f, 0.60f, 0.72f], [0.84f, 0.90f, 1.00f], [130, 250]);
        west.Extras.Water = new EnvWater(0.42f, 0.66f, 0.84f, 0.5f);
        west.Extras.Weather = new EnvWeather("snow", 0.6f, 120, 3);
        var east = Look([0.95f, 0.86f, 0.68f], [0.60f, 0.50f, 0.42f], [1.00f, 0.90f, 0.70f], [150, 280]);
        east.Extras.Water = new EnvWater(0.08f, 0.66f, 0.66f, 0.7f);
        east.Extras.Weather = new EnvWeather("dust", 0.35f, 250, 4);
        for (int team = 0; team < 2; team++)
        {
            var at = Design.CellFor(team, -36, 0);
            float x = (at.X - m.Width / 2f) * cell, z = (at.Y - m.Height / 2f) * row;
            env.Spheres.Add(new EnvSphere(x, z, 14 * cell, 27 * cell, team == 0 ? west : east, EnvBlend.Smooth));
        }
        return EnvironmentState.Xml(env.ToXml());

        static EnvData Look(float[] background, float[] ambient, float[] light, float[] fog) =>
            new() { Background = background, Ambient = ambient, LightColor = light, ShadowIntensity = 0.95f, Fog = fog };
    }

    // ── the package ──────────────────────────────────────────────────────────────────────────────────────────────────

    // the package from the map: the environment, the script and the texts of the repository, and the mod as it was built last
    void Write(S2mMap map, byte[] preview, byte[] environment, XElement? previous)
    {
        var files = new Dictionary<string, byte[]> { [EnvironmentState.FilePath] = environment };
        string source = Path.Combine(Repository, "src/Mods/League/map");
        foreach (var folder in new[] { "script", "locale" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(source, folder), "*", SearchOption.AllDirectories))
                files[Path.GetRelativePath(source, file).Replace('\\', '/')] = File.ReadAllBytes(file);
        // an installed copy is used in place of the map's own only with the same content, whatever its version says: the map and the mod are
        // made for each other
        var mod = Mod();
        var mods = own.Value.ApplyTo(MapMods.None).Carry(mod, VersionRange.Any).Accept(mod.Id, VersionRange.Any, "carried");
        Assert.Empty(mods.Brings.Problems.Errors);
        foreach (var (path, bytes) in mods.Files) files[path] = bytes;
        previous ??= new XElement("Map", new XAttribute("name", Name), new XAttribute("version", 0), new XAttribute("titleKey", "LEAGUE_TITLE"), new XAttribute("descriptionKey", "LEAGUE_DESC"));
        var package = MapPackages.Build(Name, map, preview, null, files, previous, MapFormat.Remake, mods.RequiredXml());
        File.WriteAllBytes(PackageFile, package);
        output.WriteLine($"written {PackageFile}: {package.Length / 1024} KB, the mod {mod.Manifest} {mods.Files.Values.Sum(b => b.Length) / 1024} KB of it unpacked");
    }

    // the package on disk with the mod, the script, the texts and the preview as they are now; its ground, objects and points stay
    void Repack()
    {
        byte[] old = File.ReadAllBytes(PackageFile);
        var loaded = Load(old);
        var files = MapPackages.Companions(old, Name, Name);
        Write(loaded.Map, PreviewFile() ?? Entry(old, "preview.png"), files[EnvironmentState.FilePath], MapFormats.Manifest(old));
        byte[] now = File.ReadAllBytes(PackageFile);
        Assert.Equal(Entry(old, $"world/{Name}.s2m"), Entry(now, $"world/{Name}.s2m"));
    }

    static byte[]? PreviewFile() => Environment.GetEnvironmentVariable("LEAGUE_MAP_PREVIEW") is { Length: > 0 } file ? File.ReadAllBytes(file) : null;

    static byte[] Entry(byte[] package, string path)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(package));
        using var from = zip.GetEntry(path)!.Open();
        using var to = new MemoryStream();
        from.CopyTo(to);
        return to.ToArray();
    }

    static string Repository => RepositoryRoot(AppContext.BaseDirectory);

    static string RepositoryRoot(string folder)
    {
        while (!File.Exists(Path.Combine(folder, "Sadk.sln"))) folder = Path.GetDirectoryName(folder) ?? throw new DirectoryNotFoundException("no repository above the tests");
        return folder;
    }

    static ModSource Mod()
    {
        string folder = Path.Combine(Repository, "src/Sadk.Game/mods");
        var mod = ModCatalog.Scan([], folder, []).Find("league");
        Assert.True(mod is not null, $"no built mod league in {folder}: tools/build.sh all first");
        foreach (var part in mod.Manifest.SimulationAssemblies.Concat(mod.Manifest.ClientAssemblies))
            Assert.True(File.Exists(Path.Combine(mod.Location, part)), $"{part} of the mod is not built: tools/build.sh all first");
        return mod;
    }

    static LoadedMap Load(byte[] package)
    {
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new MemoryLayer("maps", new Dictionary<string, byte[]> { [EditorMaps.LogicalPath(Name)] = package }));
        return MatchMaps.Load(vfs, registry.Value, EditorMaps.LogicalPath(Name));
    }

    // ── what the map has to hold ─────────────────────────────────────────────────────────────────────────────────────

    // the package read back: Check map's rules over the editor's world, then a match on it: the buildings at their points, the
    // script, the walk from yard to yard and nowhere else
    void Check()
    {
        byte[] package = File.ReadAllBytes(PackageFile);
        var loaded = Load(package);
        var s = EditorSession.Open(MatchKit.Catalog(), registry.Value, loaded);
        var exported = EditorWorlds.ExportMap(s.World, s.Opened);
        var input = new MapCheckInput(s.World, exported, registry.Value)
        {
            Name = Name, Catalog = MatchKit.Catalog(), Package = package, Mods = MapMods.Read(package), Scripts = loaded.CodeFiles, ScriptBuild = MatchKit.MapCode,
            Installed = new InstalledMods(ModCatalog.Scan([ModTestKit.CoreGame()], null, []), [], ""),
        };
        var found = MapChecks.Starts(input).Concat(MapChecks.MapInfo(input)).Concat(MapChecks.Harbours(input)).Concat(MapChecks.Objects(input)).Concat(PlacedChecks.Run(input))
            .Concat(ModChecks.Run(input)).Concat(ContentChecks.Run(input)).Concat(ScriptChecks.Run(input)).Concat(SectionChecks.Sections(input)).ToList();
        foreach (var p in found) output.WriteLine($"  check map: {p.Level} {p.Text} {p.Cell}");
        Assert.Empty(found);

        var world = new World(MatchKit.Catalog(), MatchKit.Setup(loaded),
            new WorldInputs(registry.Value, loaded.Map, loaded.ScriptSource(MatchKit.Vfs, MatchKit.SupportFor(loaded), line => output.WriteLine("  script: " + line), runCode: true)));
        Assert.Empty(world.BuildWarnings);
        var named = world.System<MapPoints>();
        MapPos Point(string name) => named.Find(name)?.Cell ?? throw new InvalidDataException($"no point {name}");
        void Stand(string when)
        {
            foreach (var (name, team) in new[] { ("base", 0), ("base", 1), ("tower", 0), ("tower", 1) })
            {
                var b = world.BuildingAt(Point(name + team));
                Assert.True(b is not null && b.Owner == team && b.Cell == Point(name + team), $"{when}: {name}{team} is {b?.Type?.Key ?? "nothing"} of player {b?.Owner}");
                output.WriteLine($"  {when}: {name}{team} {b!.Type?.Key} of player {b.Owner} at {b.Cell.X},{b.Cell.Y}");
            }
        }
        Stand("tick 0");

        // the walk: the game's own search on the grid a settler walks
        var map = world.System<MapSystem>();
        var lane = Reachable(map, Point("spawn0"));
        foreach (var p in named.All.Where(p => !p.Name.StartsWith("base", StringComparison.Ordinal) && !p.Name.StartsWith("tower", StringComparison.Ordinal)))
            Assert.True(lane.Contains(p.Cell), $"{p.Name} is not on the lane");
        var outside = lane.Where(c => Beyond(c) > 0.75f).ToList();
        Assert.True(outside.Count == 0, $"ways out of the lane: {string.Join(" ", outside)}");
        var search = new AStar(map.Grid);
        Assert.Equal(AStarState.Found, search.FindPath(MapGrid.Of(Point("spawn0")), MapGrid.Of(Point("spawn1")), new FreeWalkStepCost(map.Grid, map.Grid), 0));
        var path = new List<GridCell>();
        search.BuildPath(path, false, world.Random);
        Assert.All(path, c => Assert.True(Beyond(MapGrid.Of(c)) < 0.75f));
        var ways = Enumerable.Range(0, 7).Select(i => Point("lane" + i)).ToList();
        int longest = ways.Zip(ways.Skip(1), HexGrid.Distance).Max();
        Assert.True(longest <= 12, $"two way points are {longest} cells apart");
        output.WriteLine($"  the walk from spawn0 to spawn1: {path.Count - 1} steps; headquarters to headquarters {HexGrid.Distance(Point("base0"), Point("base1"))}, tower to tower "
            + $"{HexGrid.Distance(Point("tower0"), Point("tower1"))}, tower to headquarters {HexGrid.Distance(Point("base0"), Point("tower0"))}; way points at most {longest} apart; {lane.Count} cells to walk on");

        var records = MatchKit.GameSpeedHost(world).Step(3000).Records;
        Assert.Empty(world.System<MapScriptSystem>().Reports);
        Stand("tick 3000");
        foreach (var e in records.SelectMany(r => r.Events.ToArray()).OfType<MessagePosted>().DistinctBy(e => (e.Player, e.MessageKey))) output.WriteLine($"  message to {e.Player}: {e.MessageKey}");
        for (int team = 0; team < 2; team++)
            foreach (var p in named.All)
                output.WriteLine($"  player {team} {(map.IsExplored(p.Cell, team) ? "sees" : "does not see")} {p.Name}");
        output.WriteLine($"  settlers at tick {world.Tick}: {string.Join(", ", world.System<Core.Game.Settlers.SettlerSystem>().All.GroupBy(x => (x.Owner, x.Type)).Select(x => $"{x.Key} {x.Count()}"))}");
    }
}
