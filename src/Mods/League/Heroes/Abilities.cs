using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// An ability in use: the system, the run (who, where, until when), its numbers. Every step of it runs in the heroes' tick or in
/// the player's command, never in a settler's, so it may hurt and kill at once.
/// </summary>
public readonly record struct AbilityUse(HeroSystem Heroes, AbilityRun Run, LeagueAbilityDef Def)
{
    public World World => Heroes.World;

    public LaneSystem Lane => World.System<LaneSystem>();

    /// <summary>
    /// The hero that used it; null once it is dead.
    /// </summary>
    public Hero? Hero => Heroes.HeroById(Run.Hero);

    /// <summary>
    /// A number raised by the hero's power.
    /// </summary>
    public int Powered(int value) => value * Run.Power / 100;

    /// <summary>
    /// The living units of the user's own team, or of the enemy's, within the distance of the cell.
    /// </summary>
    public IEnumerable<LaneUnit> Units(MapPos cell, int radius, bool enemy)
    {
        int player = Run.Player;
        return Lane.UnitsNear(cell, radius).Where(u => u.Team == player != enemy).ToList();
    }

    /// <summary>
    /// The one enemy unit a strike at the cell hits: a hero before a soldier, then the nearest to the cell, then the lowest id; null
    /// when nobody is there.
    /// </summary>
    public LaneUnit? Foremost(MapPos cell, int radius) =>
        Units(cell, radius, enemy: true).OrderBy(u => u.IsHero ? 0 : 1).ThenBy(u => HexGrid.Distance(u.Cell, cell)).ThenBy(u => u.Id.Value).FirstOrDefault();
}

/// <summary>
/// What a computer player's hero sees when it asks its ability whether to use it now (<see cref="IHeroAbility.Choose"/>).
/// </summary>
/// <param name="Prey">what it attacks; null for nothing</param>
/// <param name="Rival">the enemy's hero, when it is in sight</param>
/// <param name="Fleeing">it is on its way out of the fight</param>
/// <param name="Around">every living unit of both teams in its sight but the wards, by their ids</param>
public readonly record struct HeroMoment(HeroTarget? Prey, Hero? Rival, bool Fleeing, IReadOnlyList<LaneUnit> Around)
{
    /// <summary>
    /// The enemy's units within the distance of the hero.
    /// </summary>
    public IEnumerable<LaneUnit> Enemies(Hero hero, int radius) => Around.Where(u => u.Team != hero.Team && HexGrid.Distance(u.Cell, hero.Cell) <= radius);

    /// <summary>
    /// How many soldiers of the hero's team, or of the enemy's, are within the distance of it.
    /// </summary>
    public int Soldiers(Hero hero, int radius, bool enemy) =>
        Around.Count(u => !u.IsHero && u.Team == hero.Team != enemy && HexGrid.Distance(u.Cell, hero.Cell) <= radius);
}

/// <summary>
/// A champ's ability, a named piece: a <see cref="LeagueAbilityDef"/> names it and holds its numbers. One object serves every
/// match, so what an ability remembers is in its <see cref="AbilityRun"/>, which is saved. A new ability is a class and an entry:
/// <code><![CDATA[
/// [SlotImplementation("league.ability.mend")]
/// public sealed class Mend : IHeroAbility
/// {
///     public void Begin(in AbilityUse use)
///     {
///         foreach (var unit in use.Units(use.Hero!.Cell, use.Def.Radius, enemy: false)) unit.Heal(use.Powered(use.Def.Damage));
///     }
/// }
/// ]]></code>
/// What a computer player's hero makes of it is the ability's own judgement too (<see cref="Choose"/>).
/// </summary>
[Slot(HeroNames.Abilities, Pieces = true)]
public interface IHeroAbility
{
    /// <summary>
    /// Why it cannot be used so now (a short code), or null; the hero lives, the cooldown is over and the cell is in range.
    /// </summary>
    string? Refusal(in AbilityUse use) => null;

    /// <summary>
    /// Where a computer player's hero uses it at this moment (a cell, and a unit or building or none), or null when it would do
    /// nothing worth it: the hero keeps it then. The cooldown is over; range and <see cref="Refusal"/> are looked at afterwards.
    /// Without an answer of its own: on what the hero attacks. It may not draw dice.
    /// </summary>
    (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now) => now is { Fleeing: false, Prey: { } prey } ? (prey.Cell, prey.Id) : null;

    /// <summary>
    /// The moment it is used; the hero lives.
    /// </summary>
    void Begin(in AbilityUse use);

    /// <summary>
    /// Every tick after that until its <see cref="LeagueAbilityDef.Ticks"/> are over, also when the hero has died.
    /// </summary>
    void Running(in AbilityUse use) { }

    /// <summary>
    /// Its ticks are over.
    /// </summary>
    void End(in AbilityUse use) { }
}

