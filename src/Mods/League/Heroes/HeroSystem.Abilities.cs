using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// What is lent to a unit for a time (<see cref="HeroSystem.Lend(LaneUnit, string, in Lent, int)"/>).
/// </summary>
/// <param name="Armour">armour points</param>
/// <param name="Speed">speed in percent of the one it has otherwise, negative to slow it</param>
/// <param name="Damage">a wave's soldier's damage in percent of what it has otherwise</param>
/// <param name="Bounty">a hero's: more coin per kill, in percent</param>
/// <param name="Strike">a hero's: how much harder its next basic attack is, in percent; that attack ends the whole loan</param>
/// <param name="TowerProof">a tower's shots take nothing from it</param>
public readonly record struct Lent(int Armour = 0, int Speed = 0, int Damage = 0, int Bounty = 0, int Strike = 0, bool TowerProof = false);

/// <summary>
/// What a unit has for a time on top of its own (<see cref="Lent"/>, in points): at its end exactly what it gave is taken back.
/// </summary>
public sealed class Boost
{
    [Saved] public EntityId Unit;

    /// <summary>What gave it (an ability's or effect's key): the same source again renews it instead of adding.</summary>
    [Saved] public string Source = "";

    [Saved] public int Armour, Speed, UntilTick;

    /// <inheritdoc cref="Lent"/>
    [Saved] public int Damage, Bounty, Strike;

    /// <inheritdoc cref="Lent"/>
    [Saved] public bool TowerProof;
}

/// <summary>
/// A wave's soldier that has eyes for one enemy alone, until a tick.
/// </summary>
public sealed class Taunt
{
    [Saved] public EntityId Unit, By;

    /// <summary>The ability that did it.</summary>
    [Saved] public string Source = "";

    [Saved] public int UntilTick;
}

/// <summary>
/// An ability at work, from its use to its end.
/// </summary>
public sealed class AbilityRun
{
    [Saved] public EntityId Hero;

    [Saved] public int Player;

    /// <summary>The <see cref="LeagueAbilityDef"/>'s key.</summary>
    [Saved] public string Ability = "";

    /// <summary>The cell and unit it was used on (<see cref="EntityId.None"/> for none).</summary>
    [Saved] public MapPos Cell;

    /// <inheritdoc cref="Cell"/>
    [Saved] public EntityId Target = EntityId.None;

    /// <summary>The hero's power when it used it: 100 and what its goods and items add.</summary>
    [Saved] public int Power = 100;

    [Saved] public int UntilTick;

    /// <summary>The units it has touched, for one that touches each once.</summary>
    [Saved] public List<EntityId> Touched = new();
}

/// <summary>
/// A unit has something on it for a time (a <paramref name="Source"/>'s armour and speed, a root, a taunt), until the tick; the
/// present tick for one that is over at once (a heal) or before its time.
/// </summary>
public sealed record LaneUnitAffected(EntityId Unit, string Source, int UntilTick) : SimEvent;

/// <summary>
/// The abilities and the timed effects.
/// </summary>
public sealed partial class HeroSystem
{
    [Saved] List<Boost> boosts = new();
    [Saved] List<AbilityRun> runs = new();
    [Saved] List<Taunt> taunts = new();

    /// <summary>
    /// Whether the player's hero could use its ability at the cell (or on the target) now.
    /// </summary>
    public CommandResult CanUseAbility(int player, MapPos cell, EntityId target)
    {
        if (HeroOf(player) is not { } hero) return NoHero;
        if (World.Tick < PlayerOf(player)!.AbilityReadyAtTick) return CommandResult.Refused("cooldown");
        var use = NewUse(hero, cell, target);
        if (use.Def.Range > 0 && HexGrid.Distance(hero.Cell, use.Run.Cell) > use.Def.Range) return CommandResult.Refused("too-far");
        return PieceOf(use.Def).Refusal(use) is { } code ? CommandResult.Refused(code) : CommandResult.Ok;
    }

    public void UseAbility(int player, MapPos cell, EntityId target)
    {
        if (HeroOf(player) is not { } hero) return;
        var p = PlayerOf(player)!;
        var use = NewUse(hero, cell, target);
        p.AbilityReadyAtTick = World.Tick + CooldownOf(p);
        World.Emit(new AbilityUsed(hero.Id, player, use.Run.Ability, use.Run.Cell, use.Run.Target, p.AbilityReadyAtTick));
        runs.Add(use.Run);
        PieceOf(use.Def).Begin(use);
    }

    // a use of the hero's ability now; on a target it is at the target's cell, unless the piece aims for itself
    AbilityUse NewUse(Hero hero, MapPos cell, EntityId target)
    {
        string key = World.Registry!.Get<LeagueChampDef>(hero.Champ).Ability;
        var def = AbilityOf(key, hero.Owner);
        var on = target.Value > 0 && World.Settler(target) is LaneUnit { Alive: true } unit ? unit : null;
        var use = new AbilityUse(this, new AbilityRun
        {
            Hero = hero.Id, Player = hero.Owner, Ability = key, Cell = on?.Cell ?? cell, Target = on?.Id ?? EntityId.None,
            Power = 100 + StatsOf(PlayerOf(hero.Owner)!).Power, UntilTick = World.Tick + def.Ticks,
        }, def);
        (PieceOf(def) as IAimedAbility)?.Aim(use);
        return use;
    }

    /// <summary>
    /// The ability's cooldown for the player in ticks: his champ's, shortened by what he carries.
    /// </summary>
    public int CooldownOf(HeroPlayer p) =>
        Math.Max(1, World.Registry!.Get<LeagueChampDef>(p.Champ).Cooldown * Math.Max(0, 100 - StatsOf(p).Haste) / 100);

