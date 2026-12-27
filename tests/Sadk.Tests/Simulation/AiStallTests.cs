using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Construction;
using Core.Game.AI.Economy;
using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// core.game's way out of the loops in which the original's computer player stops building (docs/known-bugs.md "Bugs of the
/// original that core.game fixes"): a queued resource need that has an own cell by now (S 00593ea0), the first casern below ten
/// tools (S 00598110), the last inputs of a realm that can make no more (S 00593aa0) and a building the stock cannot pay for
/// (S 00593190). On MP_2P_steinfjord with its computer player.
/// </summary>
public sealed class AiStallTests(ITestOutputHelper output)
{
    static World? Open(out AiPlayer computer, int ticks, Func<AiPlayer, bool>? until = null, string map = "MP_2P_steinfjord")
    {
        computer = null!;
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map(map));
        var player = world.System<ComputerPlayerSystem>().AiPlayers.First(p => p.Active);
        for (int i = 0; i < ticks && until?.Invoke(player) != true; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
        computer = player;
        return world;
    }

    // the player's stock holds this many of the good (the count the computer player reads; the next recount overwrites it)
    static void SetStock(AiPlayer p, int good, int count)
    {
        while (p.GamePlayer.Stock.RemoveOne(good)) { }
        p.GamePlayer.Stock.Add(good, count);
    }

    // an own resource cell of the good that no need holds
    static bool HasOwnCell(AiPlayer p, int good) => p.Cells.All.Any(c =>
        p.ResourceAdds.FindBestOwnedCell(p, p.System.ResourceMap, c.Pos, EconomyTribe.MiningGood(p.Data, good)).X >= 0);

    static void TakeSoldiers(AiPlayer p)
    {
        var config = p.System.MilitaryConfig!;
        for (int kind = 0; kind < SoldierTable.KindCount(config); kind++)
            foreach (int level in SoldierTable.LevelRange(config, p.Tribe!.Entry!, kind, true))
                if (SoldierTable.GetSoldier(config, p.Tribe.Entry!, kind, level)?.Entry is { } good) SetStock(p, good.Id, 0);
        Assert.False(p.Military.MilitaryCreation.HasStockedSoldier());
    }

    [Fact]
    public void AQueuedResourceNeedIsPlacedWhenTheRealmHasACellForIt()
    {
        if (Open(out var p, 400) is not { } world) return;
        int good = p.Data.GoodsOf(p.Tribe!).First(id => p.Data.Good(id) is { } g && (g.EnableDeposits || g.EnableFields)
            && id != p.NeedsArrangement.PlantedResourceType && p.NeedsArrangement.AreInputsSupplied(id) && HasOwnCell(p, id));
        foreach (var cell in p.Cells.All) cell.MarkFull(good, p.Now);
        var need = p.AddNeed(good);
        Assert.False(p.NeedsArrangement.TryPlaceNeed(need));
        Assert.True(need.PlacementPending);
        Assert.Contains(need, p.ResourceAi.Queue);
        Assert.False(p.NeedsArrangement.TryPlaceNeed(need));
        Assert.Single(p.ResourceAi.Queue, need);                        // queued once
        // the request of another resource stays open, as without a soldier to answer it
        p.ResourceAi.Target.Set(1, new MapPos(4, 4), p.Now);
        foreach (var cell in p.Cells.All) cell.ExpireFullMarks(float.MaxValue, 0f);
        Assert.True(p.NeedsArrangement.TryPlaceNeed(need));             // S 00593ea0 returns at placementPending
        Assert.False(need.PlacementPending);
        Assert.NotNull(need.Cell);
        Assert.Equal(need.Id, p.ResourceAdds.ClaimAt(need.ResourcePos));
        Assert.DoesNotContain(need, p.ResourceAi.Queue);
        Assert.Equal(1, p.ResourceAi.Target.Kind);
        output.WriteLine($"{p.Data.Good(good)!.Entry!.Key} in cell {need.Cell!.Pos} at resource cell {need.ResourcePos}");
    }

