using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A match of the fight and catapult tests: its events with their ticks, buildings placed on the first free cell, streets. With
/// <c>announce</c> each tick announces the marked render inputs, as the session publishes one.
/// </summary>
sealed class FightMatch(World world, bool announce = false)
{
    public World World { get; } = world;
    public VillageSystem Village => World.System<VillageSystem>();
    public MilitarySystem Military => World.System<MilitarySystem>();
    public readonly List<(int Tick, SimEvent Event)> Events = new();

    public void Run(int ticks, Func<bool>? until = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            World.BeginTick();
            World.UpdateSystems();
            if (announce) Village.AnnounceMarkedRenderInputs();
            foreach (var e in World.TakeEvents()) Events.Add((World.Tick, e));
            if (until?.Invoke() == true) return;
        }
    }

    public Building? Place(int player, string type, IEnumerable<MapPos> cells, Func<MapPos, bool>? accept = null)
    {
        var entry = World.Registry!.Get(BaseKinds.Building, type);
        var q = World.System<MapSystem>().Query;
        foreach (var cell in cells)
        {
            if (accept is not null && !accept(cell)) continue;
            if (!q.CanPlaceBuildingTypeAt((BuildingDef)entry.Definition!, cell, player)) continue;
            if (!World.Execute(new PlaceBuilding(entry.OriginalId!.Value, cell.X, cell.Y), player).Accepted) continue;
            return Village.BuildingAt(cell);
        }
        return null;
    }

    public bool Connect(int player, Building b, MapPos to)
    {
        var flag = World.System<StreetNetSystem>().FlagById(b.EntranceFlag)!;
        return World.Execute(new StartStreet(flag.Cell.X, flag.Cell.Y, false), player).Accepted
            && World.Execute(new ExtendStreet(to.X, to.Y), player).Accepted;
    }

    public static IEnumerable<MapPos> Around(MapPos centre, int max) =>
        Enumerable.Range(0, max + 1).SelectMany(d => d == 0 ? new[] { centre } : HexGrid.Ring(centre, d));
}
