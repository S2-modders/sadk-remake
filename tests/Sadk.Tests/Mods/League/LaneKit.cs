using System.Reflection;
using Core.Game.Editing;
using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Village;
using Core.MapEditor;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The league mod (<c>src/Mods/League</c>) loaded behind core.game as a player's mod, and a small flat map for it made in code as
/// the map editor makes one: a headquarters and a tower for each of the two teams (0 the Scots in the west, 1 the Egyptians in the
/// east), the lane between them, every named point of <c>LeagueNames</c>. Both slots are people's, so no computer player acts.
/// <para>
/// The mod's assembly is loaded by the mod set, not referenced by the tests: its objects are used as <c>dynamic</c>
/// (<see cref="Lane"/>), its events by the names of their types (<see cref="Named"/>).
/// </para>
/// </summary>
sealed class LaneKit : IDisposable
{
    public const int Width = 80, Height = 40, Row = 20;

    readonly ModTestKit kit = new();
    readonly VirtualFileSystem maps = new();
    readonly ModSet? set;
    readonly LoadedMap? map;

    /// <summary>
    /// Whether there is a conversion to run on; the tests return early without one.
    /// </summary>
    public bool Available => set is not null;

    public ModSet Set => set!;

    /// <summary>
    /// The map as the game reads it from its package.
    /// </summary>
    public LoadedMap Map => map!;

