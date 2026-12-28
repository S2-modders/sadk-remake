using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// McHammer's: the enemy's soldiers around him leave whatever they fight and turn on him for a while, and as long as it lasts his
/// armour is higher.
/// </summary>
[SlotImplementation("league.ability.battle")]
public sealed class MightyBattle : IHeroAbility
{
    public string? Refusal(in AbilityUse use) => use.Soldiers(enemy: true).Count == 0 ? "no-soldiers" : null;

    // for his soldiers' sake, and while he can take it
    public (MapPos Cell, EntityId Target)? Choose(in AbilityUse use, in HeroMoment now)
    {
        const int least = 60;
        var hero = use.Hero!;
        return !now.Fleeing && hero.Life * 100 >= hero.MaxLife * least && now.Soldiers(hero, use.Def.Radius, enemy: true) >= 2 && now.Soldiers(hero, use.Def.Radius, enemy: false) >= 1
            ? (use.Run.Cell, EntityId.None) : null;
    }

    public void Begin(in AbilityUse use)
    {
        var hero = use.Hero!;
        foreach (var soldier in use.Soldiers(enemy: true)) use.Heroes.TurnOn(soldier, hero, use.Run.Ability, use.Def.Ticks);
        use.Heroes.Lend(hero, use.Run.Ability, use.Powered(use.Def.Armour), speed: 0, use.Def.Ticks);
    }
}
