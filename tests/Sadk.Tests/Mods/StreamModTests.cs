using System.Runtime.CompilerServices;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// The acceptance of a mod's change stream (docs/remake/mod-api.md §5.3): the test mod <c>tests/TestMods/StreamMod</c>, loaded
/// as a player's mod after core.game on the converted installation, streams a component's values on buildings
/// (<c>streammod.wear</c>: <c>[Stream]</c> on its <c>WearShown</c>, written by the read model's generator, the system its
/// source, which marks every change). In a match on MP_2P_ladybird_isle without computers a main-thread store fed from the
/// tick records equals the source after every tick, as buildings wear, wear further and are mended (the component goes, the
/// values go back to the start); a save's world announces in its build what a fresh store needs and goes on in step; the mod
/// unloads cleanly. Skipped without a conversion.
/// </summary>
public sealed class StreamModTests : IDisposable
{
    const string Map = "MP_2P_ladybird_isle";

    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [Heavy]
    [MatchFact]
    public void AModsComponentStreamsToAStoreThatEqualsItsSourceAfterEveryTick()
    {
        kit.Package("StreamMod", "streammod");
        var set = kit.OpenOnGame(null, "streammod");
        Play(set);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    // the mod's types by name: the test does not reference the mod's assembly, which the set loads and unloads
    sealed class Fed
    {
        readonly object store;
        readonly MethodInfoSet methods;
        public int Changes, Removals;

        public Fed(Type values)
        {
            store = Activator.CreateInstance(typeof(StreamStore<>).MakeGenericType(values))!;
            methods = new MethodInfoSet(store.GetType());
            methods.SetChanged(store, () => Changes++);
            methods.SetRemoved(store, () => Removals++);
        }

        public void Take(IEnumerable<TickRecord> records)
        {
            foreach (var r in records)
                foreach (var e in r.Events.ToArray()) methods.Apply.Invoke(store, [e]);
        }

        public List<string> Differences(object source) =>
            (List<string>)typeof(StreamDifferential).GetMethod(nameof(StreamDifferential.Differences))!
                .MakeGenericMethod(store.GetType().GetGenericArguments()[0]).Invoke(null, [store, source])!;

        public int Count => (int)store.GetType().GetProperty("Count")!.GetValue(store)!;
    }

    sealed class MethodInfoSet(Type store)
    {
        public readonly System.Reflection.MethodInfo Apply = store.GetMethod("Apply", [typeof(SimEvent)])!;

        public void SetChanged(object s, Action count)
        {
            var values = store.GetGenericArguments()[0];
            var handler = typeof(MethodInfoSet).GetMethod(nameof(Counter), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(values).Invoke(null, [count])!;
            store.GetProperty("Changed")!.SetValue(s, handler);
        }

        public void SetRemoved(object s, Action count) => store.GetProperty("Removed")!.SetValue(s, (Action<EntityId>)(_ => count()));

        static Action<EntityId, T> Counter<T>(Action count) => (_, _) => count();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Play(ModSet set)
    {
        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        var setup = MatchKit.Setup(map, (_, s) => s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s);
        var world = new World(set.Simulation!, setup, new WorldInputs(set.Registry, map.Map));
        world.CheckRenderInputMarks = true;
        var source = world.Systems.Single(s => s.GetType().FullName == "StreamMod.WearSystem");
        var values = source.GetType().Assembly.GetType("StreamMod.WearShown")!;
        using var host = MatchKit.Host(world);
        var fed = new Fed(values);
        int most = 0;
        for (int i = 0; i < 600; i++)
        {
            fed.Take(host.Step(1).Records);
            var found = fed.Differences(source);
            Assert.True(found.Count == 0, $"after tick {world.Tick}:\n{string.Join("\n", found)}");
            most = Math.Max(most, fed.Count);
        }
        // buildings wore, wore further, and were mended
        Assert.True(fed.Changes > 20 && most >= 2, $"{fed.Changes} changes, at most {most} held");

        // a save's world: its build's record gives a fresh store what it needs, and it goes on in step
        var loaded = World.Load(set.Simulation!, set.Registry, SaveGame.Parse(host.Save(), set.Registry));
        Assert.Empty(loaded.BuildWarnings);
        loaded.CheckRenderInputMarks = true;
        var loadedSource = loaded.Systems.Single(s => s.GetType().FullName == "StreamMod.WearSystem");
        using var loadedHost = MatchKit.Host(loaded);
        var fresh = new Fed(values);
        for (int i = 0; i < 200; i++)
        {
            fed.Take(host.Step(1).Records);
            fresh.Take(loadedHost.Step(1).Records);
            var found = fresh.Differences(loadedSource);
            Assert.True(found.Count == 0, $"loaded, after tick {loaded.Tick}:\n{string.Join("\n", found)}");
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        }
    }
}
