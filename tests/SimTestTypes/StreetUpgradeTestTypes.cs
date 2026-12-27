using Core.Game.Net;
using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// net.streetUpgrade layers for StreetNetTests.

/// <summary>
/// The test mod's land street upgrades to a causeway.
/// </summary>
[SlotImplementation(StreetKindNames.Land)]
public sealed class LandToCauseway : StreetKindPiece
{
    public override int Id => (int)StreetType.Land;
    public override string UpgradesTo => CausewayStreet.Name;
}

[SlotImplementation]
public sealed class UpgradeLandAtOnce : CoreGameStreetUpgrade
{
    public override bool Upgrades(in StreetUpgradeQuery q) => q.Type == StreetType.Land;
}

/// <summary>
/// <c>net.streetUpgrade</c> over the base game's: both answers asked of the rule below and counted (a test's view).
/// </summary>
[SlotImplementation]
public sealed class CountedStreetUpgrade(IStreetUpgradeRule below) : StreetUpgradeLayer(below)
{
    public int UpgradeAsks, OrderAsks;

    public override bool Upgrades(in StreetUpgradeQuery q)
    {
        UpgradeAsks++;
        return base.Upgrades(q);
    }

    public override StreetOrder Order(in StreetUpgradeQuery q)
    {
        OrderAsks++;
        return base.Order(q);
    }
}
