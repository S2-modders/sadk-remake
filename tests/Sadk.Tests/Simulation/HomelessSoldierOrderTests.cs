using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;
using States = Core.Game.Military.MilitarySystem.States;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A soldier without a home takes an open order where it stands, before it walks to a barracks
/// (<c>Soldier::TryCompleteOrderAtCurrentPos</c> S 0065a340 from <c>MoveToHome::Start</c> S 007776f0, with
/// <c>OrderSystem::FindOrderForSoldier</c> S 00561cb0), on MP_2P_steinfjord with players 0 and 1 as gods and no computers: the
/// castle, and a guard house on a street from it.
/// </summary>
public sealed class HomelessSoldierOrderTests(ITestOutputHelper output)
{
    sealed record Field(World World, Building Castle, Building Guard)
    {
        public VillageSystem Village => World.System<VillageSystem>();
        public MilitarySystem Military => World.System<MilitarySystem>();
        public SettlerSystem Settlers => World.System<SettlerSystem>();
        public StreetNetSystem Net => World.System<StreetNetSystem>();
        public MapPos CastleFlag => Net.FlagById(Castle.EntranceFlag)!.Cell;

        public List<SimEvent> Step(int n = 1)
        {
            var events = new List<SimEvent>();
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                events.AddRange(World.TakeEvents());
            }
            return events;
        }

        public RegistryEntry Good(int kind, int level) =>
            SoldierTable.GetSoldier(Village.MilitaryConfig, World.System<PlayerTable>()[0].Tribe!, kind, level)!.Entry!;

        public Soldier Soldier(int player, MapPos cell, RegistryEntry good) => (Soldier)Settlers.CreateSettler(player, cell, good, false)!;

