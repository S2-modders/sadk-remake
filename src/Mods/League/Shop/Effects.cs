using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// The wearer's basic attack has hit a unit, which lives on, for <paramref name="Damage"/> before its armour.
/// </summary>
public readonly record struct ItemHit(HeroSystem Heroes, LeagueEffectDef Effect, Hero Wearer, LaneUnit Struck, int Damage);

/// <summary>
/// The wearer at one of the moments that come again and again while it lives (<see cref="LeagueHeroRulesDef.HealTicks"/>).
/// </summary>
public readonly record struct ItemWear(HeroSystem Heroes, LeagueEffectDef Effect, Hero Wearer);

/// <summary>
/// An item's special effect, a named piece: a <see cref="LeagueEffectDef"/> names it and holds its numbers. One object serves every
/// match and keeps nothing.
/// </summary>
[Slot(HeroNames.Effects, Pieces = true)]
public interface IItemEffect
{
    /// <summary>
    /// What wearing it changes of the hero's stats beyond the item's own values.
    /// </summary>
    HeroStats Worn(HeroStats stats, LeagueEffectDef effect) => stats;

    /// <summary>
    /// The wearer's basic attack has hit a unit, which lives on.
    /// </summary>
    void Struck(in ItemHit hit) { }

    /// <summary>
    /// Every <see cref="LeagueHeroRulesDef.HealTicks"/> ticks while the wearer lives.
    /// </summary>
    void Again(in ItemWear worn) { }
}

/// <summary>
/// The Ice: a hit slows the struck unit for a while; the next hit starts the while over.
/// </summary>
[SlotImplementation("league.effect.slow")]
public sealed class SlowOnHit : IItemEffect
{
    public void Struck(in ItemHit hit) => hit.Heroes.Lend(hit.Struck, hit.Effect.Entry!.Key, armour: 0, -hit.Effect.Amount, hit.Effect.Ticks);
}

/// <summary>
/// The Sunglasses: the tower's shots miss the wearer more often.
/// </summary>
[SlotImplementation("league.effect.dodge")]
public sealed class DodgeTheTower : IItemEffect
{
    public HeroStats Worn(HeroStats stats, LeagueEffectDef effect) => stats with { Dodge = Math.Min(100, stats.Dodge + effect.Amount) };
}

/// <summary>
/// The Hippie glasses: the wearer regains more life again and again, wherever it is.
/// </summary>
[SlotImplementation("league.effect.regenerate")]
public sealed class Regenerate : IItemEffect
{
    public HeroStats Worn(HeroStats stats, LeagueEffectDef effect) => stats with { Regeneration = stats.Regeneration + effect.Amount };
}

/// <summary>
/// The Skull: a share of a hit's damage, in percent of what the target's armour lets through, comes back as life.
/// </summary>
[SlotImplementation("league.effect.leech")]
public sealed class LeechLife : IItemEffect
{
    public void Struck(in ItemHit hit) =>
        hit.Wearer.Heal(Math.Max(1, LaneUnit.AfterArmour(hit.Damage, hit.Struck.Armour) * hit.Effect.Amount / 100));
}

/// <summary>
/// The Orb: the wearer's ability reaches more cells around (<see cref="HeroSystem.AbilityOf"/>).
/// </summary>
[SlotImplementation("league.effect.widen")]
public sealed class WidenAbility : IItemEffect
{
    public HeroStats Worn(HeroStats stats, LeagueEffectDef effect) => stats with { Width = stats.Width + effect.Amount };
}

/// <summary>
/// The Lamp: the wearer lifts the fog farther around itself as it goes.
/// </summary>
[SlotImplementation("league.effect.farSight")]
public sealed class SeeFarther : IItemEffect
{
    public HeroStats Worn(HeroStats stats, LeagueEffectDef effect) => stats with { Sight = stats.Sight + effect.Amount };
}

/// <summary>
/// The flowers: the soldiers of the wearer's team around it regain life again and again, with
/// <see cref="LeagueEffectDef.Self"/> (the red flower) the wearer too.
/// </summary>
[SlotImplementation("league.effect.bloom")]
public sealed class HealAround : IItemEffect
{
    public void Again(in ItemWear worn)
    {
        var (wearer, effect) = (worn.Wearer, worn.Effect);
        foreach (var unit in worn.Heroes.World.System<LaneSystem>().UnitsNear(wearer.Cell, effect.Radius))
            if (unit == wearer ? effect.Self : unit.Team == wearer.Team && unit is not (Hero or Ward)) unit.Heal(effect.Amount);
    }
}
