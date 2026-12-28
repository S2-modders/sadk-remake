using Core.Game.Rendering.Camera;
using Godot;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The match camera kept on a walking settler (<see cref="SettlerFollow"/>, <c>IMatchCamera.Follow</c>), frame by frame over the
/// original's camera state: the settler glides into his place and then stands still in the picture while he walks, whatever the frames
/// last, and any move of the view by somebody else lets go of him.
/// </summary>
public sealed class SettlerFollowTests
{
    // level ground, a unit a vertex, its middle at the world's
    sealed class Level : ICameraTerrain
    {
        public int VertexWidth => 2000;
        public int VertexHeight => 2000;
        public float SeaLevelHeight => -10f;
        public (int X, int Y) NearestVertex(Vector3 p) => ((int)MathF.Round(p.X) + 1000, (int)MathF.Round(p.Z) + 1000);
        public float GroundHeight(float x, float z) => 0f;
    }

    static readonly EntityId Settler = new(7);

    readonly CameraRules rules = new(new Level());
    readonly SettlerFollow follow;
    // the settler in Godot's world; what the picture was moved by after the camera's step; the jumps
    Vector3 at, shifted;
    int jumps;

    public SettlerFollowTests()
    {
        rules.FocusOn(Vector3.Zero);
        for (int i = 0; i < 50; i++) rules.Update(new CameraInput { Dt = 0.04f, Screen = new Vector2(1600, 900) });
        follow = new SettlerFollow(rules, s => s == Settler ? at : null, p =>
        {
            jumps++;
            rules.FocusOn(new Vector3(p.X, p.Y, -p.Z));
        }, way => shifted = way);
    }

    // the point the picture of the last frame looks at, in Godot's world
    Vector2 shown;

    // a frame as the game has it: the camera's step, then the figures placed (the settler walks on), then the picture settled. Where the
    // settler stands beside the point the picture looks at
    Vector2 Frame(float dt, Vector3 velocity, bool right = false)
    {
        var input = new CameraInput { Dt = dt, ScrollSpeed = 0.25f, Screen = new Vector2(1600, 900), Right = right, BorderScrolling = true };
        follow.Before(ref input);
        rules.Update(input);
        follow.After();
        var look = rules.LookedAt();
        shifted = Vector3.Zero;
        at += velocity * dt;
        follow.Settle();
        shown = new Vector2(look.X + shifted.X, -look.Z + shifted.Z);
        // the camera's own state holds what is shown
        var held = rules.LookedAt();
        Assert.True(shown.DistanceTo(new Vector2(held.X, -held.Z)) < 1e-3f, $"shown {shown}, held {held}");
        return new Vector2(at.X, at.Z) - shown;
    }

    [Theory]
    [InlineData(0.1f)]
    [InlineData(0.04f)]
    [InlineData(0.016f)]
    public void AWalkingSettlerStandsStillInThePicture(float dt)
    {
        // a settler's pace is about four units a second; he is ten units away as the camera takes him
        var pace = new Vector3(3.2f, 0, 2.4f);
        at = new Vector3(8, 0, -6);
        follow.Follow(Settler);
        float before = Frame(dt, pace).Length();
        for (float t = 0; t < 1f; t += dt) Frame(dt, pace);
        // a second later he has his place and keeps it: a hundredth of a unit is a third of a pixel
        var place = Frame(dt, pace);
        Assert.True(before > 1f, $"{before}");
        for (int i = 0; i < 60; i++)
        {
            var now = Frame(dt, pace);
            Assert.True(now.DistanceTo(place) < 0.01f, $"frame {i} of {dt} s: {now} instead of {place}");
        }
        Assert.True(place.Length() < 0.05f, $"beside the picture's middle by {place}");
        // he turns round: still there
        for (int i = 0; i < 60; i++)
        {
            var now = Frame(dt, -pace);
            Assert.True(now.DistanceTo(place) < 0.01f, $"turned, frame {i} of {dt} s: {now} instead of {place}");
        }
        Assert.Equal((Settler, 0), (follow.Settler, jumps));
    }

    /// <summary>
    /// Let go of while he walks the view stays where it is: he walks on out of the middle.
    /// </summary>
    [Theory]
    [InlineData(0.1f)]
    [InlineData(0.04f)]
    [InlineData(0.016f)]
    public void LetGoOfAWalkingSettlerTheViewStandsStill(float dt)
    {
        var pace = new Vector3(3.2f, 0, 2.4f);
        follow.Follow(Settler);
        for (float t = 0; t < 2f; t += dt) Frame(dt, pace);
        var last = shown;
        follow.Follow(EntityId.None);
        for (int i = 0; i < 40; i++)
        {
            Frame(dt, pace);
            Assert.True(shown.DistanceTo(last) < 0.01f, $"frame {i} of {dt} s: the view moved from {last} to {shown}");
        }
    }

    /// <summary>
    /// A settler set down elsewhere at once (a leap) stays followed: the view glides after him, no frame jumps, whether he is placed after
    /// the camera's step or before it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterALeapTheViewGlides(bool placedAfter)
    {
        var pace = new Vector3(3.2f, 0, 2.4f);
        follow.Follow(Settler);
        for (int i = 0; i < 40; i++) Frame(0.04f, pace);
        var leap = new Vector3(14, 0, -9);
        var last = shown;
        if (placedAfter) Frame(0.04f, leap / 0.04f);
        else at += leap;
        float most = shown.DistanceTo(last);
        last = shown;
        for (int i = 0; i < 50; i++)
        {
            Frame(0.04f, pace);
            most = Math.Max(most, shown.DistanceTo(last));
            last = shown;
        }
        // 16.6 units: the first step of the glide is under half of them
        Assert.InRange(most, 1f, 8.5f);
        Assert.True(Frame(0.04f, pace).Length() < 0.05f);
        Assert.Equal((Settler, 0), (follow.Settler, jumps));
    }

    [Fact]
    public void AFarSettlerIsJumpedToAndAScrollOrAJumpLetsGo()
    {
        at = new Vector3(200, 0, 100);
        follow.Follow(Settler);
        Frame(0.04f, Vector3.Zero);
        Assert.Equal(1, jumps);
        for (int i = 0; i < 40; i++) Frame(0.04f, Vector3.Zero);
        Assert.Equal((Settler, 1), (follow.Settler, jumps));
        // the player scrolls
        Frame(0.04f, Vector3.Zero, right: true);
        Assert.False(follow.Settler.IsValid);
        // a jump of the view by somebody else between two frames
        follow.Follow(Settler);
        for (int i = 0; i < 40; i++) Frame(0.04f, Vector3.Zero);
        Assert.Equal(Settler, follow.Settler);
        rules.FocusOn(new Vector3(-50, 0, 0));
        Frame(0.04f, Vector3.Zero);
        Assert.False(follow.Settler.IsValid);
        // one that is gone: the camera waits where it is
        follow.Follow(new EntityId(9));
        var focus = rules.Focus;
        Frame(0.04f, Vector3.Zero);
        Assert.Equal((focus, new EntityId(9)), (rules.Focus, follow.Settler));
    }
}
