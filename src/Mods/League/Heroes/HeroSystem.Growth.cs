using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// What makes a hero more than it was: life regained, and the experience and levels it gains from enemies that die near it.
/// </summary>
public sealed partial class HeroSystem
{
    List<LeagueLevelDef>? levels;

    /// <summary>
    /// The levels from the second on, in their order.
    /// </summary>
    public IReadOnlyList<LeagueLevelDef> Levels => levels ??=
        World.Registry!.Entries(HeroNames.LevelKind).Select(e => e.As<LeagueLevelDef>()).OrderBy(l => l.Level).ToList();

    /// <summary>
    /// The definition of the player's present level; null at the first.
    /// </summary>
    public LeagueLevelDef? LevelOf(HeroPlayer p) => Levels.LastOrDefault(l => l.Level <= p.Level);

    /// <summary>
    /// How long the player's hero is away when it dies now.
    /// </summary>
    public int ReturnTicksOf(HeroPlayer p) => Numbers.ReturnTicks + (LevelOf(p)?.ReturnTicks ?? 0);

    /// <summary>
    /// Whether the player's living hero is at its team's spawn point, where it regains life fast.
    /// </summary>
    public bool IsHome(Hero hero) => Lane.Point(LeagueNames.SpawnPoint, hero.Team) is { } spawn && HexGrid.Distance(hero.Cell, spawn) <= Numbers.HomeReach;

    // the life a hero regains and what its items do, each time their ticks are over
    void Mend(HeroPlayer p)
    {
        if (World.Tick % Math.Max(1, Numbers.HealTicks) != 0 || HeroOf(p.Player) is not { } hero) return;
        hero.Heal(StatsOf(p).Regeneration + (IsHome(hero) ? hero.MaxLife * Numbers.HomeHealing / 100 : 0));
        foreach (var (effect, piece) in EffectsOf(p)) piece.Again(new ItemWear(this, effect, hero));
    }

    // an enemy died: the other team's hero near it learns, more when it struck the last blow
    void LearnFrom(LaneUnitDied e)
    {
        foreach (var p in players)
        {
            if (p.Player == e.Player || HeroOf(p.Player) is not { } hero || HexGrid.Distance(hero.Cell, e.Cell) > Numbers.ExperienceReach) continue;
            int gained = e.Hero ? Numbers.HeroExperience : Numbers.SoldierExperience;
            if (e.By == hero.Id) gained = gained * (100 + Numbers.KillExperience) / 100;
            Learn(p, hero, gained);
        }
    }

    /// <summary>
    /// Gives the player's living hero experience, and the levels it reaches with it.
    /// </summary>
    public void Learn(HeroPlayer p, Hero hero, int experience)
    {
        if (experience <= 0) return;
        p.Experience += experience;
        World.Emit(new ExperienceGained(hero.Id, p.Player, p.Experience));
        int before = p.Level;
        foreach (var next in Levels)
        {
            if (next.Level <= p.Level || p.Experience < next.Experience) continue;
            p.Level = next.Level;
            World.Emit(new HeroLevelled(hero.Id, p.Player, p.Level));
        }
        if (p.Level != before) Equip(p);
    }
}
