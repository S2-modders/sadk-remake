using System.Runtime.CompilerServices;
using Core.Game;
using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.MapEditor;
using League;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.MapEditor;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// A lane unit that stands where it is put: something to strike, to rally and to root, without the lane war's soldiers.
/// </summary>
public sealed class Dummy(SettlerInit init) : LaneUnit(init)
{
    public const string Name = "leaguetest.dummy";

    protected override void UpdateState(int state) { }
}

[SlotImplementation(Dummy.Name)]
public sealed class DummyClass : ISettlerClass
{
    public Settler Create(in SettlerInit init) => new Dummy(init);

    public bool LeavesBuilding => false;
}

/// <summary>
/// Matches of the league mod on a small flat map made in code: 96 × 64 cells of meadow, the lane with both bases and towers along
/// the row <see cref="LaneRow"/> and the open field around <see cref="Field"/>, far from it, where the heroes' tests happen.
/// </summary>
static class HeroKit
{
    public const int LaneRow = 14;

    public static readonly MapPos Field = new(48, 50);

    public static readonly MapPos[] Shops = [new(10, 40), new(85, 40)], Spawns = [new(16, 40), new(79, 40)], Bases = [new(12, LaneRow), new(82, LaneRow)],
        Towers = [new(26, LaneRow), new(68, LaneRow)];

    public static bool Available => MatchKit.Available;

    static readonly Lazy<Sadk.Engine.Registry.Registry> registry = new(() => MatchKit.RegistryWith(to => Define(to))!);

    public static Sadk.Engine.Registry.Registry Registry => registry.Value;

    static readonly Lazy<SimulationCatalog> catalog = new(() => MatchKit.Catalog(
        new SimulationSource("league", [typeof(HeroSystem).Assembly]), SimulationSource.Of("leaguetest", typeof(DummyClass))));

    public static SimulationCatalog Catalog => catalog.Value;

    static readonly Lazy<LoadedMap> map = new(MakeMap);

    public static LoadedMap Map => map.Value;

    /// <summary>
    /// The mod's folder in the repository.
    /// </summary>
    public static string ModFolder => Path.GetFullPath(Path.Combine(ModTestKit.CoreGame().Location, "..", "..", "Mods", "League"));

    /// <summary>
    /// The mod's data as the loader takes it: the C# stages, then the XML files by name, of the repository or of another folder; and
    /// the dummy's good.
    /// </summary>
    public static void Define(Sadk.Engine.Registry.Registry to, string? defs = null)
    {
        var ctx = new DataStageContext
        {
            ModId = "league", Stage = DataSubStage.Definitions, Registry = to, Lua = null!, Vfs = null!, Log = new ModLog("league", _ => { }),
            Properties = null!, ScriptHost = null!,
        };
        foreach (var stage in typeof(HeroSystem).Assembly.GetTypes().Where(t => typeof(IDataStage).IsAssignableFrom(t) && !t.IsAbstract)
                     .OrderBy(t => t.FullName, StringComparer.Ordinal))
            ((IDataStage)Activator.CreateInstance(stage)!).Definitions(ctx);
        var files = Directory.EnumerateFiles(defs ?? Path.Combine(ModFolder, "defs"), "*.xml").Order(StringComparer.Ordinal)
            .Select(f => ($"defs/{Path.GetFileName(f)}", File.ReadAllBytes(f))).ToList();
        Assert.Empty(XmlDefinitions.Apply(to, "league", DataSubStage.Definitions, files));
        to.Define(BaseKinds.Good, Dummy.Name, new GoodDef { Name = "dummy", Type = GoodType.Settler, SettlerType = SettlerType.Npc, SettlerClass = Dummy.Name }, "leaguetest");
    }

