using Core.Game.Village;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <c>work.area</c> and <c>work.restTime</c> (mod-surface.md E6): unlayered the original's values without a query; a mod's
/// layer answers for the searches and rests it changes; a wrong answer is refused; a woodcutter whose deposit search a mod
/// narrows to nothing links no tree, where the base game's links one.
/// </summary>
public sealed class WorkAreaTests
{
    static VillageSystem VillageOf(params Type[] types) =>
        new World(SimKit.Catalog(SimKit.CoreGame, SimulationSource.Of("test", types)), new MatchSetup { Players = new[] { 0, 1 } })
            .System<VillageSystem>();


    [Fact]
    public void UnlayeredTheOriginalsValues()
    {
        var areas = VillageOf().WorkAreas;
        var b = new Building();
        Assert.Equal(new WorkArea(new MapPos(3, 4), 9), areas.Of(b, WorkSearch.Deposit, new MapPos(3, 4), 9));
        Assert.Equal(CoreGameRestTime.Original(100, 0.7f), areas.RestTicks(b, 100, 0.7f));
        Assert.Equal((int)(100 * 0.7f), CoreGameRestTime.Original(100, 0.7f));
    }

    [Fact]
    public void ALayerAnswersAndAWrongAnswerIsRefused()
    {
        var areas = VillageOf(typeof(NoDepositSearch), typeof(LongRests)).WorkAreas;
        var b = new Building();
        Assert.Equal(0, areas.Of(b, WorkSearch.Deposit, new MapPos(3, 4), 9).Radius);
        Assert.Equal(9, areas.Of(b, WorkSearch.PlantPlace, new MapPos(3, 4), 9).Radius);
        Assert.Equal(2 * (int)(100 * 0.5f) + 1, areas.RestTicks(b, 100, 0.5f));
        var refusing = VillageOf(typeof(NegativeArea)).WorkAreas;
        Assert.Throws<InvalidOperationException>(() => refusing.Of(b, WorkSearch.Prey, new MapPos(3, 4), 9));
    }

    /// <summary>
    /// A woodcutter placed by the castle of MP_2P_steinfjord (god mode builds it at once) links a tree within 600 ticks;
    /// with <c>work.area</c> answering radius 0 for the deposit search it links none.
    /// </summary>
    [Fact]
    public void AWoodcuttersDepositSearchGoesOverTheRulesArea()
    {
        if (LinkedAfter(Array.Empty<Type>()) is not { } linked) return;
        Assert.True(linked);
        Assert.False(LinkedAfter(new[] { typeof(NoDepositSearch) }));
    }

    static bool? LinkedAfter(Type[] types)
    {
        if (!MatchKit.Available) return null;
        var registry = MatchKit.Registry;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var setup = MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } };
        var world = new World(MatchKit.Catalog(SimulationSource.Of("test", types)), setup, new WorldInputs(registry, map.Map));
        var site = MatchKit.PlaceByCastle(world, registry.Entries(BaseKinds.Building).First(x => x.Key == "woodCutter"))!;
        var host = MatchKit.Host(world);
        for (int i = 0; i < 600 && !site.Deposit.IsValid; i++) host.Step(1);
        return site.Deposit.IsValid;
    }
}
