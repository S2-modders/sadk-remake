using Core.Game;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// What a hero attacks, one of <paramref name="Unit"/> and <paramref name="Building"/>, and where it is.
/// </summary>
public readonly record struct HeroTarget(LaneUnit? Unit, Building? Building, MapPos Cell)
{
    public EntityId Id => Unit?.Id ?? Building!.Id;

    /// <summary>
    /// How far a cell is from it: from a unit's cell, from the nearest cell of a building's site.
    /// </summary>
    public int Distance(MapPos from) => Building is { } b ? b.FootprintCells.Min(c => HexGrid.Distance(from, c)) : HexGrid.Distance(from, Cell);

    /// <summary>
    /// The same as the lane's soldiers aim at it.
    /// </summary>
    public LaneAim Aim => Unit is { } unit ? new(unit) : new(Building!);
}

/// <summary>
/// A hero's basic attack landed or its shot left (<see cref="Hero.Windup"/> after it began, <see cref="BlowBegins"/>): its damage is
/// dealt with the lane's blows and shots, a tick or a flight later (<see cref="LaneUnitLifeChanged"/>, <see cref="LaneBuildingHit"/>).
/// </summary>
public sealed record HeroStruck(EntityId Hero, EntityId Target, MapPos Cell) : SimEvent;

/// <summary>
/// The basic attack.
/// </summary>
public sealed partial class HeroSystem
{
    /// <summary>
    /// What the hero may attack under the id: a living unit, the tower or the headquarters of the enemy's; null for anything
    /// else.
    /// </summary>
    public HeroTarget? TargetOf(Hero hero, EntityId id)
    {
        if (Lane.UnitById(id) is { } unit) return unit.Team == hero.Team ? null : new(unit, null, unit.Cell);
        return Lane.IsLaneBuilding(id) && Lane.TeamOfBuilding(id) != hero.Team && World.Building(id) is { } b ? new(null, b, b.Cell) : null;
    }

    /// <summary>
    /// A basic attack at the moment it lands: a blow at close quarters, a shot from afar, both dealt by the lane; and what the worn
    /// items do to the struck unit.
    /// </summary>
    internal void Strike(Hero hero, in HeroTarget target)
    {
        World.Emit(new HeroStruck(hero.Id, target.Id, target.Cell));
        int damage = StrikeDamage(hero);
        if (hero.Range > 1) Lane.Shoot(hero, target.Id, damage, World.Registry!.TryGet(LeagueNames.ChampKind, hero.Champ, out var champ) && champ.Definition is LeagueChampDef c ? c.Projectile : Sadk.Engine.Content.ProjectileType.Arrow);
        else Lane.Strike(hero, target.Id, damage, hero.Range);
        if (target.Unit is null) return;
        foreach (var (effect, piece) in EffectsOf(PlayerOf(hero.Owner)!)) piece.Struck(new ItemHit(this, effect, hero, target.Unit, damage));
    }
}
