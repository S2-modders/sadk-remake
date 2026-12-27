using Core.Game.Rendering.Buildings;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The catapult's turn and arm as they are drawn (<c>S2CG::CatapultBuilding</c> S 006d6000, S 006d5f60, S 006d61a0, S 006d62c0;
/// docs/remake/renderer.md §13.1), tick by tick with core.game's <c>visuals/buildings.xml &lt;Catapult&gt;</c>.
/// </summary>
public sealed class CatapultArmTests
{
    const float Tick = 0.1f;
    static readonly CatapultLook Look = TestPaths.BaseBuildingLooks.Catapult!;

    [Fact]
    public void TheBaseGamesCatapultIsTheOriginals()
    {
        // S 006d65c0 (the bones), S 0088dfd4 = 80 * pi / 180, S 006d5f00: 3.0 up, 1.0 down; the projectile type 1 (S 006d6510)
        Assert.Equal(("ROTATE", "ARM_ROTATE", "BULLET_POS", 3f, 1f, 1), (Look.Turn, Look.Arm, Look.Load, Look.Raise, Look.Lower, Look.Projectile));
        Assert.Equal(80 * Math.PI / 180, Look.ArmLimit, 5);
    }

    [Fact]
    public void AShotRaisesTheArmFromItsSecondTickAndLetsGoInTheTickAfterTheLimit()
    {
        var arm = new CatapultArm(Look, 1);
        var angles = new List<float>();
        var released = new List<int>();
        for (int t = 0; t < 25; t++)
        {
            if (arm.Tick(Tick, false, true)) released.Add(t);
            angles.Add(arm.Angle);
        }
        Assert.Equal(new[] { 6 }, released);
        float[] rise = { 0, 0.3f, 0.6f, 0.9f, 1.2f, Look.ArmLimit, Look.ArmLimit - 0.1f, Look.ArmLimit - 0.2f };
        for (int t = 0; t < rise.Length; t++) Assert.Equal(rise[t], angles[t], 4);
        // 80 degrees at 1 rad/s: at rest 14 ticks after the release, inside the shot's 25 ticks
        Assert.True(angles[18] > 0);
        Assert.Equal(0f, angles[19]);
        Assert.Equal(0f, angles[24]);
        Assert.False(arm.Tick(Tick, false, false));
        Assert.Equal(0f, arm.Angle);
        // the next shot is the same again
        for (int t = 0; t < 6; t++) Assert.False(arm.Tick(Tick, false, true));
        Assert.True(arm.Tick(Tick, false, true));
    }

    [Fact]
    public void AShotThatEndsEarlyStillLetsGoAndTheArmComesToRest()
    {
        var arm = new CatapultArm(Look, 1);
        for (int t = 0; t < 3; t++) Assert.False(arm.Tick(Tick, false, true));
        Assert.Equal(0.6f, arm.Angle, 4);
        Assert.True(arm.Tick(Tick, false, false));
        for (int t = 0; t < 10; t++) Assert.False(arm.Tick(Tick, false, false));
        Assert.Equal(0f, arm.Angle);
    }

    [Theory]
    [InlineData(0, 90)]
    [InlineData(1, 150)]
    [InlineData(2, -150)]
    [InlineData(3, -90)]
    [InlineData(4, -30)]
    [InlineData(5, 30)]
    public void ItStandsInItsHexDirection(int direction, float degrees) => Assert.Equal(degrees, new CatapultArm(Look, direction).Yaw, 3);

    // from direction 1 (150 degrees) the shorter way round, at an even rate, there with the rotation's last tick, whose pending
    // direction the logic has taken away
    [Theory]
    [InlineData(100, -50)]
    [InlineData(-150, 60)]
    [InlineData(-20, -170)]
    [InlineData(-40, 170)]
    public void ItTurnsTheShorterWayAndArrives(float target, float turn)
    {
        var arm = new CatapultArm(Look, 1);
        const int Ticks = 10;
        arm.Aim(target, Ticks * Tick);
        for (int t = 1; t <= Ticks; t++)
        {
            arm.Tick(Tick, turning: t < Ticks, firing: false);
            Assert.Equal(150 + turn * t / Ticks, arm.Yaw, 3);
        }
        arm.Tick(Tick, false, false);
        Assert.Equal(150 + turn, arm.Yaw, 3);
        Assert.Equal(arm.Yaw, arm.At(0.5f).Yaw, 3);
    }

    [Fact]
    public void ItIsDrawnBetweenItsTicks()
    {
        var arm = new CatapultArm(Look, 1);
        arm.Aim(100, 0.5f);
        arm.Tick(Tick, true, true);
        arm.Tick(Tick, true, true);
        Assert.Equal((140f, 0f), Rounded(arm.At(0)));
        Assert.Equal((135f, 0.15f), Rounded(arm.At(0.5f)));
        Assert.Equal((130f, 0.3f), Rounded(arm.At(1)));
        static (float, float) Rounded((float Yaw, float Angle) p) => (MathF.Round(p.Yaw, 2), MathF.Round(p.Angle, 4));
    }

    [Fact]
    public void AnAimWithoutTimeIsTakenAtOnceAndTheYawNeverRunsAway()
    {
        var arm = new CatapultArm(Look, 1);
        arm.Aim(-31, 0);
        Assert.Equal(329f, arm.Yaw, 3);                            // 181 down is 179 up: S 006d62c0 leaves the yaw unwrapped
        for (int i = 0; i < 40; i++) arm.Aim(i % 3 * 120, 0);       // always on in one direction
        Assert.InRange(arm.Yaw, -720f, 720f);
        Assert.Equal(1f, MathF.Cos(Mathf.DegToRad(arm.Yaw - 39 % 3 * 120)), 4);
    }

    // the load lies on the model's -z side in Godot's axes and is thrown over the top towards +z: that side faces the target,
    // whichever way the building stands
    [Theory]
    [InlineData(0f)]
    [InlineData(57f)]
    [InlineData(-120f)]
    public void TheFrameFacesItsTargetWhateverTheBuildingsTurn(float heading)
    {
        var from = new Vector3(10, 3, -20);
        var to = new Vector3(40, 9, -60);
        float yaw = CatapultArm.YawTo(from, to);
        // the building's own turn, the original's RotationY(heading), is Godot's about y by -heading
        var world = new Basis(Vector3.Up, -Mathf.DegToRad(heading)) * CatapultArm.TurnBasis(yaw, heading);
        var target = new Vector3(30, 0, -40).Normalized();
        Assert.True((world * Vector3.Back).DistanceTo(target) < 1e-4f, $"{world * Vector3.Back} against {target}");
    }
}
