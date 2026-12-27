using Core.Game.Sacrifices;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The names of the ship buffs (<see cref="IShipBuff"/>): the registry and the base game's two, the speed flags of
/// <c>S2CG::Ship::Update</c> S 006a54c0.
/// </summary>
[ModApi(Since = "0.4.1")]
public static class ShipBuffNames
{
    /// <summary>
    /// The registry of the ship buffs.
    /// </summary>
    public const string Registry = "navy.shipBuff";

    /// <summary>
    /// 0: a ship faster than its type (<c>S2CG::Ship +0xfc</c>).
    /// </summary>
    public const string SpeedUp = "navy.buff.speedUp";

    /// <summary>
    /// 1: a ship slower than its type (<c>+0xfd</c>).
    /// </summary>
    public const string SpeedDown = "navy.buff.speedDown";

    /// <summary>
    /// The base game's, by their ids.
    /// </summary>
    public static IReadOnlyList<string> Base { get; } = [SpeedUp, SpeedDown];
}

/// <summary>
/// A ship buff, a kind of the navy (docs/remake/mods.md §14.6): a test of a ship that the presentation shows on it while it
/// holds, by the buff's look in <c>visuals/buffs.xml</c>. The simulation tests every ship whose render inputs it compares after
/// a tick (<see cref="ShipRenderInputs.Buffs"/>). The base game's two are the original's (<see cref="ShipBuffNames"/>, ids 0
/// and 1); a mod adds one as a settler buff (<see cref="Settlers.Kernels.ISettlerBuff"/>), with an id of 2 or more.
/// </summary>
[ModApi(Since = "0.4.1")]
[Slot(ShipBuffNames.Registry, Pieces = true)]
public interface IShipBuff : IBuffKind
{
    /// <summary>
    /// Whether the ship has the buff. A pure function of the ship's state and its owner's modifiers: no state written, no
    /// random draw. It is asked again when either changes; a test of a state of the mod's own marks the ship where that is
    /// written (<see cref="NavySystem.MarkRenderInputs"/>).
    /// </summary>
    bool Holds(Ship ship, in OwnerModifiers modifiers);
}

/// <summary>
/// 0, <c>ShipSpeedUp</c>: the configured speed of the ship's type is below its speed (<c>GetShipSpeed</c> S 006632d0).
/// <para>
/// <c>Ship::Update</c> tests it only while the ship is under way and keeps the answer at rest; its effect emits only under way
/// (<c>UpdateFxEmitter</c> S 006a4a20), so the answer at rest does not show.
/// </para>
/// </summary>
[ModApi(Since = "0.4.1"), SlotImplementation(ShipBuffNames.SpeedUp)]
public sealed class CoreGameShipSpeedUpBuff : IShipBuff
{
    /// <inheritdoc/>
    public int Id => 0;

    /// <inheritdoc/>
    public bool Holds(Ship ship, in OwnerModifiers modifiers)
    {
        float speed = ShipNavigation.ConfiguredSpeed(ship);
        return speed < speed * modifiers.Effective(modifiers.Kinds.ShipSpeed);
    }
}

/// <summary>
/// 1, <c>ShipSpeedDown</c>: the configured speed is above the ship's (<see cref="CoreGameShipSpeedUpBuff"/>).
/// </summary>
[ModApi(Since = "0.4.1"), SlotImplementation(ShipBuffNames.SpeedDown)]
public sealed class CoreGameShipSpeedDownBuff : IShipBuff
{
    /// <inheritdoc/>
    public int Id => 1;

    /// <inheritdoc/>
    public bool Holds(Ship ship, in OwnerModifiers modifiers)
    {
        float speed = ShipNavigation.ConfiguredSpeed(ship);
        return speed > speed * modifiers.Effective(modifiers.Kinds.ShipSpeed);
    }
}
