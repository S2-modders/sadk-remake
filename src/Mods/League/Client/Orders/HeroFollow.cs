using Core.Game.Rendering;
using Sadk.Engine.Simulation;

namespace League.Client.Orders;

/// <summary>
/// The player's choice to have the camera on his own hero (the match camera does it, <see cref="IMatchCamera.Follow"/>): kept while the
/// hero is dead and taken up again with the next one, given up when the player moves the view himself.
/// </summary>
public sealed class HeroFollow(MatchContext c)
{
    // the hero the camera was last put on
    EntityId followed = EntityId.None;
    bool centre;

    IMatchCamera? Camera => c.Services.Get<IMatchCamera>();

    /// <summary>
    /// The camera follows the hero.
    /// </summary>
    public bool On { get; private set; }

    /// <summary>
    /// Follows from now on, or no longer.
    /// </summary>
    public void Toggle()
    {
        On = !On;
        followed = EntityId.None;
        if (!On) Camera?.StopFollowing();
    }

    /// <summary>
    /// Brings the hero into the middle of the picture, once; one that is not on the map yet, when it appears.
    /// </summary>
    public void Centre() => centre = true;

    /// <summary>
    /// Every frame: the own hero and its cell, none while it is dead.
    /// </summary>
    internal void Step(EntityId own, MapPos? cell)
    {
        if (Camera is not { } camera) return;
        // the player moved the view, or something else did
        if (On && followed.IsValid && camera.Following != followed) (On, followed) = (false, EntityId.None);
        if (!own.IsValid) return;
        if (centre && cell is { } at)
        {
            centre = false;
            // one it is on already is in the middle
            if (camera.Following != own) camera.FocusOn(at);
        }
        if (On && followed != own && camera.Follow(own)) followed = own;
    }
}
