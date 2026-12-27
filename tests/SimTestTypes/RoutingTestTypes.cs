using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's <c>net.routing</c> layer that forwards every question (RoutingTests): a match with it must tick as one without.
/// </summary>
[SlotImplementation]
public sealed class ForwardingRouting(IRoutingRule below) : RoutingLayer(below);

/// <summary>
/// A mod's <c>net.routing</c> layer: on the walking net every street costs 1, so a settler's street walk takes the route
/// with the fewest streets (RoutingTests).
/// </summary>
[SlotImplementation]
public sealed class HopCountRouting(IRoutingRule below) : RoutingLayer(below)
{
    public override int LinkCost(in LinkCostQuery q) => q.NetKind == 1 && !q.Preferred ? 1 : base.LinkCost(q);
}

/// <summary>
/// A mod's <c>net.routing</c> layer that closes the streets of a length of 8 (four cells) and more to both nets, and opens the shorter ones to
/// goods although no carrier walks them (RoutingTests).
/// </summary>
[SlotImplementation]
public sealed class ShortStreetsOnly(IRoutingRule below) : RoutingLayer(below)
{
    /// <summary>
    /// Every street open whatever its length: what the layer goes by changes in play.
    /// </summary>
    public static bool AllOpen { get; set; }

    public override bool Usable(in LinkUsableQuery q) => AllOpen || q.Street.Length < 8;
}