/// <summary>
/// Garibald's: armour and speed for his team's soldiers around him.
/// </summary>
[SlotImplementation("league.ability.rally")]
public sealed class Rally : IHeroAbility
{
    // with soldiers of his to rally and somebody for them to fight
    public (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now) =>
        !now.Fleeing && now.Soldiers(use.Hero!, use.Def.Radius, enemy: false) >= 2 && now.Enemies(use.Hero!, use.Def.Radius).Any() ? (use.Run.Cell, EntityId.None) : null;

    public void Begin(in AbilityUse use)
    {
        foreach (var unit in use.Units(use.Hero!.Cell, use.Def.Radius, enemy: false))
            if (unit is not (Hero or Ward))
                use.Heroes.Lend(unit, use.Run.Ability, use.Powered(use.Def.Armour), use.Powered(use.Def.Speed), use.Def.Ticks);
    }
}

/// <summary>
/// Olympus': a strike on a far cell a moment after it was called, which hurts one enemy unit there (a hero before a soldier, then the
/// nearest to the cell) and singes the others beside it (<see cref="LeagueAbilityDef.Singe"/>), so it never kills a whole wave; and a
/// tower or headquarters on whose site it falls. It falls also when he has died meanwhile.
/// </summary>
[SlotImplementation("league.ability.thunderbolt")]
public sealed class Thunderbolt : IHeroAbility
{
    // the enemy's hero when it stands still long enough to be hit; the enemy's building; the thick of the enemy's soldiers
    public (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now)
    {
        if (now.Fleeing) return null;
        var (hero, def, lane) = (use.Hero!, use.Def, use.Lane);
        if (now.Rival is { } rival && HexGrid.Distance(rival.Cell, hero.Cell) <= def.Range && (rival.State != Hero.Walking || use.World.Tick + def.Ticks < rival.RootedUntilTick)) return (rival.Cell, rival.Id);
        if ((lane.Tower(1 - hero.Team) ?? lane.Headquarters(1 - hero.Team)) is { } building && HexGrid.Distance(building.Cell, hero.Cell) <= def.Range) return (building.Cell, EntityId.None);
        MapPos? thick = null;
        int most = 1;
        foreach (var at in now.Enemies(hero, def.Range))
        {
            int there = now.Around.Count(u => u.Team != hero.Team && HexGrid.Distance(u.Cell, at.Cell) <= def.Radius);
            if (there > most) (thick, most) = (at.Cell, there);
        }
        return thick is { } cell ? (cell, EntityId.None) : null;
    }

    public void Begin(in AbilityUse use) { }

    public void End(in AbilityUse use)
    {
        int damage = use.Powered(use.Def.Damage), enemy = 1 - use.Run.Player;
        var struck = use.Foremost(use.Run.Cell, use.Def.Radius);
        foreach (var unit in use.Units(use.Run.Cell, use.Def.Radius, enemy: true))
            unit.Hurt(unit == struck ? damage : damage * use.Def.Singe / 100, use.Run.Hero, use.Run.Player);
        foreach (var building in new[] { use.Lane.Tower(enemy), use.Lane.Headquarters(enemy) })
            if (building is not null && new HeroTarget(null, building, building.Cell).Distance(use.Run.Cell) <= use.Def.Radius)
                use.Lane.HurtBuildingByAbility(building.Id, damage, use.Run.Hero, use.Run.Player);
    }
}

/// <summary>
/// Moppet's: for a while she runs faster and the enemy's soldiers and tower do not see her, and every enemy unit she comes past
/// is rooted for a moment, each once.
/// </summary>
[SlotImplementation("league.ability.run")]
public sealed class RunForIt : IHeroAbility
{
    // out of a lost fight; at an enemy's hero she can end, whom it roots; through the thick of the enemy's soldiers when her own are there
    // to make use of it
    public (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now)
    {
        const int near = 5;
        var hero = use.Hero!;
        bool worth = now.Fleeing ? now.Enemies(hero, near).Any()
            : now is { Prey.Unit: Hero rival } ? HexGrid.Distance(rival.Cell, hero.Cell) is > 1 and <= near
            : now.Soldiers(hero, 2, enemy: true) >= 3 && now.Soldiers(hero, near, enemy: false) >= 2;
        return worth ? (use.Run.Cell, EntityId.None) : null;
    }

    public void Begin(in AbilityUse use)
    {
        var hero = use.Hero!;
        hero.UnseenUntilTick = use.Run.UntilTick;
        use.Heroes.Lend(hero, use.Run.Ability, armour: 0, use.Def.Speed, use.Def.Ticks);
        Running(use);
    }

    public void Running(in AbilityUse use)
    {
        if (use.Hero is not { } hero) return;
        foreach (var unit in use.Units(hero.Cell, use.Def.Radius, enemy: true))
        {
            if (unit is Ward || use.Run.Touched.Contains(unit.Id)) continue;
            use.Run.Touched.Add(unit.Id);
            use.Heroes.Root(unit, use.Run.Ability, use.Powered(use.Def.Root));
        }
    }
}
