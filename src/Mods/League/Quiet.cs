using Core.Game;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Registry;

namespace League;

/// <summary>
/// No warnings of goods or soldiers running short (<c>players.lowStock</c>): in this mode nobody builds, produces or
/// trains, so the base game's "running short" messages would only stand in the way of the lane's own.
/// </summary>
[SlotImplementation]
public sealed class NoStockWarnings(ILowStockRule below) : LowStockLayer(below)
{
    public override IReadOnlyList<(RegistryEntry Good, int Threshold)> Goods(in LowStockQuery query) => [];

    public override int Soldiers(in LowStockQuery query) => 0;
}

/// <summary>
/// The lane's tower asks for no soldiers: its garrison is of no use in this mode (the lane's units are the mod's own), and a
/// military building that waits for a soldier without a street makes the base game post "building is not connected" every
/// while. Every other building keeps the policy below.
/// </summary>
[SlotImplementation(Core.Game.Military.GarrisonPolicies.Original)]
public sealed class NoGarrisonOnTheLane(Core.Game.Military.IGarrisonPolicy below) : Core.Game.Military.GarrisonPolicy(below)
{
    public override int WantedSize(in Core.Game.Military.GarrisonContext g) => OnTheLane(g) ? 0 : base.WantedSize(g);

    public override RegistryEntry? NextOrder(in Core.Game.Military.GarrisonContext g) => OnTheLane(g) ? null : base.NextOrder(g);

    static bool OnTheLane(in Core.Game.Military.GarrisonContext g) => g.Military.World.System<LaneSystem>().IsLaneBuilding(g.Building.Id);
}
