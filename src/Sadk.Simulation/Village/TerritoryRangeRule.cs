using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// What <see cref="ITerritoryRangeRule.Range"/> is asked: how many cells around it the building <paramref name="Building"/> holds
/// for its owner.
/// </summary>
/// <param name="Building">the building; while it is being placed it has neither workers nor a garrison yet</param>
/// <param name="Type">its type</param>
/// <param name="Range">the type's range (<c>bp_setTerritoryRange</c>, <see cref="MilitarySection.TerritoryRange"/>), above 0</param>
/// <param name="Bonus">the owner's sacrifice modifier 14 (<c>Effect_ExpandTerritory</c>), 0 without the blessing</param>
[ModApi(Since = "0.4.1")]
public readonly record struct TerritoryRangeQuery(Building Building, BuildingDef Type, int Range, int Bonus);

/// <summary>
/// <c>village.territoryRange</c> (mod-surface.md E8): the range of a building's territory
/// (<c>NVillage::Military::GetTerritoryRange</c> S 0055fca0), for a type that has one (a type without a range of its own holds no
/// land, and the rule is not asked). The base game's (core.game, <see cref="CoreGameTerritoryRange"/>) is the type's range plus
/// the owner's sacrifice modifier.
/// <para>
/// The answer becomes the building's range (<see cref="Building.TerritoryRange"/>) and stays in force until the rule is asked
/// again: when the building is placed or conquered, when its type or its owner's modifier changes, and when a mod asks for it
/// (<see cref="VillageSystem.RefreshTerritoryRange"/>, for a range that follows something else, the garrison say). So the land a
/// building gives back is the land it took, whatever the rule would answer by then. A save holds a range other than the base
/// game's. An answer is 0 (no land) or more; a negative one is refused.
/// </para>
/// <para>
/// The computer players weigh a place for a building by its type's range, as the original does.
/// </para>
/// </summary>
[ModApi(Since = "0.4.1")]
[Slot("village.territoryRange")]
public interface ITerritoryRangeRule
{
    /// <summary>
    /// The building's range in cells, at least 0.
    /// </summary>
    int Range(in TerritoryRangeQuery q);
}

/// <summary>
/// core.game's <c>village.territoryRange</c>: the type's range plus the owner's sacrifice modifier 14 (S 0055fca0).
/// </summary>
[ModApi(Since = "0.4.1")]
[SlotImplementation]
public class CoreGameTerritoryRange : ITerritoryRangeRule
{
    /// <inheritdoc/>
    public virtual int Range(in TerritoryRangeQuery q) => q.Range + q.Bonus;
}
