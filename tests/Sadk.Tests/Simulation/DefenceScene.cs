using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Village;
using NavalCombatFix.Combat;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A defended harbour with two sea connections on MP_2P_oases, for the defence by sea of a mod (<see cref="SeaLinkTests"/>) and of
/// navalcombatfix (<see cref="Mods.NavalCombatFix.NavalCombatTests"/>).
/// </summary>
static class DefenceScene
{
    // the harbour (82, 50) on landmass 17 has two routes, 54015 to (68, 34) on landmass 8 and 54016 to (68, 66) on landmass 33
    public static readonly EntityId Attacked = new(53979), North = new(53975), South = new(53978), NorthRoute = new(54015), SouthRoute = new(54016);

    public sealed record Defence(World World, Building Target, Building Beside, Building? FromNorth, Building? FromSouth, Building Attacker, Ship[] Ships)
    {
        public MilitarySystem Military => World.System<MilitarySystem>();
        public NavySystem Navy => World.System<NavySystem>();
        public CombatBook? Book => World.TryGetSystem<CombatBook>(out var b) ? b : null;
        public Building[] Buildings => new[] { Target, Beside, FromNorth, FromSouth, Attacker }.OfType<Building>().ToArray();
    }

    // player 1 (a god) owns the three harbours, its target guard house by the attacked one, a second guard house on that landmass
    // and one by each other harbour asked for; player 0 (a god) a guard house on the target's landmass; player 1's ships serve the
    // streets named; each guard house holds its soldiers
    public static Defence? DefenceSetup(SimulationCatalog catalog, bool north, bool south, params EntityId[] streetShips)
    {
        if (!MatchKit.Available) return null;
        var loaded = MatchKit.Map("MP_2P_oases");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0, 1 } }, catalog);
        world.TakeEvents();
        world.Step();
        var navy = world.System<NavySystem>();
        var map = world.System<MapSystem>();
        var village = world.System<VillageSystem>();
        var attacked = navy.HarbourById(Attacked)!;
        foreach (var h in new[] { attacked, navy.HarbourById(North)!, navy.HarbourById(South)! }) map.AddTerritorySource(h.Cell, 8, 1, true);
        world.Step();
        Building Place(int player, MapPos around, int from, int to, Building? apart = null)
        {
            var entry = MatchKit.GuardHouseOf(world, player);
            int continent = map.ContinentAt(around);
            foreach (var c in Enumerable.Range(from, to - from + 1).SelectMany(d => HexGrid.Ring(around, d)))
            {
                if (!map.InMap(c) || map.ContinentAt(c) != continent || apart is not null && HexGrid.Distance(c, apart.Cell) < 4) continue;
                if (!map.Query.CanPlaceBuildingTypeAt((BuildingDef)entry.Definition!, c, player)) continue;
                if (!world.Execute(new PlaceBuilding(entry.OriginalId!.Value, c.X, c.Y), player).Accepted) continue;
                return village.BuildingAt(c)!;
            }
            throw new InvalidOperationException($"no place for a guard house of {player} around {around}");
        }
        var target = Place(1, attacked.Cell, 3, 5);
        var beside = Place(1, attacked.Cell, 3, 7, target);
        var fromNorth = north ? Place(1, navy.HarbourById(North)!.Cell, 3, 6) : null;
        var fromSouth = south ? Place(1, navy.HarbourById(South)!.Cell, 3, 6) : null;
        // player 0's territory on the attacked landmass, 9 to 11 cells from the target
        var source = Enumerable.Range(9, 3).SelectMany(d => HexGrid.Ring(target.Cell, d))
            .First(c => map.InMap(c) && map.ContinentAt(c) == map.ContinentAt(target.Cell) && map.TerritoryAt(c) != 1 && HexGrid.Distance(c, attacked.Cell) > 8);
        map.AddTerritorySource(source, 3, 0, true);
        world.Step();
        var attacker = Place(0, source, 0, 3);
        var ships = streetShips.Select(r =>
        {
            var route = navy.RouteById(r)!;
            var home = navy.HarbourById(route.HarbourA == Attacked ? route.HarbourB : route.HarbourA)!;
            var ship = navy.CreateShip(1, navy.FindExitConnectedTo(home, attacked)!.Cell);
            navy.ReturnToOwnHarbour(ship);
            Assert.Equal(r, ship.Movement.Route);
            return ship;
        }).ToArray();
        var d = new Defence(world, target, beside, fromNorth, fromSouth, attacker, ships);
        var military = d.Military;
        for (int i = 0; i < 200 && !d.Buildings.All(b => military.Garrisons.GarrisonOf(b).Any(military.Garrisons.IsAvailableInBuilding)); i++) world.Step();
        Assert.All(d.Buildings, b => Assert.Contains(military.Garrisons.GarrisonOf(b), military.Garrisons.IsAvailableInBuilding));
        return d;
    }

    // player 0's attack from the target's own landmass, then the defenders' dispatch at the full fraction
    public static Fight Attack(Defence d)
    {
        var fight = d.Military.AttackDispatch.StartAttack(0, d.Target, 1f);
        d.Military.AttackDispatch.DispatchDefenders(fight, 1f);
        return fight;
    }

    public static Soldier[] Sent(Defence d, Fight f, int side, Building b) =>
        f.Sides[side].Soldiers.Select(id => d.Military.SoldierById(id)!).Where(s => s.Building == b.Id).ToArray();
}
