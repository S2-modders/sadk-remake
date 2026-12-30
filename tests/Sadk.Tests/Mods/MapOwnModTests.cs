using System.Runtime.CompilerServices;
using System.Text;
using Core.Game;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Core.MapEditor;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.MapEditor;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// A map's own mod the whole way (<see cref="MapOwnMod"/>, docs/remake/map-editor.md §6.2): a map with a script, a sacrifice of its own with a
/// picture and a text, a system, a command, a Harmony patch and client code, loaded as the game loads it. A flame runs the sacrifice, the
/// script clears the stones around it and raises the land; the match saves, loads and goes with its mods.
/// </summary>
public sealed class MapOwnModTests : IDisposable
{
    const string MapPath = "maps/quarry.sadkmap";

    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    static readonly Dictionary<string, string> Files = new()
    {
        ["script/Start.cs"] = """
            public sealed class Start : MapScript
            {
                [Saved] public int Blasts;
                protected override void OnStarted() => AddQuest("Blow up the quarry");
                protected override void OnSacrifice(RunningSacrifice sacrifice)
                {
                    if (sacrifice.Definition.Key != "thismap.blast") return;
                    var place = PlaceOf(sacrifice);
                    Blasts += FindDeposits(place, 8).Count;
                    RemoveDeposits(place, 8);
                    RaiseLand(place, 6, 1500);
                    ShowEffect("StoneDust", place);
                    World.System<Quarry>().Dug += 5;
                }
                public override string ToString() => $"{Blasts}";
            }
            """,
        ["script/Quarry.cs"] = """
            using HarmonyLib;
            using Sadk.Engine.Mods;

            [SimSystem("thismap.quarry")]
            public sealed class Quarry : GameSystem
            {
                [Saved] public int Dug;
                public static int Raised;
            }

            [GameCommand("thismap.dig")]
            public sealed record Dig(int Stones) : IGameCommand
            {
                public CommandResult Validate(CommandContext c) => Stones > 0 ? CommandResult.Ok : CommandResult.Refused("no stones");
                public void Execute(CommandContext c) => c.World.System<Quarry>().Dug += Stones;
            }

            [HarmonyPatch(typeof(MapSystem), nameof(MapSystem.RaiseLand))]
            static class LandRaised
            {
                static void Postfix() => Quarry.Raised++;
            }

            public sealed class Entry : IMod
            {
                public void OnLoad(ModContext ctx) => ctx.Harmony.PatchAll(typeof(Entry).Assembly);
            }
            """,
        ["script/client/Panel.cs"] = """
            using Sadk.Engine.Mods;
            using Godot;

            public sealed class Panel : IClientMod
            {
                public static Vector2 Place(int stones) => new(stones, new Dig(stones).Stones);
                public void OnLoad(ModContext ctx) { }
            }
            """,
        ["script/defs/sacrifices.xml"] = """
            <Defs>
              <Sacrifice key="thismap.blast" Name="thismap.blast" Description="!thismap.blast.about" IconTexture="blast.png" Duration="20" RegenerationDelay="100">
                <Costs><Item Good="goldBav" Amount="1"/></Costs>
                <NamedEffects><Effect use="sacrifice.functionRunScript"/></NamedEffects>
              </Sacrifice>
              <Update kind="tribe" key="bavarians"><OfferedSacrifices><Add>thismap.blast</Add></OfferedSacrifices></Update>
            </Defs>
            """,
        ["script/assets/game/gfx/blast.png"] = "a picture",
        ["script/assets/game/language/en/thismap.txt"] = "thismap.blast\tThe big blast\n!thismap.blast.about\tStones fly.\n",
    };

