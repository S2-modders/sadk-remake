using System.Runtime.CompilerServices;
using Core.Game.Rendering.Characters;
using Core.Game.Settlers;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// A game of its own on a map, as a mod builds one on the surface alone (docs/remake/mod-surface.md §4.5, <c>tests/TestMods/StageMod</c>):
/// its simulation half puts steered actors beside the storehouses, takes its command, and loads without Harmony and unloads clean. The client
/// half needs Godot to load at all (its key, its node): it checks the screen, the pointer, the camera and the drawn figures in a running
/// match (docs/development.md "Game"). Skipped without a conversion.
/// </summary>
[Collection("harmony")]
public sealed class StageModTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [Fact]
    public void TheActorsWalkAsTheyAreSentAndTheModUnloadsClean()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        Copy("StageMod", "");
        Copy("StageMod.Client", "");
        var set = Load(conversion);
        Play(set);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    /// <summary>
    /// The client half's node has the bridge Godot's source generator writes: without it Godot calls none of the node's methods, and the
    /// mod's check in a running match says nothing at all. Read from the compiled file: the half itself needs Godot to load.
    /// </summary>
    [Fact]
    public void TheClientHalfsNodeHasItsBridgeToGodot()
    {
        using var client = Mono.Cecil.AssemblyDefinition.ReadAssembly(
            Path.Combine(AppContext.BaseDirectory, "testmods", "StageMod.Client", "bin", "StageMod.Client.dll"));
        var node = client.MainModule.GetType("StageMod.Client.StageNode");
        Assert.Contains(node.Methods, m => m.Name == "InvokeGodotClassMethod");
    }

    void Copy(string project, string into)
    {
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", project);
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, "stagemod", into, Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target, overwrite: true);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Load(string conversion)
    {
        var catalog = ModCatalog.Scan(new[] { ModTestKit.CoreGame() }, kit.ModsFolder, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "stagemod" });
        Assert.Empty(errors);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return set;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Play(ModSet set)
    {
        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, "MP_2P_steinfjord");
        var world = new World(set.Simulation!, MatchKit.WithoutComputers(map), new WorldInputs(set.Registry, map.Map));
        void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.BeginTick();
                world.UpdateSystems();
                world.TakeEvents();
            }
        }
        Run(5);
        var actors = world.System<SettlerSystem>().All.OfType<SteeredSettler>().Where(a => a.Owner == 0).ToList();
        Assert.Equal(new[] { "stagemod.miner", "stagemod.queen", "stagemod.deer", "stagemod.guard" }, actors.Select(a => a.Profession.Key));
        Assert.NotNull(actors[3].Look);
        var begun = actors.ToDictionary(a => a.Id, a => a.FinePos);
        Run(30);
        Assert.All(actors, a => Assert.NotEqual(begun[a.Id], a.FinePos));
        // the mod's command sends the miner: refused onto a cell nobody can stand on
        var command = set.Simulation!.Commands;
        var goal = actors[1].Cell;
        IGameCommand Send(int x, int y) => (IGameCommand)Activator.CreateInstance(command.Types.First(d => d.Id == "stagemod.send").Type, actors[0].Id.Value, x, y)!;
        Assert.False(world.Execute(Send(-1, 0), 0).Accepted);
        Assert.False(world.Execute(Send(goal.X, goal.Y), 1).Accepted);
        Assert.True(world.Execute(Send(goal.X, goal.Y), 0).Accepted);
        Run(400);
        Assert.Equal(goal, actors[0].Cell);
        // there he stays, until he is sent back to walking to and fro: then he goes a way within a few seconds
        var stood = actors[0].FinePos;
        Run(50);
        Assert.Equal(stood, actors[0].FinePos);
        Assert.True(world.Execute(Send(-1, -1), 0).Accepted);
        Run(60);
        Assert.True(HexGrid.Distance(stood, actors[0].FinePos) >= 8, $"{HexGrid.Distance(stood, actors[0].FinePos)} fine steps");
        var loaded = World.Load(set.Simulation!, set.Registry, SaveGame.Parse(world.Save(world.CurrentClock), set.Registry));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
    }
}
