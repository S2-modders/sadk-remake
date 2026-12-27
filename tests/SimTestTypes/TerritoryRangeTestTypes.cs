using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's <c>village.territoryRange</c>: the test's fort (TerritoryChangeTests) holds 3 cells more than its type while it is
/// sound, 2 fewer when it is damaged, and no land at all with 10 hit points or fewer; every other building as in the base game.
/// </summary>
[SlotImplementation]
public sealed class SoundFortsHoldMore(ITerritoryRangeRule below) : TerritoryRangeLayer(below)
{
    public override int Range(in TerritoryRangeQuery q) => q.Type.Entry?.Key != "fort" ? base.Range(q)
        : q.Building.Hitpoints >= q.Type.Health ? base.Range(q) + 3
        : q.Building.Hitpoints > 10 ? base.Range(q) - 2 : 0;
}

/// <summary>
/// A mod's <c>village.territoryRange</c> that forwards every question (TerritoryChangeTests).
/// </summary>
[SlotImplementation]
public sealed class ForwardingTerritoryRange(ITerritoryRangeRule below) : TerritoryRangeLayer(below);
