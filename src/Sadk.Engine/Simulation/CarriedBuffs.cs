namespace Sadk.Engine.Simulation;

/// <summary>
/// The buffs a settler or a ship has now: per buff, by its place among the match's buffs of the kind (core.game's
/// <c>settlers.settlerBuff</c> and <c>navy.shipBuff</c>, resolved as <c>BuffSet</c>), whether it holds. The simulation tests
/// them after a tick and hands them over with the entity's render inputs (<see cref="SettlerRenderInputs.Buffs"/>,
/// <see cref="ShipRenderInputs.Buffs"/>); how one shows is the presentation's (core.game's <c>visuals/buffs.xml</c>). The
/// default value has none.
/// </summary>
/// <param name="Holds">bit <c>1 &lt;&lt; place</c>: the buff holds</param>
[ModApi(Since = "0.4.1")]
public readonly record struct CarriedBuffs(ulong Holds)
{
    /// <summary>
    /// The most buffs of one kind a mod set may have: they travel as the bits of one <see cref="ulong"/>, compared per entity
    /// without an allocation [decision: closed — a fixed bit set keeps the drawing inputs a value].
    /// </summary>
    public const int MaxBuffs = 64;

    /// <summary>
    /// Whether the buff at <paramref name="place"/> holds.
    /// </summary>
    public bool this[int place] => (uint)place < MaxBuffs && (Holds >> place & 1) != 0;
}
