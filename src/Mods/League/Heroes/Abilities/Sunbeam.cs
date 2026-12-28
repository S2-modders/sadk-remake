using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// Hatschepsut's: a moment after she called it, a beam of the sun strikes ONE enemy unit at the cell she aimed at or beside it:
/// a hero before a soldier, then the nearest to that cell, then the lowest id. It falls also when she has died meanwhile.
/// One unit, never a wave: the ability before it, which burnt every unit on a cell and its neighbours, cleared whole waves
/// and was taken out.
/// </summary>
[SlotImplementation("league.ability.sunbeam")]
public sealed class Sunbeam : IHeroAbility
{
    // the enemy's hero; without one in range a soldier it kills that her next blow does not
    public (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now)
    {
        if (now.Fleeing) return null;
        var (hero, def) = (use.Hero!, use.Def);
        if (now.Rival is { } rival) return HexGrid.Distance(rival.Cell, hero.Cell) <= def.Range ? (rival.Cell, rival.Id) : null;
        int damage = use.Powered(def.Damage);
        var prey = now.Enemies(hero, def.Range).Where(u => u.Life <= LaneUnit.AfterArmour(damage, u.Armour) && u.Life > LaneUnit.AfterArmour(hero.Damage, u.Armour)).MaxBy(u => u.Life);
        return prey is null ? null : (prey.Cell, prey.Id);
    }

    public void Begin(in AbilityUse use) { }

    public void End(in AbilityUse use) => use.Foremost(use.Run.Cell, use.Def.Radius)?.Hurt(use.Powered(use.Def.Damage), use.Run.Hero, use.Run.Player);
}