    static LoadedMap MakeMap()
    {
        var made = NewMaps.Create(Registry, "league_heroes_test", 96, 64, NewMaps.MeadowPattern);
        var s = NewMaps.Session(Catalog, Registry, made);
        var tribes = Registry.EntriesById(BaseKinds.Tribe);
        s.Edit.Begin("league");
        for (int team = 0; team < 2; team++)
        {
            s.Edit.AddStartPosition(Bases[team]);
            s.Edit.SetPlayerKind(team, team == 0 ? SlotKind.LocalHuman : SlotKind.Computer);
            s.Edit.SetPlayerTribe(team, tribes[team].Id);
            var tower = PlacedBuildingTests.TypeOf(tribes[team], d => d.Military.TerritoryBuilding && d.Military.SoldierLimit > 0);
            var id = s.Edit.AddBuilding(tower, team, Towers[team]);
            Assert.True(id.IsValid, $"{s.Edit.CheckBuilding(tower, team, Towers[team])}");
            Assert.True(s.Edit.AddPoint(LeagueNames.Point(LeagueNames.BasePoint, team), Bases[team]));
            Assert.True(s.Edit.AddPoint(LeagueNames.Point(LeagueNames.TowerPoint, team), Towers[team]));
            Assert.True(s.Edit.AddPoint(LeagueNames.Point(LeagueNames.SpawnPoint, team), Spawns[team]));
            Assert.True(s.Edit.AddPoint(LeagueNames.Point(LeagueNames.ShopPoint, team), Shops[team]));
        }
        for (int i = 0; i < 5; i++) Assert.True(s.Edit.AddPoint($"{LeagueNames.LanePoint}{i}", new(30 + 8 * i, LaneRow + 3)));
        s.Edit.End();
        string folder = Path.Combine(Path.GetTempPath(), "sadk-league-heroes-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            const string name = "league_heroes_test";
            File.WriteAllBytes(Path.Combine(folder, name + ".sadkmap"), MapPackages.Build(name, EditorWorlds.ExportMap(s.World, s.Opened), null, null,
                new Dictionary<string, byte[]>(), null, MapFormat.Remake));
            using var vfs = new VirtualFileSystem();
            vfs.Mount(new EditorMaps.MapsLayer(EditorMaps.LayerName, folder));
            return MatchMaps.Load(vfs, Registry, EditorMaps.LogicalPath(name));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// A match of two humans, or with a computer player for player 1; with a game seed, as a network match has one.
    /// </summary>
    public static HeroMatch Match(bool computer = false, uint seed = 0)
    {
        var setup = MatchKit.Setup(Map, (i, slot) => i == 1 && !computer ? slot with { Kind = SlotKind.RemoteHuman } : slot) with { GameSeed = seed };
        return new HeroMatch(new World(Catalog, setup, new WorldInputs(Registry, Map.Map)));
    }
}

/// <summary>
/// A running match: its ticks, its players' commands, what was announced.
/// </summary>
sealed class HeroMatch
{
    public HeroMatch(World world)
    {
        World = world;
        world.TakeEvents();
    }

    public World World { get; }

    public HeroSystem Heroes => World.System<HeroSystem>();

    /// <summary>
    /// Every event since the start (or the last <see cref="Forget"/>).
    /// </summary>
    public List<SimEvent> Events { get; } = new();

    public void Forget() => Events.Clear();

    public IEnumerable<T> Seen<T>() where T : SimEvent => Events.OfType<T>();

    public void Tick(int count = 1)
    {
        for (int i = 0; i < count; i++)
        {
            World.BeginTick();
            World.UpdateSystems();
            Events.AddRange(World.TakeEvents());
        }
    }

    /// <summary>
    /// Ticks until it is so; fails after <paramref name="limit"/>. The ticks it took.
    /// </summary>
    public int Until(Func<bool> done, int limit, [CallerArgumentExpression(nameof(done))] string what = "")
    {
        for (int t = 0; t < limit; t++)
        {
            if (done()) return t;
            Tick();
        }
        Assert.True(done(), $"not after {limit} ticks: {what}");
        return limit;
    }

    public CommandResult Order(int player, IGameCommand command)
    {
        var result = World.Execute(command, player);
        Events.AddRange(World.TakeEvents());
        return result;
    }

    public void Do(int player, IGameCommand command)
    {
        var result = Order(player, command);
        Assert.True(result.Accepted, $"{command}: {result.Reason}");
    }

    public void Refused(int player, IGameCommand command, string reason) => Assert.Equal(reason, Order(player, command).Reason);

    /// <summary>
    /// The player's hero, the champ picked and set down on the cell.
    /// </summary>
    public Hero Hero(int player, string champ, MapPos cell)
    {
        Do(player, new PickChamp(champ));
        Tick();
        var hero = Heroes.HeroOf(player)!;
        Put(hero, cell);
        return hero;
    }

    public static void Put(LaneUnit unit, MapPos cell) => unit.Movement.SetCellPosition(MapGrid.Of(cell));

    public Dummy Dummy(int player, MapPos cell, int life = 500, int armour = 0)
    {
        var d = (Dummy)World.SpawnSettler(World.Registry!.Get(BaseKinds.Good, League.Dummy.Name), player, cell, leaveBuilding: false)!;
        d.Life = d.MaxLife = life;
        d.Armour = armour;
        return d;
    }

    /// <summary>
    /// The match saved and loaded.
    /// </summary>
    public HeroMatch Reloaded()
    {
        var save = SaveGame.Parse(World.Save(World.CurrentClock), World.Registry!);
        foreach (var section in HeroKit.Map.Map.Sections) save.Map.Sections.Put(section);
        var loaded = World.Load(World.Catalog, World.Registry!, save);
        Assert.Empty(loaded.BuildWarnings);
        Assert.Equal(World.ComputeStateHash(), loaded.ComputeStateHash());
        return new HeroMatch(loaded);
    }
}
