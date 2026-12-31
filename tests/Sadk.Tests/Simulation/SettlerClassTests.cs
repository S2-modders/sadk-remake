using Core.Game.Settlers;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The base game's settler classes are open (<see cref="Worker"/>, <see cref="Carrier"/>, <see cref="Constructor"/>,
/// <see cref="Specialist"/>, <see cref="Npc"/>, <see cref="Soldier"/>): a mod's class under <c>settler.worker</c> derived from
/// the worker runs the worker's whole job and keeps its saved members and own bytes through a save, in a block after the
/// worker's record that the base game's worker leaves out.
/// </summary>
public sealed class SettlerClassTests
{
    [MatchFact]
    public void AWorkerDerivedFromTheBaseGamesWorksAndKeepsItsStateThroughASave()
    {
        var registry = MatchKit.Registry;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var setup = MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } };
        var world = new World(MatchKit.Catalog(SimulationSource.Of("test", typeof(CountingWorkerClass))), setup, new WorldInputs(registry, map.Map));
        var site = MatchKit.PlaceByCastle(world, registry.Entries(BaseKinds.Building).First(x => x.Key == "woodCutter"))!;
        var host = MatchKit.Host(world);
        CountingWorker? worker = null;
        for (int i = 0; i < 3000 && worker is not { State: SettlerStates.Work }; i++)
        {
            host.Step(1);
            worker = site.WorkerSlots.Select(id => world.System<SettlerSystem>().ById(id)).OfType<CountingWorker>().FirstOrDefault();
        }
        Assert.NotNull(worker);
        Assert.Equal(SettlerStates.Work, worker!.State);                 // the base game's job runs: the woodcutter fells
        Assert.True(worker.Updates > 0);
        // the worker's work views are the derived class's too: the tree it fells, through the view and in its render inputs
        var work = ((IWorldView)world).View<ISettlerWorkView>()!;
        Assert.NotNull(work.WorkTarget(worker.Id));
        Assert.Equal(work.WorkTarget(worker.Id), world.System<SettlerSystem>().RenderInputsOf(worker).Work);
        host.Step(7);
        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(host.Save(), world.Registry!));
        var again = Assert.IsType<CountingWorker>(loaded.System<SettlerSystem>().ById(worker.Id));
        Assert.Equal(worker.Updates, again.Updates);
        Assert.Equal(worker.SinceArrival, again.SinceArrival);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }
}