    [Fact]
    public void WithoutASoldierTheFirstCasernIsOrderedBelowTenTools()
    {
        if (Open(out var p, 9000, static p => p.CasernPlacementEnabled) is not { } world) return;
        Assert.True(p.CasernPlacementEnabled);
        output.WriteLine($"the casern's search begins at tick {world.Tick}");
        var casern = p.Military.Casern;
        Assert.False(casern.HasCasern);
        int sweep = 2 * ((world.System<Core.Game.Map.MapSystem>().Width >> 4) + 1) * ((world.System<Core.Game.Map.MapSystem>().Height >> 4) + 1) + 2;
        bool Orders()
        {
            for (int i = 0; i < sweep && !casern.Order.IsValid; i++) casern.Update();
            bool ordered = casern.Order.IsValid;
            if (ordered) casern.OnOrderFinished(true);
            return ordered;
        }
        SetStock(p, p.ToolGood, 9);
        Assert.True(p.Military.MilitaryCreation.HasStockedSoldier());
        Assert.False(Orders());                                         // S 00582f00: ten tools
        TakeSoldiers(p);
        Assert.True(p.NeedsArrangement.IsStranded);
        Assert.True(Orders());
        SetStock(p, p.ToolGood, 1);
        Assert.True(Orders());
        SetStock(p, p.ToolGood, 0);
        Assert.False(Orders());                                         // nobody could work in it
        SetStock(p, p.ToolGood, 9);
        p.ExpansionEnabled = false;                                     // a player that is not to expand is not stranded
        Assert.False(Orders());
    }

    /// <summary>
    /// MP_2P_ladybird_isle's realm begins without iron ore, MP_2P_steinfjord's with some.
    /// </summary>
    [Theory]
    [InlineData("MP_2P_ladybird_isle", true)]
    [InlineData("MP_2P_steinfjord", false)]
    public void ARealmThatCanMakeNoIronUsesItsLastForOneToolmaker(string map, bool withoutOre)
    {
        if (Open(out var p, 400, map: map) is not { } world) return;
        int tool = p.ToolGood;
        bool Is(int id, string name) => p.Data.Good(id)!.Entry!.Key.Contains(name, StringComparison.Ordinal);
        int iron = AiData.InputsOf(p.Data.Good(tool)).Single(id => Is(id, "iron"));
        int ore = AiData.InputsOf(p.Data.Good(iron)).Single(id => Is(id, "ironOre"));
        int wood = AiData.InputsOf(p.Data.Good(tool)).First(id => id != iron);
        SetStock(p, wood, p.Limits.InputStock);
        SetStock(p, iron, 5);
        SetStock(p, ore, 0);
        var needs = p.NeedsArrangement;
        Assert.False(needs.AreInputsSupplied(tool));                    // it has soldiers: the ore can still be won
        TakeSoldiers(p);
        Assert.Equal(!withoutOre, HasOwnCell(p, ore));
        Assert.Equal(!withoutOre, needs.CanBeMade(ore));
        Assert.Equal(!withoutOre, needs.CanBeMade(iron));
        Assert.Equal(withoutOre, needs.IsLastStock(iron, tool));
        Assert.Equal(withoutOre, needs.AreInputsSupplied(tool));        // S 00593aa0 asks for six
        if (!withoutOre) return;
        var first = p.AddNeed(tool);
        Assert.True(needs.TryPlaceNeed(first));
        Assert.NotNull(first.Cell);
        Assert.False(needs.AreInputsSupplied(tool));                    // one toolmaker for the last of it
        SetStock(p, iron, 0);
        Assert.False(needs.IsLastStock(iron, tool));
    }

