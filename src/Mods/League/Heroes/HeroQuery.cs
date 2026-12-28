using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace League;

/// <summary>
/// A player's side of the game as the screen shows it: what the events have told of it, for a screen that comes later (a loaded
/// match, a panel opened). Ticks are the world's (<see cref="IWorldView.Tick"/>).
/// </summary>
/// <param name="Champ">the chosen champ's key; empty before the choice</param>
/// <param name="Hero">the living hero, or none</param>
/// <param name="Cell">where it stands; no cell without a living hero</param>
/// <param name="Life">its life, 0 without a living hero</param>
/// <param name="MaxLife">its full life</param>
/// <param name="ReturnsAtTick">the tick a dead hero comes back at; -1 while it lives or before the first</param>
/// <param name="Coin">the player's coin</param>
/// <param name="AbilityReadyAtTick">the ability is ready from this tick on</param>
/// <param name="Cooldown">the ability's whole cooldown in ticks, for the player's present haste</param>
/// <param name="Bag">the keys of the goods in the bag</param>
/// <param name="Worn">the key of the item in each <see cref="ItemSlot"/>, empty for none</param>
/// <param name="Stats">the hero's stats with what is lent it now; before the choice all 0</param>
/// <param name="Ward">the standing ward, or none</param>
/// <param name="WardCell">where it stands</param>
/// <param name="WardUntilTick">when it goes home</param>
/// <param name="AtShop">the hero stands near enough to its team's shop to buy</param>
/// <param name="Level">the hero's level, from 1</param>
/// <param name="Experience">its experience since the match's start</param>
/// <param name="LevelFrom">the experience its level began at</param>
/// <param name="LevelTo">the experience the next level begins at; -1 at the last</param>
/// <param name="HomeAtTick">the tick its recall brings it home at; 0 for none under way</param>
/// <param name="RecallTicks">how long a recall takes</param>
public sealed record HeroState(string Champ, EntityId Hero, MapPos Cell, int Life, int MaxLife, int ReturnsAtTick, int Coin, int AbilityReadyAtTick,
    int Cooldown, string[] Bag, string[] Worn, HeroStats Stats, EntityId Ward, MapPos WardCell, int WardUntilTick, bool AtShop,
    int Level, int Experience, int LevelFrom, int LevelTo, int HomeAtTick, int RecallTicks)
{
    /// <summary>
    /// How often the player's hero has died in the match.
    /// </summary>
    public int Deaths { get; init; }

    /// <summary>
    /// The heroes it has killed itself since its last death.
    /// </summary>
    public int Spree { get; init; }
}

/// <summary>
/// Something that lies on a unit until a tick, as <see cref="LaneUnitAffected"/> told of it; a root's source is not kept, so it is
/// empty.
/// </summary>
public readonly record struct UnitEffect(EntityId Unit, string Source, int UntilTick);

/// <summary>
/// An ability on its way, from its use (<see cref="AbilityUsed"/>) to its end.
/// </summary>
public readonly record struct AbilityUnderWay(EntityId Hero, int Player, string Ability, MapPos Cell, EntityId Target, int UntilTick);

/// <summary>
/// Asks for a player's side of the game (<c>c.Ask(new HeroQuery(player), state => …)</c>, or <c>c.Watch</c> while it is shown); null
/// for a player in no team.
/// </summary>
public sealed record HeroQuery(int Player) : IWorldQuery<HeroState?>
{
    public HeroState? Answer(IWorldView live) => live.View<HeroSystem>()?.StateOf(Player);
}

public sealed partial class HeroSystem
{
    /// <summary>
    /// The answer of <see cref="HeroQuery"/>.
    /// </summary>
    public HeroState? StateOf(int player)
    {
        if (PlayerOf(player) is not { } p) return null;
        var hero = HeroOf(player);
        var ward = World.Settler(p.Ward) as Ward;
        var stats = p.Champ.Length == 0 ? default : StatsOf(p);
        if (hero is not null) stats = stats with { Armour = hero.Armour, Speed = hero.SpeedPercent };
        return new(p.Champ, hero?.Id ?? EntityId.None, hero?.Cell ?? MapPos.None, hero?.Life ?? 0, stats.Life, p.ReturnsAtTick, p.Coin,
            p.AbilityReadyAtTick, p.Champ.Length == 0 ? 0 : CooldownOf(p), p.Bag.ToArray(), p.Worn.ToArray(), stats, ward?.Id ?? EntityId.None,
            ward?.Cell ?? MapPos.None, ward?.UntilTick ?? 0, hero is not null && AtShop(hero),
            p.Level, p.Experience, LevelOf(p)?.Experience ?? 0, Levels.FirstOrDefault(l => l.Level > p.Level)?.Experience ?? -1, hero?.HomeAtTick ?? 0, Numbers.RecallTicks)
            { Deaths = p.Deaths, Spree = p.Spree };
    }

    /// <summary>
    /// What lies on the units now, for a screen that comes later than the events that told of it (a loaded match's).
    /// </summary>
    public IEnumerable<UnitEffect> EffectsNow()
    {
        foreach (var b in boosts) yield return new(b.Unit, b.Source, b.UntilTick);
        foreach (var t in taunts) yield return new(t.Unit, t.Source, t.UntilTick);
        foreach (var unit in World.System<Core.Game.Settlers.SettlerSystem>().All.OfType<LaneUnit>())
            if (unit.Alive && World.Tick < unit.RootedUntilTick) yield return new(unit.Id, "", unit.RootedUntilTick);
    }

    /// <summary>
    /// The abilities on their way now.
    /// </summary>
    public IEnumerable<AbilityUnderWay> AbilitiesNow() => runs.Select(r => new AbilityUnderWay(r.Hero, r.Player, r.Ability, r.Cell, r.Target, r.UntilTick));
}
