using Core.Game.Map;
using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// What a player sees: his hero's surroundings, which stay explored, and his ward's, which the screen shows while it stands.
/// </summary>
public sealed partial class HeroSystem
{
    // each team's ward that was announced; not saved, so a loaded match announces a standing one anew for the screen
    readonly EntityId[] announced = new EntityId[LeagueNames.Teams];

    /// <summary>
    /// Explores the map around the player's hero, farther by what its items add. What is explored stays so: the game's exploration
    /// has no way back.
    /// </summary>
    public void Explore(MapPos cell, int radius, int player)
    {
        if (PlayerOf(player) is { Champ.Length: > 0 } p) radius += StatsOf(p).Sight;
        if (Map.HasUnexploredInRadius(cell, player, radius)) Map.ExploreArea(cell, radius, player);
    }

    public CommandResult CanPlaceWard(int player, MapPos cell) =>
        HeroOf(player) is not { } hero ? NoHero
        : HexGrid.Distance(hero.Cell, cell) > Numbers.WardReach ? CommandResult.Refused("too-far")
        : !Map.IsWalkable(cell) ? CommandResult.Refused("blocked")
        : CommandResult.Ok;

    public void PlaceWard(int player, MapPos cell)
    {
        if (HeroOf(player) is { } hero) EndRecall(hero);
        SendWardHome(player);
        var ward = (Ward)World.SpawnSettler(World.Registry!.Get("good", LeagueNames.WardGood), player, cell, leaveBuilding: false)!;
        ward.Life = ward.MaxLife = 1;
        ward.UntilTick = World.Tick + Numbers.WardTicks;
        PlayerOf(player)!.Ward = ward.Id;
        Announce(ward, player, placed: true);
    }

    // The ward explores nothing in the simulation, whose exploration cannot be taken back: the screen shows the cells around a
    // standing ward (Client/Depth/WardSight.cs), and the engine's own event of a changed exploration has it look at them again
    void Announce(Ward ward, int player, bool placed)
    {
        announced[player] = placed ? ward.Id : EntityId.None;
        World.Emit(new WardChanged(ward.Id, player, ward.Cell, placed));
        int far = Numbers.WardSight + 1;
        World.Emit(new MapChanged(MapLayer.Exploration, new GridRect(ward.Cell.X - far, ward.Cell.Y - far, ward.Cell.X + far, ward.Cell.Y + far).Clamp(Map.Width, Map.Height), player));
    }

    /// <summary>
    /// The player's ward goes, if one stands. Not from a settler's own update: it is removed at once.
    /// </summary>
    internal void SendWardHome(int player)
    {
        var p = PlayerOf(player)!;
        if (World.Settler(p.Ward) is Ward ward)
        {
            ward.Life = 0;
            ward.Remove();
            Announce(ward, player, placed: false);
        }
        p.Ward = EntityId.None;
    }

    void WatchWard(HeroPlayer p)
    {
        if (World.Settler(p.Ward) is not Ward ward) return;
        if (World.Tick >= ward.UntilTick) SendWardHome(p.Player);
        else if (announced[p.Player] != p.Ward) Announce(ward, p.Player, placed: true);
    }
}
