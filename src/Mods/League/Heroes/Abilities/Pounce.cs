using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// Sakhmet's: a leap to an enemy unit, the one pointed at or the nearest to the cell; she lands beside it and attacks it, and her
/// first hit after the leap counts double. A rooted Sakhmet does not leap.
/// </summary>
[SlotImplementation("league.ability.pounce")]
public sealed class Pounce : IAimedAbility
{
    public void Aim(in AbilityUse use)
    {
        var (run, cell) = (use.Run, use.Run.Cell);
        var prey = use.Lane.UnitById(run.Target) is { } on && on.Team != run.Player && on is not Ward ? on
            : use.Units(cell, use.Def.Radius, enemy: true).Where(u => u is not Ward).OrderBy(u => HexGrid.Distance(u.Cell, cell)).ThenBy(u => u.Id.Value).FirstOrDefault();
        run.Target = prey?.Id ?? EntityId.None;
        if (prey is not null) run.Cell = prey.Cell;
    }

    public string? Refusal(in AbilityUse use) =>
        !use.Run.Target.IsValid ? "no-target" : use.World.Tick < use.Hero!.RootedUntilTick ? "rooted" : Landing(use) is null ? "blocked" : null;

    // on whom she attacks when it brings her nearer or the double blow ends it; not on a building
    public (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now)
    {
        if (now.Fleeing || now.Prey is not { Unit: { } prey }) return null;
        var hero = use.Hero!;
        int doubled = LaneUnit.AfterArmour(hero.Damage * (100 + use.Powered(use.Def.Strike)) / 100, prey.Armour), blow = LaneUnit.AfterArmour(hero.Damage, prey.Armour);
        return prey.IsHero || HexGrid.Distance(prey.Cell, hero.Cell) > 2 || prey.Life > blow && prey.Life <= doubled ? (prey.Cell, prey.Id) : null;
    }

    public void Begin(in AbilityUse use)
    {
        var hero = use.Hero!;
        if (Landing(use) is { } place && place != hero.FinePos) hero.PutAtPlace(place);
        use.Heroes.Lend(hero, use.Run.Ability, new Lent(Strike: use.Powered(use.Def.Strike)), use.Def.Ticks);
        use.Heroes.Attack(use.Run.Player, use.Run.Target);
    }

    // the place at close quarters to the prey nearest to her that nobody takes; her own when she reaches it already
    static FinePos? Landing(in AbilityUse use)
    {
        const int close = 1;
        if (use.Lane.UnitById(use.Run.Target) is not { } prey) return null;
        var (aim, at) = (new LaneAim(prey), use.Hero!.FinePos);
        return aim.FineDistance(at) <= aim.Reach(close) ? at : use.Lane.PlaceToFight(aim, at, close, use.Lane.TakenPlaces(use.Hero));
    }
}