    IHeroAbility PieceOf(LeagueAbilityDef def) =>
        World.Named.TryGet<IHeroAbility>(HeroNames.Abilities, def.Piece, out var piece) ? piece
        : throw new InvalidOperationException($"no ability {def.Piece} is registered");

    void RunAbilities()
    {
        foreach (var run in runs.ToList())
        {
            var use = new AbilityUse(this, run, AbilityOf(run.Ability, run.Player));
            if (World.Tick < run.UntilTick)
            {
                PieceOf(use.Def).Running(use);
                continue;
            }
            runs.Remove(run);
            PieceOf(use.Def).End(use);
        }
    }

    // ── what abilities and items do to units for a time ────────────────────────────────────────────────────────────

    /// <summary>
    /// Lends the unit armour and speed for <paramref name="ticks"/> ticks: <paramref name="speed"/> is in percent of the speed it
    /// has otherwise, negative to slow it. From the same source again it starts over.
    /// </summary>
    public void Lend(LaneUnit unit, string source, int armour, int speed, int ticks) => Lend(unit, source, new Lent(armour, speed), ticks);

    /// <summary>
    /// Lends the unit something for <paramref name="ticks"/> ticks; from the same source again it starts over.
    /// </summary>
    public void Lend(LaneUnit unit, string source, in Lent what, int ticks)
    {
        var boost = boosts.Find(b => b.Unit == unit.Id && b.Source == source);
        if (boost is null) boosts.Add(boost = new Boost { Unit = unit.Id, Source = source });
        else Give(unit, boost, -1);
        (boost.Armour, boost.Speed, boost.UntilTick) = (what.Armour, unit.SpeedPercent * what.Speed / 100, World.Tick + ticks);
        boost.Damage = unit is WaveSoldier soldier ? soldier.Damage * what.Damage / 100 : 0;
        (boost.Bounty, boost.Strike, boost.TowerProof) = (what.Bounty, what.Strike, what.TowerProof);
        Give(unit, boost, 1);
        World.Emit(new LaneUnitAffected(unit.Id, source, boost.UntilTick));
        if (unit is Hero hero) AnnounceStats(hero);
    }

    // puts what is lent on the unit (sign 1) or takes it back (-1)
    static void Give(LaneUnit unit, Boost b, int sign)
    {
        unit.Armour += sign * b.Armour;
        unit.SpeedPercent += sign * b.Speed;
        if (unit is WaveSoldier soldier) soldier.Damage += sign * b.Damage;
    }

    /// <summary>
    /// Whether a tower's shots take nothing from the unit now.
    /// </summary>
    public bool TowerProof(EntityId unit) => boosts.Exists(b => b.TowerProof && b.Unit == unit && World.Tick < b.UntilTick);

    /// <summary>
    /// What is lent to the player's hero of coin per kill, in percent.
    /// </summary>
    public int LentBounty(HeroPlayer p) => boosts.Where(b => b.Unit == p.Hero).Sum(b => b.Bounty);

    /// <summary>
    /// The damage of the basic attack the hero strikes now: its own, raised by what is lent it for its next one, which is used up.
    /// </summary>
    public int StrikeDamage(Hero hero)
    {
        int damage = hero.Damage;
        foreach (var b in boosts.Where(b => b.Unit == hero.Id && b.Strike != 0).ToList())
        {
            damage += hero.Damage * b.Strike / 100;
            TakeBack(b, hero);
            World.Emit(new LaneUnitAffected(hero.Id, b.Source, World.Tick));
        }
        return damage;
    }

    /// <summary>
    /// Has a wave's soldier attack one enemy and nobody else for <paramref name="ticks"/> ticks, wherever it stands
    /// (<see cref="TaunterOf"/>). A later one takes its place.
    /// </summary>
    public void TurnOn(LaneUnit unit, LaneUnit enemy, string source, int ticks)
    {
        taunts.RemoveAll(t => t.Unit == unit.Id);
        var taunt = new Taunt { Unit = unit.Id, By = enemy.Id, Source = source, UntilTick = World.Tick + ticks };
        taunts.Add(taunt);
        World.Emit(new LaneUnitAffected(unit.Id, source, taunt.UntilTick));
    }

    /// <summary>
    /// The enemy the unit has eyes for alone now, or null: also when that enemy is dead or not to be seen.
    /// </summary>
    public LaneUnit? TaunterOf(LaneUnit unit) =>
        taunts.Find(t => t.Unit == unit.Id && World.Tick < t.UntilTick) is { } t && Lane.UnitById(t.By) is { Targetable: true } by ? by : null;

    /// <summary>
    /// Roots the unit for <paramref name="ticks"/> ticks; a longer root it is under already stays.
    /// </summary>
    public void Root(LaneUnit unit, string source, int ticks)
    {
        unit.RootedUntilTick = Math.Max(unit.RootedUntilTick, World.Tick + ticks);
        World.Emit(new LaneUnitAffected(unit.Id, source, unit.RootedUntilTick));
    }

    void TakeBack(Boost b, LaneUnit unit)
    {
        boosts.Remove(b);
        Give(unit, b, -1);
        if (unit is Hero hero) AnnounceStats(hero);
    }

    // takes back what has run out; what a dead unit had goes with it
    void EndBoosts()
    {
        foreach (var b in boosts.ToList())
        {
            var unit = World.Settler(b.Unit) as LaneUnit;
            if (unit is not { Alive: true }) boosts.Remove(b);
            else if (World.Tick >= b.UntilTick) TakeBack(b, unit);
        }
        taunts.RemoveAll(t => World.Tick >= t.UntilTick || Lane.UnitById(t.Unit) is null || Lane.UnitById(t.By) is null);
    }
}
