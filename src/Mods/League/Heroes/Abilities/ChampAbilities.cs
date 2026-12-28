using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// An ability that chooses for itself what it is used on: the player points at a cell or a unit, the computer's hero at its nearest
/// enemy, and the ability takes what it works on from there (the building beside the hero, the enemy nearest to the cell).
/// </summary>
public interface IAimedAbility : IHeroAbility
{
    /// <summary>
    /// Sets <see cref="AbilityRun.Cell"/> and <see cref="AbilityRun.Target"/> of a use that is only asked about or about to begin,
    /// before its range and <see cref="IHeroAbility.Refusal"/> are looked at; it changes nothing else.
    /// </summary>
    void Aim(in AbilityUse use);
}

// the numbers of the later champs' abilities
public sealed partial class LeagueAbilityDef
{
    int heal, strike, bounty, count, near, singe;
    string soldier = "", look = "";

    /// <summary>The life it gives back.</summary>
    public int Heal { get => heal; set => Set(ref heal, value); }

    /// <summary>How much harder a strike is, in percent: the hero's next one, or the soldiers' as long as it lasts.</summary>
    public int Strike { get => strike; set => Set(ref strike, value); }

    /// <summary>Of its damage the share in percent that those beside the one it strikes take.</summary>
    public int Singe { get => singe; set => Set(ref singe, value); }

    /// <summary>How much more coin a kill brings the player as long as it lasts, in percent.</summary>
    public int Bounty { get => bounty; set => Set(ref bounty, value); }

    /// <summary>How many it calls.</summary>
    public int Count { get => count; set => Set(ref count, value); }

    /// <summary>How near the enemy's tower has to be for its use.</summary>
    public int Near { get => near; set => Set(ref near, value); }

    /// <summary>Whom it calls: the key of a <see cref="LeagueSoldierDef"/> (one no wave has: <c>PerWave="0"</c>).</summary>
    public string Soldier { get => soldier; set => Set(ref soldier, value); }

    /// <summary>What those are drawn as: the key of a settler good, which the screen gives a figure; empty for the tribe's soldier.</summary>
    public string Look { get => look; set => Set(ref look, value); }
}

/// <summary>
/// What the abilities have in common.
/// </summary>
static class AbilityUses
{
    /// <summary>
    /// A wave's soldier or another unit that is neither a hero nor the ward.
    /// </summary>
    public static bool IsSoldier(this LaneUnit unit) => unit is not (Hero or Ward);

    /// <summary>
    /// The soldiers of the user's team or the enemy's within the ability's radius of the hero.
    /// </summary>
    public static List<LaneUnit> Soldiers(this in AbilityUse use, bool enemy) =>
        use.Hero is { } hero ? use.Units(hero.Cell, use.Def.Radius, enemy).Where(IsSoldier).ToList() : [];
}

/// <summary>
/// The later abilities' part of the mod's entry: the check of what their definitions name.
/// </summary>
public sealed class LeagueChamps : IMod, ILoadCheck
{
    public void OnLoad(ModContext ctx) => ctx.AddLoadCheck(this);

    public void Check(LoadCheckContext ctx)
    {
        foreach (var e in ctx.Registry.Entries(HeroNames.AbilityKind))
        {
            var ability = e.As<LeagueAbilityDef>();
            Need(e, LaneNames.SoldierKind, ability.Soldier);
            Need(e, BaseKinds.Good, ability.Look);
        }

        void Need(RegistryEntry of, string kind, string key)
        {
            if (key.Length > 0 && !ctx.Registry.TryGet(kind, key, out _)) ctx.Problems.Error(of.Owner, $"{of.Kind.Name} '{of.Key}': no {kind} '{key}'");
        }
    }
}