    public LaneKit()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "LeagueMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, "league", Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(ModTestKit.CoreGame()), ["league"]);
        Assert.Empty(errors);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        map = MakeMap();
    }

    public void Dispose()
    {
        maps.Dispose();
        kit.Dispose();
    }

    // ── the map ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The cells of the named points: team 0's at x, team 1's mirrored on the map.
    /// </summary>
    static MapPos Of(int x, int team) => new(team == 0 ? x : Width - 1 - x, Row);

    LoadedMap MakeMap()
    {
        var reg = Set.Registry;
        var ground = NewMaps.Grounds(reg).First(e => e.Definition is PatternDef { ForBuilding: true, Blocked: false });
        var s = NewMaps.Session(Set.Simulation!, reg, NewMaps.Create(reg, "lane_test", Width, Height, ground.Id, 900));
        var edit = s.Edit;
        edit.Begin("lane");
        foreach (var (team, tribe) in new[] { (0, "scots"), (1, "egyptians") })
        {
            edit.AddStartPosition(Of(10, team));
            edit.SetPlayerKind(team, team == 0 ? SlotKind.LocalHuman : SlotKind.RemoteHuman);
            edit.SetPlayerTribe(team, reg.Get(BaseKinds.Tribe, tribe).Id);
            var types = MapEditing.BuildingTypes((TribeDef)reg.Get(BaseKinds.Tribe, tribe).Definition, edit.Map.PlacementClasses);
            Put(team, "base", 10, types.First(t => VillageSystem.IsHeadquartersType((BuildingDef)t.Definition)));
            Put(team, "tower", 22, types.First(t => t.Definition is BuildingDef { Military: { TerritoryBuilding: true, SoldierLimit: > 0 } } d && !VillageSystem.IsHeadquartersType(d)));
            Assert.True(edit.AddPoint("spawn" + team, Of(17, team)));
            Assert.True(edit.AddPoint("shop" + team, new MapPos(Of(10, team).X, Row + 8)));
        }
        // from a cell beside team 0's tower to one beside team 1's
        int points = 0;
        for (int x = 25; x <= Width - 1 - 25; x += 7) Assert.True(edit.AddPoint("lane" + points++, new MapPos(x, Row - 4)));
        edit.End();
        return Save(s, "lane_test");

        void Put(int team, string point, int x, RegistryEntry type)
        {
            var cell = Of(x, team);
            Assert.True(edit.AddBuilding(type, team, cell).IsValid, $"{type.Key} at {cell}: {edit.CheckBuilding(type, team, cell)}");
            Assert.True(edit.AddPoint(point + team, cell));
        }
    }

    LoadedMap Save(EditorSession s, string name)
    {
        var folder = Path.Combine(kit.Root, "maps");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".sadkmap"),
            MapPackages.Build(name, EditorWorlds.ExportMap(s.World, s.Opened), null, null, new Dictionary<string, byte[]>(), null, MapFormat.Remake));
        maps.Mount(new EditorMaps.MapsLayer(EditorMaps.LayerName, folder));
        return MatchMaps.Load(maps, Set.Registry, EditorMaps.LogicalPath(name));
    }

    // ── a match ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A match on the map with the mod.
    /// </summary>
    public World Match()
    {
        var world = new World(Set.Simulation!, MatchKit.Setup(Map), new WorldInputs(Set.Registry, Map.Map));
        world.TakeEvents();
        return world;
    }

    /// <summary>
    /// A match loaded from a save of <paramref name="world"/> as it is now, as the game loads one: the named points come from the
    /// map's package again (<see cref="MatchMaps.ForSave"/>), a save does not hold them.
    /// </summary>
    public World Reload(World world)
    {
        var save = SaveGame.Parse(world.Save(world.CurrentClock), Set.Registry);
        MatchMaps.ForSave(maps, save);
        var loaded = World.Load(Set.Simulation!, Set.Registry, save);
        Assert.Empty(loaded.BuildWarnings);
        loaded.TakeEvents();
        return loaded;
    }

    /// <summary>
    /// One tick, with what it announced.
    /// </summary>
    public static IReadOnlyList<SimEvent> Tick(World world)
    {
        world.BeginTick();
        world.UpdateSystems();
        return world.TakeEvents().ToList();
    }

    /// <summary>
    /// Ticks until one announces an event of the mod's of that name, at most <paramref name="ticks"/>: everything announced.
    /// </summary>
    public static List<SimEvent> Run(World world, int ticks, string? until = null)
    {
        var all = new List<SimEvent>();
        for (int t = 0; t < ticks; t++)
        {
            var now = Tick(world);
            all.AddRange(now);
            if (until is not null && Named(now, until).Any()) break;
        }
        return all;
    }

    /// <summary>
    /// The events whose type has the name, the mod's own among them.
    /// </summary>
    public static IEnumerable<dynamic> Named(IEnumerable<SimEvent> events, string name) => events.Where(e => e.GetType().Name == name);

    /// <summary>
    /// The match's <c>LaneSystem</c>.
    /// </summary>
    public dynamic Lane(World world) => SystemOf(world, "League.LaneSystem");

    /// <summary>
    /// A system of the mod's by its full type name.
    /// </summary>
    public object SystemOf(World world, string type) => typeof(World).GetMethods().Single(m => m is { Name: nameof(World.System), IsGenericMethodDefinition: true })
        .MakeGenericMethod(Type(type)).Invoke(world, null)!;

    /// <summary>
    /// A type of the mod's simulation assembly.
    /// </summary>
    public Type Type(string name) => Set.Mods.Single(m => m.Id == "league").Code.Select(a => a.GetType(name)).OfType<Type>().Single();

    /// <summary>
    /// The lane units of a match (<c>LaneUnit</c>), living or falling, by their ids.
    /// </summary>
    public List<Settler> Units(World world)
    {
        var type = Type("League.LaneUnit");
        return world.System<SettlerSystem>().All.Where(type.IsInstanceOfType).OrderBy(s => s.Id.Value).ToList();
    }

    /// <summary>
    /// The waves' soldiers alone: once the time to pick a champ is over, each team's hero is a lane unit too.
    /// </summary>
    public List<Settler> Soldiers(World world)
    {
        var type = Type("League.WaveSoldier");
        return world.System<SettlerSystem>().All.Where(type.IsInstanceOfType).OrderBy(s => s.Id.Value).ToList();
    }
}
