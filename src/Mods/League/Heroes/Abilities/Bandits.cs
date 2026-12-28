using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// Severin's: three bandits come out of nowhere and fight as soldiers of his team's wave do. With nobody to fight they wait for
/// him instead of walking on along the lane, and when their time is over they are gone. They stay their time also when he dies.
/// </summary>
[SlotImplementation("league.ability.bandits")]
public sealed class Bandits : IHeroAbility
{
    // with an enemy near: they fight beside him, or cover his way home
    public (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now) =>
        now.Enemies(use.Hero!, use.Def.Radius).Any() || now is { Prey: { Building: not null } at } && at.Distance(use.Hero!.Cell) <= use.Def.Radius ? (use.Run.Cell, EntityId.None) : null;

    public void Begin(in AbilityUse use)
    {
        var (lane, hero, def, world) = (use.Lane, use.Hero!, use.Def, use.World);
        var kind = world.Registry!.Get(LaneNames.SoldierKind, def.Soldier);
        var look = def.Look.Length > 0 ? world.Registry.Get(BaseKinds.Good, def.Look) : null;
        var free = HexGrid.Spiral(hero.Cell, 2).Where(c => c != hero.Cell && lane.IsWalkable(c) && !lane.IsHeld(c, hero)).ToList();
        // on from here, not from the start of the lane
        var way = lane.WayOf(hero.Team);
        int ahead = way.Count == 0 ? 0 : lane.NextWay(hero.Team, Enumerable.Range(0, way.Count).MinBy(i => HexGrid.Distance(way[i], hero.Cell)), hero.Cell);
        for (int i = 0; i < def.Count; i++)
        {
            if (lane.SpawnSoldier(hero.Team, kind, free.Count == 0 ? hero.Cell : free[i % free.Count], i, look) is not { } bandit) continue;
            bandit.Life = bandit.MaxLife = use.Powered(bandit.MaxLife);
            bandit.Damage = use.Powered(bandit.Damage);
            bandit.Way = ahead;
            use.Run.Touched.Add(bandit.Id);
            world.Emit(new LaneUnitAffected(bandit.Id, use.Run.Ability, use.Run.UntilTick));
        }
    }

    public void Running(in AbilityUse use)
    {
        if (use.Hero is not { } hero) return;
        foreach (var id in use.Run.Touched)
            if (use.Lane.UnitById(id) is WaveSoldier { Target.IsValid: false } bandit && HexGrid.Distance(bandit.Cell, hero.Cell) > use.Def.Radius)
                bandit.RootedUntilTick = Math.Max(bandit.RootedUntilTick, use.World.Tick + 2);   // over the settlers' next tick
    }

    public void End(in AbilityUse use)
    {
        foreach (var id in use.Run.Touched) use.Lane.UnitById(id)?.Remove();
    }
}
