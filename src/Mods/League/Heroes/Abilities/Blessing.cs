using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// Theofanos': for a while the tower's shots take nothing from the units of his team that stood around him, himself included. It is
/// kept for the enemy's tower: with none near it is refused.
/// </summary>
[SlotImplementation("league.ability.blessing")]
public sealed class Blessing : IHeroAbility
{
    public string? Refusal(in AbilityUse use) =>
        use.Lane.Tower(LaneSystem.EnemyOf(use.Run.Player)) is { } tower && HexGrid.Distance(tower.Cell, use.Hero!.Cell) <= use.Def.Near ? null : "no-tower";

    // at the edge of the tower's range or in it, with a soldier of his
    public (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now) =>
        use.Lane.Tower(LaneSystem.EnemyOf(use.Run.Player)) is { } tower && HexGrid.Distance(tower.Cell, use.Hero!.Cell) <= use.Lane.Numbers.TowerRange + 2
        && now.Soldiers(use.Hero, use.Def.Radius, enemy: false) >= 1 ? (use.Run.Cell, EntityId.None) : null;

    public void Begin(in AbilityUse use)
    {
        foreach (var unit in use.Units(use.Hero!.Cell, use.Def.Radius, enemy: false))
            if (unit is not Ward) use.Heroes.Lend(unit, use.Run.Ability, new Lent(TowerProof: true), use.Powered(use.Def.Ticks));
    }
}
