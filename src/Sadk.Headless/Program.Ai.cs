using Core.Game.AI;
using Core.Game.AI.Expansion;
using Core.Game.AI.Needs;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Sadk.Headless;

static partial class Program
{
    /// <summary>
    /// <c>--ai</c>: what each computer player waits for, at the end of a run: the stage of its build order, its tools and
    /// soldiers in stock, the expansion request in work with its age, the military building creation's order, the resource
    /// system's queue, its ship construction (the order, its harbours with the sea routes, its ships and whether a shipyard found
    /// a place), then per wanted good its needs (all, placed in a cell, queued with the resource system), its
    /// productions, its stock and the owned resource cells of its mining good; last its construction sites with what they hold
    /// and wait for.
    /// </summary>
    static void PrintComputerPlayers(World world)
    {
        if (!world.TryGetSystem<ComputerPlayerSystem>(out var system)) return;
        foreach (var p in system.AiPlayers)
            if (p is { Active: true, Tribe: not null })
            {
                PrintComputerPlayer(p);
                PrintSites(world, p);
            }
    }

    static void PrintComputerPlayer(AiPlayer p)
    {
        string Good(int id) => p.Data.Good(id)?.Entry?.Key ?? $"{(uint)id:x8}";
        string Building(int id) => p.Data.BuildingEntry(id)?.Key ?? "none";
        string Request(ExpansionTarget t) => t.Kind == 0 ? "none" : $"kind {t.Kind} at {t.Pos}, {p.Now - t.Time:F0} s old";
        var creation = p.Military.MilitaryCreation;
        Console.WriteLine($"computer player {p.Slot} ({p.Tribe?.Entry?.Key}): AI time {p.Now:F0} s, build order stage {p.NeedCreation.Stage}, {p.Cells.All.Count} cells, " +
                          $"{p.Buildings.Count} buildings, tools {p.Stock(p.ToolGood)}, soldiers {p.StockedSoldiers()} (one to send: {creation.HasStockedSoldier()})");
        Console.WriteLine($"  expansion: source {p.Expansion.Source}, current {Request(p.Expansion.Current)}, candidate {Request(p.Expansion.Candidate)}; " +
                          $"requests 1 {Request(p.ResourceAi.Target)}; 2 {Request(p.Cells.CellExpansionTarget)}; 3 {Request(p.NeedsArrangement.Target)}; 4 {Request(p.Military.AttackExpansionTarget)}");
        Console.WriteLine($"  military building: order {(creation.Order.IsValid ? $"{Building(creation.Order.BuildingType)}, {p.Now - creation.Order.Timestamp:F0} s old" : "none")}, " +
                          $"target {Request(creation.Target)}, cooldown {creation.CooldownTicks}, attempt {creation.AttemptIndex}; " +
                          $"casern: switch {p.CasernPlacementEnabled}, order {(p.Military.Casern.Order.IsValid ? $"at {p.Military.Casern.Order.CellPos}" : "none")}; " +
                          $"resource queue: {string.Join(", ", p.ResourceAi.Queue.Select(n => Good(n.GoodId)))}");
        var ships = p.Construction.Ships;
        Console.WriteLine($"  ships: switch {p.ShipConstructionEnabled}, shipyard {Building(ships.ShipyardType)}, order " +
                          $"{(ships.Order.IsValid ? $"at {ships.Order.Pos}, {p.Now - ships.Order.Timestamp:F0} s old" : "none")}; harbours: " +
                          (string.Join("; ", p.Harbors.Values.Select(h => $"{h.Cell}{(p.ForbiddenHarborPositions.Contains(h.Cell) ? " forbidden" : "")}, " +
                              $"routes {ships.CountSeaRoutesOnContinent(h.ContinentId)}, own ships {ships.CountOwnShipsOnContinent(h.ContinentId)}" +
                              (p.Cells.At(GridPos.CellOf(h.Cell)) is not { } at ? ", no cell" : $"{(at.IsFull(ships.ShipGood) ? ", no place found" : "")}{(at.HasFreeProductionOfType(ships.ShipGood) ? ", a shipyard stands" : "")}"))) is { Length: > 0 } all ? all : "none"));
        foreach (var g in p.NeedsA.Values.Concat(p.NeedsB.Values).GroupBy(n => n.GoodId).OrderBy(g => Good(g.Key), StringComparer.Ordinal))
        {
            int mining = p.Data.Good(g.Key) is { MiningGood: not null } ? p.MiningGoodOf(g.First()) : -1;
            Console.WriteLine($"  need {Good(g.Key)}: {g.Count()}, {g.Count(n => n.Cell is not null)} placed, {g.Count(n => n.PlacementPending)} queued, " +
                              $"{g.Count(n => n.Production is not null)} served; {p.CountProductionsOfType(g.Key)} productions, stock {p.Stock(g.Key)}, " +
                              $"inputs supplied {p.NeedsArrangement.AreInputsSupplied(g.Key)}{(mining == -1 ? "" : $", owned cells of {Good(mining)}: {OwnedResourceCells(p, mining)}")}");
        }
    }

    // the player's construction sites: the part done, the goods on the site, the requests (with a package on its way or open), the
    // builders and orders, and whether a street joins the entrance flag to the player's first storehouse
    static void PrintSites(World world, AiPlayer p)
    {
        var village = world.System<VillageSystem>();
        var home = village.DepotBuildings.FirstOrDefault(b => b.Owner == p.Slot && b.Finished) is { } store ? village.EntranceFlagOf(store) : null;
        foreach (var b in village.Buildings)
        {
            if (b.Owner != p.Slot || b.Finished) continue;
            string goods = string.Join(", ", b.Construction.Stock.Entries.Select(e => $"{e.Key.Key} {e.Value}"));
            string requests = string.Join(", ", b.Requests.All.Select(r => $"{r.Good.Key}{(r.Assigned ? " on its way" : "")}"));
            var flag = village.EntranceFlagOf(b);
            Console.WriteLine($"  site {(b.ConstructionType ?? b.Type)?.Key} at {b.Cell}: left {b.Construction.RemainingA:F2} and {b.Construction.RemainingB:F2}, holds {goods}; " +
                              $"waits for {requests}; workers {b.WorkerSlots.Count(id => id.IsValid)}, orders {string.Join(", ", b.Orders.Select(o => o.Good.Key))}; " +
                              $"joined to the storehouse: {flag is not null && home is not null && flag.NetContinent(0) == home.NetContinent(0)}");
        }
    }

    // the player's AI cells in which the resource claims find a free owned resource cell of the good
    static int OwnedResourceCells(AiPlayer p, int good)
    {
        int n = 0;
        foreach (var cell in p.Cells.All)
            if (p.ResourceAdds.FindBestOwnedCell(p, p.System.ResourceMap, cell.Pos, good).X >= 0) n++;
        return n;
    }
}
