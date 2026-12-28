using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// The Miner's: a charge under the enemy's tower, or under the headquarters once the tower fell, which he has to stand beside. It
/// goes off when its fuse has burnt down, wherever he is then.
/// </summary>
[SlotImplementation("league.ability.undermine")]
public sealed class Undermine : IAimedAbility
{
    public void Aim(in AbilityUse use)
    {
        var building = Beside(use);
        use.Run.Target = building?.Id ?? EntityId.None;
        if (building is not null) use.Run.Cell = building.Cell;
    }

    public string? Refusal(in AbilityUse use) => use.Run.Target.IsValid ? null : "no-building";

    // wherever he stands beside the building; it is what he goes there for
    public (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now) => use.Run.Target.IsValid ? (use.Run.Cell, use.Run.Target) : null;

    public void Begin(in AbilityUse use) { }

    public void End(in AbilityUse use) => use.Lane.HurtBuildingByAbility(use.Run.Target, use.Powered(use.Def.Damage), use.Run.Hero, use.Run.Player);

    // the building of the enemy's that can be hurt now, within the radius of the hero
    static Building? Beside(in AbilityUse use)
    {
        int enemy = LaneSystem.EnemyOf(use.Run.Player);
        return (use.Lane.Tower(enemy) ?? use.Lane.Headquarters(enemy)) is { } b && new HeroTarget(null, b, b.Cell).Distance(use.Hero!.Cell) <= use.Def.Radius ? b : null;
    }
}
