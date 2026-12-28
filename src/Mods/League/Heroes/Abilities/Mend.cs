using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// Kostas': gives life back to the hurt units of his team around him and to himself.
/// </summary>
[SlotImplementation("league.ability.mend")]
public sealed class Mend : IHeroAbility
{
    public string? Refusal(in AbilityUse use) => Hurt(use).Count == 0 ? "unhurt" : null;

    // when it is not wasted on small wounds: of his own and his soldiers' together it heals at least three quarters of what it gives one
    public (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now)
    {
        int most = use.Powered(use.Def.Heal);
        return Hurt(use).Sum(u => Math.Min(most, u.MaxLife - u.Life)) >= most * 3 / 4 ? (use.Run.Cell, EntityId.None) : null;
    }

    public void Begin(in AbilityUse use)
    {
        foreach (var unit in Hurt(use))
        {
            unit.Heal(use.Powered(use.Def.Heal));
            use.World.Emit(new LaneUnitAffected(unit.Id, use.Run.Ability, use.World.Tick));
        }
    }

    static List<LaneUnit> Hurt(in AbilityUse use) =>
        use.Units(use.Hero!.Cell, use.Def.Radius, enemy: false).Where(u => u is not Ward && u.Life < u.MaxLife).ToList();
}
