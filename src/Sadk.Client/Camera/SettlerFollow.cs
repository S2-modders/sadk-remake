using Core.Game.Rendering.Characters;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Camera;

/// <summary>
/// The match camera kept on a settler from frame to frame (<see cref="IMatchCamera.Follow"/>; the remake's own). The camera's frame comes
/// before the figures', so it sets its focus by where the figure was drawn a frame ago, and once the figures are placed moves the picture by
/// what the figure moved since and by what the camera's own easing left over (the original's standard view follows its focus only by steps,
/// <c>UpdateStandardView</c> S 00785c10): the settler stands still in the picture instead of trembling. The camera's own state takes the
/// same way, so that it always holds what is shown and letting go moves nothing. A settler set down elsewhere at once (a leap) is glided
/// after. Everything else of the camera (its
/// zoom, its turns, its modes) goes on as the player uses it; the screen's borders do not scroll while it follows, since a player who
/// sends his figure ahead is at the border all the time. Any move of the focus by somebody else lets go of the settler: a scroll with
/// the keys or the middle button, a click on the minimap, a jump to a message.
/// </summary>
/// <param name="rules">the camera's state</param>
/// <param name="place">where a settler stands in the picture now, or would stand out of it; null for one that is not there</param>
/// <param name="jump">puts the camera on a point at once</param>
/// <param name="shift">moves the frame's picture by a way in the world</param>
public sealed class SettlerFollow(CameraRules rules, Func<EntityId, Vector3?> place, Action<Vector3> jump, Action<Vector3> shift)
{
    // farther than this, in the world's units, the view jumps to the settler instead of gliding
    const float Far = 45f;

    // no settler walks this far between two frames: he was set down elsewhere
    const float Leap = 6f;

    // how fast the view glides onto the settler, per second
    const float Glide = 14f;

    // how far the view is still beside the settler: a way of its own that shrinks, so that it ends however fast he walks (a view that
    // glided towards where he is now would trail a walking one for ever)
    Vector2? beside;
    // where the camera's focus was left (the original's world), and the settler's place it was set by, in this frame
    Vector2? left;
    Vector3? used;
    // where he was last seen
    Vector3? seen;
    // what is missing between the point the view should look at in this frame and the one it does (Godot's world)
    Vector3 rest;

    /// <summary>
    /// The settler, none while the camera follows nobody.
    /// </summary>
    public EntityId Settler { get; private set; } = EntityId.None;

    public void Follow(EntityId settler)
    {
        // another figure, or the same again: the view glides there from where it is
        (Settler, beside, left, used, seen) = (settler, null, null, null, null);
    }

    // whether he was set down elsewhere between two looks at him: what lies between is added to the way the view still has to glide
    bool Leapt(Vector3 from, Vector3 to)
    {
        var way = new Vector2(to.X - from.X, from.Z - to.Z);
        if (beside is not { } still || way.Length() <= Leap) return false;
        beside = still - way;
        return true;
    }

    static Vector3? PlaceOf(WorldRenderer renderer, EntityId settler) =>
        renderer.Services.Get<ICharacterPlaces>() is { } places && places.TryPlace(settler.Value, out var at) ? at : null;

    /// <summary>
    /// The follow of a match's camera.
    /// </summary>
    public static SettlerFollow Of(MatchCamera camera, WorldRenderer renderer) =>
        new(camera.Rules, settler => PlaceOf(renderer, settler), camera.FocusOn, way => renderer.Camera.GlobalPosition += way);

    /// <summary>
    /// Before the camera's step: its focus set so that the settler is where the view looks at.
    /// </summary>
    public void Before(ref CameraInput input)
    {
        used = null;
        if (!Settler.IsValid || rules.Mode is CameraRules.CameraMode.Cutscene or CameraRules.CameraMode.FreeFlight) return;
        var focus = new Vector2(rules.Focus.X, rules.Focus.Z);
        // somebody else moved the view
        if (left is { } was && was.DistanceSquaredTo(focus) > 1e-4f)
        {
            Follow(EntityId.None);
            return;
        }
        if (place(Settler) is not { } at) return;
        input.BorderScrolling = false;
        if (seen is { } then) Leapt(then, at);
        seen = at;
        // the camera's world is the original's: z the other way round
        var look = rules.LookedAt();
        var to = new Vector2(at.X, -at.Z) + focus - new Vector2(look.X, look.Z);
        if (to.DistanceTo(focus) > Far)
        {
            jump(at);
            left = null;
            beside = null;
            return;
        }
        var way = (beside ?? focus - to) * MathF.Exp(-Glide * input.Dt);
        beside = way.LengthSquared() < 1e-6f ? Vector2.Zero : way;
        to += beside.Value;
        rules.Focus.X = to.X;
        rules.Focus.Z = to.Y;
        used = at;
        left = to;
    }

    /// <summary>
    /// After the camera's step: a step that moved the focus was the player's scroll, which lets go of the settler.
    /// </summary>
    public void After()
    {
        if (!Settler.IsValid || left is not { } set) return;
        if (new Vector2(rules.Focus.X, rules.Focus.Z).DistanceSquaredTo(set) > 1e-8f)
        {
            Follow(EntityId.None);
            return;
        }
        if (used is not { } at) return;
        var look = rules.LookedAt();
        var way = beside ?? Vector2.Zero;
        rest = new Vector3(at.X + way.X - look.X, 0, at.Z - way.Y + look.Z);
    }

    /// <summary>
    /// After the frame's figures are placed (<see cref="CharacterLayer.Framed"/>): the camera moved by what the settler moved since,
    /// and by what its own step left over.
    /// </summary>
    [HotPath]
    public void Settle()
    {
        if (used is not { } was || !Settler.IsValid || place(Settler) is not { } now) return;
        var moved = (now - was) with { Y = 0 };
        // the view stays, and the way there is what it has to glide
        if (Leapt(was, now)) moved = Vector3.Zero;
        seen = now;
        shift(moved + rest);
        // the camera's world is the original's: z the other way round
        rules.Focus += new Vector3(moved.X, 0, -moved.Z);
        rules.Eye += new Vector3(moved.X + rest.X, 0, -(moved.Z + rest.Z));
        left = new Vector2(rules.Focus.X, rules.Focus.Z);
    }
}