        // the orders the garrisons made themselves, out of the way
        public void ClearOrders()
        {
            foreach (var o in Village.Orders.ToList()) Village.RemoveOrder(o);
        }
    }

    static Field? Open()
    {
        if (!MatchKit.Available) return null;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0, 1 } });
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var type = MatchKit.GuardHouseOf(world, 0);
        var flag = net.FlagById(castle.EntranceFlag)!.Cell;
        var path = new List<MapPos>();
        foreach (var c in HexGrid.Spiral(castle.Cell, 9))
        {
            if (HexGrid.Distance(c, castle.Cell) < 5 || !world.System<MapSystem>().Query.CanPlaceBuildingTypeAt((BuildingDef)type.Definition!, c, 0)) continue;
            if (!((IStreetNetQueries)net).PreviewStreet(0, StreetType.Land, new[] { flag }, HexGrid.Step(c, 1), path) || path.Count < 2) continue;
            Assert.True(world.Execute(new PlaceBuilding(type.Id, c.X, c.Y), 0).Accepted);
            Assert.NotNull(net.BuildStreet(0, path, StreetType.Land));
            var f = new Field(world, castle, village.BuildingAt(c)!);
            f.Step(2);
            f.ClearOrders();
            return f;
        }
        throw new InvalidOperationException("no site for the guard house");
    }

    [Fact]
    public void AtAFlagItTakesTheOrderAndGoesToTheBuildingThatWaits()
    {
        if (Open() is not { } f) return;
        int kind = f.Guard.SoldierKind;
        // the building waits for its one soldier: the one of its placing is gone
        var first = f.Military.SoldierById(Assert.Single(f.Guard.Military.Garrison))!;
        f.Military.Garrisons.UnlinkSoldier(f.Guard, first);
        f.Settlers.RemoveSettler(first);
        f.ClearOrders();
        var order = f.Village.CreateBuildingOrder(f.Guard, f.Good(kind, 0));
        var soldier = f.Soldier(0, f.CastleFlag, f.Good(kind, 1));      // every level of the kind will do (S 005619d0)
        f.World.TakeEvents();

        Assert.True(soldier.TryCompleteOrderAtCurrentPos());
        Assert.Equal(f.Guard.Id, soldier.Building);
        Assert.Contains(soldier.Id, f.Guard.Military.Garrison);
        Assert.Equal(States.ToBuilding, soldier.State);
        Assert.DoesNotContain(order, f.Village.Orders);
        Assert.Empty(f.Guard.Orders);
        var served = Assert.Single(f.World.TakeEvents().OfType<SettlerOrderServed>());
        Assert.Equal((order.Id, f.Guard.Id, EntityId.None, soldier.Id), (served.Order, served.Building, served.Supplier, served.Settler));

        int ticks = 0;
        for (; ticks < 1500 && !f.Military.Garrisons.IsPresentInBuilding(soldier, true); ticks++) f.Step();
        output.WriteLine($"in the guard house after {ticks} ticks");
        Assert.True(f.Military.Garrisons.IsPresentInBuilding(soldier, true));
    }

    [Fact]
    public void ASoldierLosingItsHomeUnderWayTakesTheOrderInItsWayHome()
    {
        if (Open() is not { } f) return;
        int kind = f.Guard.SoldierKind;
        var soldier = f.Soldier(0, f.CastleFlag, f.Good(kind, 0));
        soldier.StopAndSetState3();                                     // LeaveMap; MoveToHome starts two updates later
        var order = f.Village.CreateBuildingOrder(f.Guard, f.Good(kind, 1));
        // the castle would serve the order too, so it is emptied
        f.Castle.OutputStock.Clear();
        f.Step(6);
        Assert.Equal(f.Guard.Id, soldier.Building);
        Assert.DoesNotContain(order, f.Village.Orders);
        Assert.Equal(States.ToBuilding, soldier.State);
    }

    [Fact]
    public void InABuildingItLeavesItFirst()
    {
        if (Open() is not { } f) return;
        int kind = f.Guard.SoldierKind;
        f.Village.CreateBuildingOrder(f.Guard, f.Good(kind, 0));
        var soldier = f.Soldier(0, f.Castle.Cell, f.Good(kind, 0));
        Assert.True(soldier.TryCompleteOrderAtCurrentPos());
        Assert.Equal(f.Guard.Id, soldier.Building);
        Assert.Equal(States.LeavingSupplier, soldier.State);
    }

    [Fact]
    public void ABarracksOrderBecomesItsHome()
    {
        if (Open() is not { } f) return;
        var restock = f.Village.Categories.Single(c => c.Restock);
        f.Village.CreateBuildingOrder(f.Castle, f.Good(0, 0), restock);
        var soldier = f.Soldier(0, f.CastleFlag, f.Good(0, 0));
        Assert.True(soldier.TryCompleteOrderAtCurrentPos());
        Assert.Equal((EntityId.None, f.Castle.Id), (soldier.Building, soldier.Home));
        Assert.Equal(States.GoingHome, soldier.State);
        Assert.Contains(soldier.Id, f.Castle.HomeSettlers);
    }

    [Fact]
    public void ItTakesNothingWithoutAnOrderItCanFulfilAtAFlagOfItsPlayer()
    {
        if (Open() is not { } f) return;
        int kind = f.Guard.SoldierKind;
        var there = f.Soldier(0, f.CastleFlag, f.Good(kind, 0));
        Assert.False(there.TryCompleteOrderAtCurrentPos());             // no order at all
        var order = f.Village.CreateBuildingOrder(f.Guard, f.Good(kind, 0));
        var otherKind = f.Soldier(0, f.CastleFlag, f.Good(1 - kind, 0));
        Assert.False(otherKind.TryCompleteOrderAtCurrentPos());         // the other kind
        var enemy = f.Soldier(1, f.CastleFlag, f.Good(kind, 0));
        Assert.False(enemy.TryCompleteOrderAtCurrentPos());             // another player's flag
        var offRoad = f.Soldier(0, HexGrid.Step(f.CastleFlag, 1), f.Good(kind, 0));
        Assert.Null(f.Net.FindFlagAt(0, offRoad.Cell));
        Assert.False(offRoad.TryCompleteOrderAtCurrentPos());           // no flag
        Assert.Contains(order, f.Village.Orders);
        Assert.All(new[] { there, otherKind, enemy, offRoad }, s => Assert.False(s.Building.IsValid));
        // the flag of a net the ordering building is not in
        var castle1 = f.Village.Buildings.First(b => b.Owner == 1);
        Assert.Null(f.Village.FindOrderForSoldier(there, f.Net.FlagById(castle1.EntranceFlag)!));
        Assert.Same(order, f.Village.FindOrderForSoldier(there, f.Net.FlagById(f.Castle.EntranceFlag)!));
    }

    [Fact]
    public void AWoundedSoldierReplacesNobody()
    {
        if (Open() is not { } f) return;
        int kind = f.Guard.SoldierKind;
        var replacement = f.Village.Categories.Single(c => c.Replacement);
        var order = f.Village.CreateBuildingOrder(f.Guard, f.Good(kind, 1), replacement);
        var flag = f.Net.FlagById(f.Castle.EntranceFlag)!;
        var soldier = f.Soldier(0, f.CastleFlag, f.Good(kind, 1));
        Assert.Equal(soldier.MaxHealth, soldier.HitPoints);
        Assert.Same(order, f.Village.FindOrderForSoldier(soldier, flag));
        soldier.HitPoints--;
        Assert.Null(f.Village.FindOrderForSoldier(soldier, flag));      // Livepoints::IsBelowMax S 0065da70
        Assert.Null(f.Village.FindOrderForSoldier(f.Soldier(0, f.CastleFlag, f.Good(kind, 2)), flag));   // exactly its good
    }

    /// <summary>
    /// S 005619d0 with its last argument set: which ordered level a soldier of level 1 satisfies, by the order's category.
    /// </summary>
    [Fact]
    public void ThePromotionTakesUpToItsLevelAndTheExpeditionEverySoldier()
    {
        if (Open() is not { } f) return;
        var soldier = f.Soldier(0, f.CastleFlag, f.Good(0, 1));
        bool Ok(int kind, int level, Func<OrderCategory, bool> which) => f.Village.SoldierSatisfies(soldier, f.Good(kind, level), f.Village.Categories.First(which));
        Assert.Equal(new[] { true, true, false }, Enumerable.Range(0, 3).Select(l => Ok(0, l, c => c.PromotionZone == 2)));
        Assert.Equal(new[] { true, true, false }, Enumerable.Range(0, 3).Select(l => Ok(0, l, c => c.PromotionZone == 1)));
        Assert.False(Ok(1, 0, c => c.PromotionZone == 2));
        Assert.Equal(new[] { false, true, false }, Enumerable.Range(0, 3).Select(l => Ok(0, l, c => c.Replacement)));
        Assert.True(Ok(1, 0, c => c.EverySoldierKind));
        Assert.Equal(new[] { true, true, true }, Enumerable.Range(0, 3).Select(l => Ok(0, l, c => c.Index == 0)));
        Assert.False(Ok(1, 0, c => c.Index == 0));
    }
}
