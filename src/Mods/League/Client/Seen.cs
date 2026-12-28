using Core.Game.Rendering.Buildings;
using Godot;
using Sadk.Engine.Simulation;

namespace League.Client;

/// <summary>
/// What the player sees of the lane's buildings.
/// </summary>
static class Seen
{
    /// <summary>
    /// The box of a building that is seen now; null for one under the fog, whose place nothing on the screen may give away.
    /// </summary>
    public static Aabb? Bounds(IBuildingPlaces? buildings, EntityId building) =>
        buildings?.Node(building.Value) is { Visible: true } ? buildings.WorldBounds(building.Value) : null;
}
