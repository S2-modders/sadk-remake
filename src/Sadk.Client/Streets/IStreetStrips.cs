namespace Core.Game.Rendering.Streets;

/// <summary>
/// Whether a street is on the screen yet (docs/remake/renderer.md §15.1): the street layer lays a strip on the workers and shows
/// it a frame or a few after the street was added. What stands in for a street until then asks here when it can go: the street
/// placement's preview (<see cref="BuildMode.BuildPlacement.UpdateStreetPreview"/>). core.game's <see cref="StreetLayer"/> serves
/// it; without one there is nothing to wait for.
/// </summary>
public interface IStreetStrips
{
    /// <summary>
    /// Whether nothing of the street is still to come: its strip is in place, it has none (buoys, a look not drawn), or the layer
    /// does not know it. True from the frame on that shows the strip.
    /// </summary>
    bool Drawn(long street);
}
