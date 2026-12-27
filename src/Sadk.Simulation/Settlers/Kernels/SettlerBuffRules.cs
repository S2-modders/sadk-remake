using Core.Game.Sacrifices;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers.Kernels;

/// <summary>
/// The names of the settler buffs (<see cref="ISettlerBuff"/>): the registry and the base game's four, the soldier effects of
/// <c>CharacterSoldier::Update</c> S 006c7f80 in the order it tests them.
/// </summary>
[ModApi(Since = "0.4.1")]
public static class SettlerBuffNames
{
    /// <summary>
    /// The registry of the settler buffs.
    /// </summary>
    public const string Registry = "settlers.settlerBuff";

    /// <summary>
    /// 0: a soldier that strikes harder than its good.
    /// </summary>
    public const string SoldierDamage = "settlers.buff.soldierDamage";

    /// <summary>
    /// 1: a soldier with more armour than its good.
    /// </summary>
    public const string SoldierDefense = "settlers.buff.soldierDefense";

    /// <summary>
    /// 2: a soldier fighting from afar whose shots miss more often.
    /// </summary>
    public const string BlindSoldier = "settlers.buff.blindSoldier";

    /// <summary>
    /// 3: a soldier fighting from afar whose strike takes another time.
    /// </summary>
    public const string ArcherSpeed = "settlers.buff.archerSpeed";

    /// <summary>
    /// The base game's, by their ids.
    /// </summary>
    public static IReadOnlyList<string> Base { get; } = [SoldierDamage, SoldierDefense, BlindSoldier, ArcherSpeed];
}

/// <summary>
/// A settler buff, a kind of the settlers (docs/remake/mods.md §14.6): a test of a settler that the presentation shows on its
/// figure while it holds, by the buff's look in <c>visuals/buffs.xml</c> (an effect, the bone it stands on). The simulation
/// tests every settler whose render inputs it compares after a tick (<see cref="SettlerRenderInputs.Buffs"/>). The base
/// game's four are the original's soldier effects (<see cref="SettlerBuffNames"/>, ids 0..3); a mod adds one under a name of
/// its own with an id of 4 or more, and its look:
/// <code><![CDATA[
/// [SlotImplementation("mymod.frozen")]
/// public sealed class Frozen : ISettlerBuff
/// {
///     public int Id => 100;
///     public bool Holds(Settler settler, in OwnerModifiers modifiers) => modifiers.Effective(modifiers.Kinds.Named("mymod.frost")!) > 1f;
/// }
/// // patches/buffs.xml: <Patch file="visuals/buffs.xml"> adds <Look buff="mymod.frozen" effect="MyFrost" bone="Bip01 Head"/>
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4.1")]
[Slot(SettlerBuffNames.Registry, Pieces = true)]
public interface ISettlerBuff : IBuffKind
{
    /// <summary>
    /// Whether the settler has the buff. A pure function of the settler's state and its owner's modifiers: no state written, no
    /// random draw. It is asked again when either changes; a test of a state of the mod's own marks the settler where
    /// that is written (<see cref="SettlerSystem.MarkRenderInputs"/>).
    /// </summary>
    bool Holds(Settler settler, in OwnerModifiers modifiers);
}

/// <summary>
/// 0, <c>SoldierDamage</c>: the good's hit damage is below the soldier's (<c>GetSoldierHitDamage</c> S 00663610,
/// <see cref="Military.StrikeRules.HitDamageOf(Soldier)"/>).
/// </summary>
[ModApi(Since = "0.4.1"), SlotImplementation(SettlerBuffNames.SoldierDamage)]
public sealed class CoreGameSoldierDamageBuff : ISettlerBuff
{
    /// <inheritdoc/>
    public int Id => 0;

    /// <inheritdoc/>
    public bool Holds(Settler settler, in OwnerModifiers modifiers) =>
        settler is Soldier { SoldierGood: { } good, Military: { } military } s && good.HitDamage < military.StrikeRules.HitDamageOf(s);
}

/// <summary>
/// 1, <c>SoldierDefense</c>: the good's armour is below the soldier's (<c>GetArmorForProperty</c> S 00663370,
/// <see cref="Military.StrikeRules.ArmorOf"/>).
/// </summary>
[ModApi(Since = "0.4.1"), SlotImplementation(SettlerBuffNames.SoldierDefense)]
public sealed class CoreGameSoldierDefenseBuff : ISettlerBuff
{
    /// <inheritdoc/>
    public int Id => 1;

    /// <inheritdoc/>
    public bool Holds(Settler settler, in OwnerModifiers modifiers) =>
        settler is Soldier { SoldierGood: { } good, Military: { } military } s && good.Armor < military.StrikeRules.ArmorOf(s);
}

/// <summary>
/// 2, <c>BlindSoldier</c>: a soldier fighting from afar whose hit threshold the owner's modifier raises by a point or more
/// (<c>AdjustRangedHitChance(player, 0)</c> S 006633d0: <c>0 − trunc(effective[6] × 100) + 100</c>, tested <c>&gt;= 1</c>).
/// </summary>
[ModApi(Since = "0.4.1"), SlotImplementation(SettlerBuffNames.BlindSoldier)]
public sealed class CoreGameBlindSoldierBuff : ISettlerBuff
{
    /// <inheritdoc/>
    public int Id => 2;

    /// <inheritdoc/>
    public bool Holds(Settler settler, in OwnerModifiers modifiers) =>
        settler is Soldier { IsRanged: true } && 100 - (int)(modifiers.Effective(modifiers.Kinds.ArcherHitChance) * 100.0) >= 1;
}

/// <summary>
/// 3, <c>ArcherSpeed</c>: a soldier fighting from afar whose strike does not take its good's attack time
/// (<c>GetAttackTime</c> S 006633b0: <c>trunc(attackTime × effective[5])</c> for the bow).
/// </summary>
[ModApi(Since = "0.4.1"), SlotImplementation(SettlerBuffNames.ArcherSpeed)]
public sealed class CoreGameArcherSpeedBuff : ISettlerBuff
{
    /// <inheritdoc/>
    public int Id => 3;

    /// <inheritdoc/>
    public bool Holds(Settler settler, in OwnerModifiers modifiers) =>
        settler is Soldier { IsRanged: true, SoldierGood: { } good }
        && (int)(good.AttackTime * (double)modifiers.Effective(modifiers.Kinds.ArcherAttackSpeed)) != good.AttackTime;
}