    /// <summary>
    /// Two placed needs, a toolmaker (it costs planks and stone) and stone (its building costs planks): the toolmaker scores
    /// higher, and while the stock cannot pay for it the stone goes first when the stock can pay for that.
    /// </summary>
    [Fact]
    public void WhatABuildingLacksGoesBeforeABuildingTheStockCannotPayFor()
    {
        if (Open(out var p, 400) is not { } world) return;
        Assert.True(world.Named.TryGet<IAiTask>(AiTaskNames.Registry, AiTaskNames.Selection, out var selection));
        foreach (var n in p.NeedsA.Values.ToList()) p.RemoveNeed(n);
        var construction = p.NeedsConstruction;
        int tool = p.ToolGood;
        var smithy = p.Data.Building(construction.ProducerType(tool, false))!;
        int stone = AiData.CostSet(smithy, 1).Keys.Single(id => p.Data.Good(id)!.Entry!.Key.StartsWith("stone", StringComparison.Ordinal));
        int plank = AiData.CostSet(smithy, 1).Keys.Single(id => id != stone);
        foreach (int input in AiData.InputsOf(p.Data.Good(tool))) SetStock(p, input, p.Limits.InputStock);
        var toolNeed = p.AddNeed(tool);
        Assert.True(p.NeedsArrangement.TryPlaceNeed(toolNeed));
        // a good is built for while more of its needs are placed than it has productions
        var stoneNeeds = Enumerable.Range(0, p.CountProductionsOfType(stone) + 1).Select(_ => p.AddNeed(stone)).ToList();
        Assert.All(stoneNeeds, n => Assert.True(p.NeedsArrangement.PlaceResourceNeed(n)));

        EntityId Selected(int planks, int stones)
        {
            SetStock(p, plank, planks);
            SetStock(p, stone, stones);
            construction.OnOrderFinished(true);                         // the order before ended, the cost could not be paid
            Assert.False(construction.Order.IsValid);
            selection!.Run(new AiTaskContext(p, 0, new SlotUse(AiTaskNames.Selection)));
            return construction.Target;
        }
        int needed = AiData.CostSet(smithy, 2)[stone];
        SetStock(p, tool, 1);                                           // for the worker
        Assert.Equal(toolNeed.Id, Selected(90, needed));
        Assert.Contains(Selected(90, needed - 1), stoneNeeds.Select(n => n.Id));    // S 00593190 takes the toolmaker for ever
        Assert.DoesNotContain(stone, AiData.CostSet(p.Data.Building(construction.Order.BuildingType)!, 1).Keys);
        Assert.Equal(toolNeed.Id, Selected(0, needed - 1));             // the stock pays for neither
        output.WriteLine($"{smithy.Entry!.Key} waits for {needed} stone");
    }

    /// <summary>
    /// A shipyard's order goes on to the search for a place when the stock holds its cost once, another building's only when it
    /// holds it twice (S 005a1ac0 asks for twice the cost of both: a realm with little wood never got a ship).
    /// </summary>
    [Fact]
    public void AShipyardIsOrderedAtItsPlainCost()
    {
        if (Open(out var p, 1) is null) return;
        int shipyard = p.Construction.Ships.ShipyardType, smithy = p.NeedsConstruction.ProducerType(p.ToolGood, false);
        Assert.NotEqual(-1, shipyard);
        SetStock(p, p.ToolGood, 1);                                     // for the builder
        Assert.False(PaysFor(shipyard, 1, -1));
        Assert.False(PaysFor(smithy, 2, -1));
        Assert.True(PaysFor(shipyard, 1, 0));

        // whether the order passes the cost check with a stock of so many times the building's cost and so many more of each good
        bool PaysFor(int type, int times, int more)
        {
            foreach (var (good, amount) in AiData.CostSet(p.Data.Building(type)!, times)) SetStock(p, good, amount + more);
            p.Construction.Ships.Order.SetRing(type, p.Start, 16, 10, p.Now - 1e6f);        // older than every other request
            p.Construction.UpdateOrders(0);                                                 // taken
            Assert.Equal((type, BuildingConstruction.States.CheckCost), (p.Construction.Building.Order.BuildingType, p.Construction.Building.State));
            p.Construction.UpdateOrders(0);                                                 // the cost check
            return p.Construction.Building.State == BuildingConstruction.States.Searching;
        }
    }
}
