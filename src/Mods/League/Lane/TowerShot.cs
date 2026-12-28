using Core.Game.Military;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// Where a tower's shot lands (<see cref="LaneSystem"/> shoots it with <c>building.ShootAt(…, "league.towerShot")</c>): a living
/// lane unit takes the damage by its own rule (<see cref="LaneUnit.Hurt"/>). The base game's end for a settler kills everything
/// that is no soldier of its own, so the lane needs this one. A shot at a cell (a miss), one whose target is gone and one at a
/// unit that is proof against the tower (<see cref="HeroSystem.TowerProof"/>) land as nothing.
/// </summary>
[SlotImplementation(LaneNames.TowerShot)]
public sealed class TowerShot : ProjectileEndKind
{
    /// <summary>
    /// The end's number in saves: any from 3 on that no other mod of the set has.
    /// </summary>
    public override int Id => 0x1ea6;

    public override bool Land(MilitarySystem military, Projectile projectile) =>
        !military.World.System<HeroSystem>().TowerProof(projectile.Target.Settler) && military.World.System<LaneSystem>().Hit(projectile.Target.Settler, projectile.Damage, projectile.Source.Building, projectile.Source.Player);
}

/// <summary>
/// Where a lane unit's shot lands (<see cref="LaneSystem.Shoot"/>): the unit or the building it was shot at takes the damage by its own rule;
/// one whose target is gone lands as nothing.
/// </summary>
[SlotImplementation(LaneNames.UnitShot)]
public sealed class UnitShot : ProjectileEndKind
{
    /// <inheritdoc cref="TowerShot.Id"/>
    public override int Id => 0x1ea7;

    public override bool Land(MilitarySystem military, Projectile projectile) =>
        military.World.System<LaneSystem>().Hit(TargetOf(projectile), projectile.Damage, projectile.Source.Settler, projectile.Source.Player);
}
