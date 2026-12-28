using Core.Game.Rendering.FogOfWar;
using Sadk.Engine.Simulation;

namespace League.Client.Depth;

/// <summary>
/// The local player's standing ward and how far it sees: the match's part writes it from the match's events, <see cref="WardSight"/>
/// reads it.
/// </summary>
public sealed class WardLight
{
    EntityId ward = EntityId.None;
    MapPos cell = MapPos.None;
    int sight;

    /// <summary>
    /// A ward of the local player's was put down or went away.
    /// </summary>
    public void Change(WardChanged change, int radius)
    {
        if (change.Placed) (ward, cell, sight) = (change.Ward, change.Cell, radius);
        else if (change.Ward == ward) ward = EntityId.None;
    }

    /// <summary>
    /// The match is over: no ward stands.
    /// </summary>
    public void Clear() => ward = EntityId.None;

    /// <summary>
    /// Whether the ward sees the cell now.
    /// </summary>
    public bool Lights(int x, int y) => ward.IsValid && HexGrid.Distance(new MapPos(x, y), cell) <= sight;
}

/// <summary>
/// What the local player is shown explored (the map's <see cref="IExplorationSource"/>): what he has explored, and while his ward
/// stands the cells around it. The simulation's exploration only grows, so a ward explores nothing there: what only it showed is
/// under the fog again when it is gone. The simulation asks for the cells to be looked at again (<c>HeroSystem.Ward.cs</c>).
/// </summary>
public sealed class WardSight(IExplorationSource? below, WardLight light) : IExplorationSource
{
    public bool IsExplored(int x, int y) => (below?.IsExplored(x, y) ?? true) || light.Lights(x, y);

    public bool Follows(int player) => below?.Follows(player) ?? false;
}