    static List<MapScriptFile> Own(params (string Name, string? Text)[] changed)
    {
        var files = new Dictionary<string, string>(Files);
        foreach (var (name, text) in changed)
            if (text is null) files.Remove(name);
            else files[name] = text;
        return files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => new MapScriptFile(f.Key, Encoding.UTF8.GetBytes(f.Value))).ToList();
    }

    [Fact]
    public void AMapsModIsPlayedSavedAndGoneWithItsMap()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        Write(Own());
        var (set, vfs) = Load(conversion);
        Play(set, vfs);
        Unloads(set);
    }

    /// <summary>
    /// The guide's example (src/Sdk/README.md, "A map's own mod"), its definitions and its script as they stand there.
    /// </summary>
    [Fact]
    public void TheGuidesSacrificeWorksAsWritten()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Sadk.sln"))) dir = dir.Parent;
        var guide = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Sdk", "README.md")).ReplaceLineEndings("\n");
        guide = guide[guide.IndexOf("<!-- a map's own mod: run by MapOwnModTests -->", StringComparison.Ordinal)..];
        string Block(string kind)
        {
            int start = guide.IndexOf($"```{kind}\n", StringComparison.Ordinal) + kind.Length + 4;
            return guide[start..guide.IndexOf("\n```", start, StringComparison.Ordinal)];
        }
        Write(new[]
        {
            ("script/Start.cs", Block("csharp")), ("script/defs/sacrifices.xml", Block("xml")), ("script/assets/game/gfx/blast.png", "a picture"),
        }.Select(f => new MapScriptFile(f.Item1, Encoding.UTF8.GetBytes(f.Item2))).ToList());
        var (set, vfs) = Load(conversion);
        PlayTheGuides(set, vfs);
        Unloads(set);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PlayTheGuides(ModSet set, VirtualFileSystem vfs)
    {
        var (world, flame, stone) = AtAFlame(set, vfs);
        int before = world.System<MapSystem>().HeightAt(HexGrid.SampleVertex(flame.Cell));
        Sacrifice(world, flame, set.Registry.Get(BaseKinds.Sacrifice, "thismap.blast"));
        Assert.Null(world.System<ResourceSystem>().DepositAt(stone));
        Assert.Equal(before + 2500, world.System<MapSystem>().HeightAt(HexGrid.SampleVertex(flame.Cell)));
        world.Drop();
    }

    /// <summary>
    /// The files under <c>script/client/</c> are the mod's client part: compiled against its simulation part and Godot, and left out where
    /// nothing is drawn. Without core.game, whose own client part needs a running Godot.
    /// </summary>
    [Fact]
    public void AMapsClientCodeSeesItsSimulation()
    {
        Directory.CreateDirectory(Path.Combine(kit.Root, "user", "maps"));
        using (var zip = new System.IO.Compression.ZipArchive(File.Create(Path.Combine(kit.Root, "user", MapPath)), System.IO.Compression.ZipArchiveMode.Create))
            foreach (var (name, text) in new[]
                     {
                         ("map.xml", "<Map name=\"quarry\"/>"),
                         ("script/Dig.cs", "public sealed record Dig(int Stones);"),
                         ("script/client/Panel.cs", Files["script/client/Panel.cs"]),
                     })
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        foreach (bool client in new[] { true, false })
        {
            var set = LoadWithoutTheBaseGame(client);
            Assert.Equal(client ? "Dig,Panel" : "Dig", string.Join(",", Names(set)));
            Unloads(set);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<string> Names(ModSet set) => set.Mods.Single(m => m.Id == MapOwnMod.Id).Code.SelectMany(a => a.GetExportedTypes()).Select(t => t.Name).Order(StringComparer.Ordinal).ToList();

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadWithoutTheBaseGame(bool client)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("maps", Path.Combine(kit.Root, "user")));
        var brought = MapModSet.For(MapBrings.Of(vfs, MapPath), kit.Catalog(), [], withCode: true);
        var (order, errors) = LoadOrder.Resolve(brought.Catalog, brought.Enabled);
        Assert.Empty(errors);
        var set = ModSet.Load(new ModHost
        {
            Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = line => { lock (kit.Log) kit.Log.Add(line); }, LoadClientCode = client,
            Sources = new SourceCompiler(Path.Combine(kit.Root, "cache")),
        }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return set;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Play(ModSet set, VirtualFileSystem vfs)
    {
        Assert.Equal(MapOwnMod.Id, set.Mods[^1].Id);
        var blast = set.Registry.Get(BaseKinds.Sacrifice, "thismap.blast");
        Assert.Equal((MapOwnMod.Id, "blast.png"), (blast.Owner, blast.As<SacrificeDef>().IconTexture));
        Assert.Equal("a picture", Encoding.UTF8.GetString(vfs.ReadAllBytes(vfs.Find("game/gfx/blast.png")!)));
        Assert.Equal("The big blast", new Sadk.Engine.Text.TextService(vfs, "en", "en").Fetch("thismap.blast"));

        var log = new List<string>();
        var (world, flame, stone) = AtAFlame(set, vfs);
        Assert.Contains(blast.Id, world.System<SacrificeSystem>().OfferedTo(0));
        Assert.Equal("Blow up the quarry", world.System<MapScriptSystem>().Quests[1].Id);
        var grid = world.System<MapSystem>();
        int before = grid.HeightAt(HexGrid.SampleVertex(flame.Cell));
        var events = Sacrifice(world, flame, blast);
        Assert.Null(world.System<ResourceSystem>().DepositAt(stone));
        Assert.Equal(before + 1500, grid.HeightAt(HexGrid.SampleVertex(flame.Cell)));
        Assert.Contains(events.OfType<EffectShown>(), e => e.Effect == "StoneDust" && e.Cell == flame.Cell);
        Assert.NotEqual("0", world.System<MapScriptSystem>().Code!.ToString());
        Assert.Equal((5, 1), Quarry(world));

        // the map's command, and the match from its save
        var dig = (IGameCommand)Activator.CreateInstance(Type(world, "Dig"), 3)!;
        Assert.True(world.Execute(dig, 0).Accepted);
        Assert.Equal((8, 1), Quarry(world));
        var save = world.Save(world.CurrentClock);
        var parsed = SaveGame.Parse(save, set.Registry);
        var again = MatchMaps.Load(vfs, set.Registry, MapPath);
        var loaded = World.Load(set.Simulation!, set.Registry, parsed, again.ScriptSource(vfs, set.MatchScripts!, log.Add, runCode: true));
        Assert.Empty(loaded.BuildWarnings);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Assert.Equal(world.System<MapScriptSystem>().Code!.ToString(), loaded.System<MapScriptSystem>().Code!.ToString());
        Assert.Equal((8, 1), Quarry(loaded));
        loaded.Drop();
        world.Drop();
    }

    // a match on the map: the first player a Bavarian with a flame, a stone in its reach
    static (World World, Building Flame, MapPos Stone) AtAFlame(ModSet set, VirtualFileSystem vfs)
    {
        var map = MatchMaps.Load(vfs, set.Registry, MapPath);
        int bavarians = set.Registry.Get(BaseKinds.Tribe, "bavarians").Id;
        var setup = MatchKit.Setup(map, (i, s) => i == 0 ? s with { Tribe = bavarians } : s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s);
        var world = new World(set.Simulation!, setup, new WorldInputs(set.Registry, map.Map, map.ScriptSource(vfs, set.MatchScripts!, _ => { }, runCode: true)));
        var grid = world.System<MapSystem>();
        var flame = SacrificeTests.PlaceFlame(world, 0);
        var stone = HexGrid.Spiral(flame.Cell, 6).First(c => HexGrid.Distance(c, flame.Cell) > 3 && grid.InMap(c)
            && !grid.HasBits(c, GridBits.Water | GridBits.Blocked | GridBits.Building | GridBits.Street) && !grid.ObjectAt(c, CellLayer.Flag).IsValid);
        world.System<ResourceSystem>().CreateDepositFromScript(set.Registry.Get(BaseKinds.Deposit, "stone_01"), stone, true);
        Assert.NotNull(world.System<ResourceSystem>().DepositAt(stone));
        return (world, flame, stone);
    }

    // orders the sacrifice, lays its costs there and lets it run; what the match told
    static List<SimEvent> Sacrifice(World world, Building flame, RegistryEntry sacrifice)
    {
        Assert.True(world.Execute(new OrderSacrifice(flame.Id.Value, sacrifice.Id), 0).Accepted);
        flame.Requests.ClearAll();
        foreach (var cost in sacrifice.As<SacrificeDef>().Costs) flame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        var events = new List<SimEvent>();
        for (int t = 0; t < 50; t++)
        {
            world.BeginTick();
            world.UpdateSystems();
            events.AddRange(world.TakeEvents().ToArray());
        }
        Assert.Empty(world.System<MapScriptSystem>().Reports);
        return events;
    }

    static Type Type(World world, string name) => world.System<MapScriptSystem>().Code!.GetType().Assembly.GetType(name, throwOnError: true)!;

    // what the map's own system counted, and how often its patch ran
    static (int Dug, int Raised) Quarry(World world)
    {
        var type = Type(world, "Quarry");
        var system = world.Systems.Single(s => s.GetType() == type);
        return ((int)type.GetField("Dug")!.GetValue(system)!, (int)type.GetField("Raised")!.GetValue(null)!);
    }

    /// <summary>
    /// A mistake is named as in every mod: the compiler's with its file and line, a definition's with its file; the set does not load.
    /// </summary>
    [Fact]
    public void WhatIsWrongWithAMapsModIsNamedAsItsOwn()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        foreach (var (name, text, said) in new[]
                 {
                     ("script/Start.cs", "public sealed class Start : MapScript { int x = \"\"; }", "script/Start.cs(1,"),
                     ("script/defs/sacrifices.xml", "<Defs><Sacrifice key=\"thismap.blast\" Nmae=\"x\"/></Defs>", "defs/sacrifices.xml"),
                     ("script/Quarry.cs", "[SimSystem(\"quarry\")] public sealed class Quarry : SimSystem { public int Dug; } public sealed record Dig(int Stones);", "thismap."),
                 })
        {
            Write(Own((name, text), ("script/Start.cs", name == "script/Start.cs" ? text : "class A { }"), ("script/client/Panel.cs", null)));
            var e = Assert.Throws<ModLoadException>(() => Load(conversion));
            Assert.Contains(e.Diagnostics, d => d.Owner == MapOwnMod.Id && d.ToString().Contains(said, StringComparison.Ordinal));
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    void Write(IReadOnlyList<MapScriptFile> own)
    {
        var map = MatchKit.Map("MP_2P_steinfjord");
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, map with { OwnFiles = own });
        Directory.CreateDirectory(Path.Combine(kit.Root, "user", "maps"));
        File.WriteAllBytes(Path.Combine(kit.Root, "user", MapPath),
            MapPackages.Build("quarry", EditorWorlds.ExportMap(s.World, s.Opened), null, null, s.WithScripts(new Dictionary<string, byte[]>()), null));
        EditorWorldDrops.Drop(s.World);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    (ModSet Set, VirtualFileSystem Vfs) Load(string conversion)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        vfs.Mount(new DirectoryLayer("maps", Path.Combine(kit.Root, "user")));
        var gate = new MapGate(vfs, MapConsents.None()) { Installed = () => new InstalledMods(kit.Catalog(ModTestKit.CoreGame()), [], ""), Always = MapAnswer.Allow };
        var decided = gate.Decide(new MapUse(MapPath, RunsScript: true));
        Assert.Equal(MapStep.Switch, decided.Step);
        var (order, errors) = LoadOrder.Resolve(decided.Set.Catalog, decided.Set.Enabled);
        Assert.Empty(errors);
        var set = ModSet.Load(new ModHost
        {
            Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = line => { lock (kit.Log) kit.Log.Add(line); },
            Sources = new SourceCompiler(Path.Combine(kit.Root, "cache")),
        }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return (set, vfs);
    }

    static void Unloads(ModSet set)
    {
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }
}
