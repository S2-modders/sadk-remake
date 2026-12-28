using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// McDoyle's: his team's soldiers around him strike harder and wear more armour for a while, and as long as it lasts each kill
/// brings him more coin.
/// </summary>
[SlotImplementation("league.ability.deal")]
public sealed class ArmsDeal : IHeroAbility
{
    public string? Refusal(in AbilityUse use) => use.Soldiers(enemy: false).Count == 0 ? "no-soldiers" : null;

    // with soldiers of his around who have somebody to fight
    public (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now) =>
        !now.Fleeing && now.Soldiers(use.Hero!, use.Def.Radius, enemy: false) >= 2 && now.Enemies(use.Hero!, use.Def.Radius).Any() ? (use.Run.Cell, EntityId.None) : null;

    public void Begin(in AbilityUse use)
    {
        var better = new Lent(Armour: use.Powered(use.Def.Armour), Damage: use.Powered(use.Def.Strike));
        foreach (var soldier in use.Soldiers(enemy: false)) use.Heroes.Lend(soldier, use.Run.Ability, better, use.Def.Ticks);
        use.Heroes.Lend(use.Hero!, use.Run.Ability, new Lent(Bounty: use.Powered(use.Def.Bounty)), use.Def.Ticks);
    }
}
