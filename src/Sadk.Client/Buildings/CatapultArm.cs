using Core.Game.Rendering.Characters;
using Godot;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// How a catapult building moves and what lies in its arm: core.game's <c>visuals/buildings.xml &lt;Catapult&gt;</c>
/// (<c>S2CG::CatapultBuilding</c>, S 006d65c0; docs/remake/renderer.md §13.1).
/// </summary>
/// <param name="Turn">the bone the frame turns on (the original's <c>ROTATE</c>)</param>
/// <param name="Arm">the bone the arm swings on (<c>ARM_ROTATE</c>)</param>
/// <param name="Load">the bone the projectile lies on (<c>BULLET_POS</c>)</param>
/// <param name="ArmLimit">the arm's angle in radians at which the projectile leaves (S 0088dfd4: 80°)</param>
/// <param name="Raise">the arm's speed upwards in radians a second (S 006d5f00: 3.0)</param>
/// <param name="Lower">its speed back (S 006d5f00: 1.0)</param>
/// <param name="Projectile">the projectile type laid in it (S 006d6510: 1; <see cref="Projectiles.ProjectileLooks"/>)</param>
public sealed record CatapultLook(string Turn, string Arm, string Load, float ArmLimit, float Raise, float Lower, int Projectile);

/// <summary>
/// A catapult's turn and arm as they are drawn (<c>S2CG::CatapultBuilding</c>; sadk-resurrected docs/sim/military.md §3.10):
/// stepped once per logic tick (<see cref="Tick"/>, <c>Update</c> S 006d6000) and drawn between two steps (<see cref="At"/>,
/// <c>UpdateTransform</c> S 006d61a0). Presentation only: it follows the announcements of the logic catapult
/// (<see cref="Sadk.Engine.Simulation.CatapultChanged"/>) and its running shot (<see cref="BuildingState.CatapultFiring"/>).
/// <list type="bullet">
/// <item><description>The turn: as the worker's rotation starts, the target yaw and the time are given (<see cref="Aim"/>,
/// <c>AimAtTarget</c> S 006d62c0) and the yaw runs there the shorter way at an even rate. The last step is taken when the
/// rotation ends; the original stops the turn in that tick before it steps (S 006d6000 zeroes the rate at the pending
/// direction 8), so its catapult ends one tick's turn short of its aim, a fifth of the way for a target in the direction it
/// stands [original-bug] S 006d6000.</description></item>
/// <item><description>The arm: in the shot's first tick it gets its upward speed and stands still, from the second it rises
/// (<c>StepArm</c> S 006d5f60); in the tick after it reached its limit the projectile leaves (<see cref="Tick"/> returns true)
/// and the arm sinks back. With the shipped values it leaves six ticks after the shot. The original releases nothing and
/// leaves the arm up when no projectile lies in it (a match loaded during a shot), and stops the arm where it is when the
/// shot's time is over before it rests; here it sinks back in both cases [original-bug] S 006d6000.</description></item>
/// </list>
/// </summary>
public sealed class CatapultArm
{
    readonly CatapultLook look;
    // CatapultBuilding +0x270 yaw, the target of its turn, +0x290 yawRate (degrees, degrees a second)
    float yaw, target, rate;
    // +0x280/+0x284 and +0x2a0/+0x2a4: the values of the tick before and of this tick
    float previousYaw, previousArm, arm;
    // +0x29c armSpeed; the shot was running at the last tick (firing), its projectile left (projectileReleased)
    float armSpeed;
    bool wasFiring, released = true;

    /// <param name="look">the catapult's data</param>
    /// <param name="direction">the hex direction it stands in when it is made (the logic catapult's <c>+0x20</c>, S 006d65c0)</param>
    public CatapultArm(CatapultLook look, int direction)
    {
        this.look = look;
        yaw = previousYaw = target = HexYaw(direction);
    }

    /// <summary>
    /// The yaw after the last tick in degrees, the original's <c>RotationY</c>.
    /// </summary>
    public float Yaw => yaw;

    /// <summary>
    /// The arm's angle after the last tick in radians, 0 at rest.
    /// </summary>
    public float Angle => arm;

    /// <summary>
    /// The yaw of a hex direction in degrees (<c>Map_GetHexDirectionYawDegrees</c> S 00687000: 90, 150, −150, −90, −30, 30).
    /// </summary>
    public static float HexYaw(int direction) => Mathf.RadToDeg(CharacterTurn.HexYaw(direction));

    /// <summary>
    /// The yaw from the catapult at <paramref name="from"/> to a target at <paramref name="to"/> (both in Godot's axes) in
    /// degrees. The original takes the arc cosine of the z part of the 3D direction, 0 or −180 within 8° of the z axis
    /// (S 006d62c0), so a target higher or lower, or nearly straight north or south, turns it aside of where its stone flies
    /// [original-bug] S 006d62c0; here the direction is the ground's.
    /// </summary>
    public static float YawTo(Vector3 from, Vector3 to) => Mathf.RadToDeg(MathF.Atan2(to.X - from.X, -(to.Z - from.Z)));

    /// <summary>
    /// A turn starts (<c>AimAtTarget</c> S 006d62c0): to <paramref name="degrees"/> the shorter way within
    /// <paramref name="seconds"/> (0 or less: at once). Called again in the same tick it changes nothing.
    /// </summary>
    public void Aim(float degrees, float seconds)
    {
        // the yaw keeps within two full turns (a whole number of turns taken off, so nothing moves)
        float whole = yaw >= 360f ? -720f : yaw <= -360f ? 720f : 0f;
        yaw += whole;
        previousYaw += whole;
        float delta = degrees - yaw;
        if (delta < -180f) delta += 360f;
        else if (delta > 180f) delta -= 360f;
        target = yaw + delta;
        rate = 0f;
        if (seconds > 0f) rate = delta / seconds;
        else yaw = previousYaw = target;
    }

    /// <summary>
    /// One logic tick (<c>Update</c> S 006d6000): the turn's step and the arm's.
    /// </summary>
    /// <param name="seconds">the tick's length</param>
    /// <param name="turning">the logic catapult's rotation runs (its pending direction is set)</param>
    /// <param name="firing">its shot runs (its fire stamp is above 0)</param>
    /// <returns>whether the projectile leaves the arm in this tick</returns>
    [Sadk.Engine.HotPath]
    public bool Tick(float seconds, bool turning, bool firing)
    {
        previousYaw = yaw;
        float step = rate * seconds;
        if (turning && MathF.Abs(step) < MathF.Abs(target - yaw)) yaw += step;
        else
        {
            yaw = target;
            rate = 0f;
        }
        previousArm = arm;
        if (firing && !wasFiring)
        {
            wasFiring = true;
            released = false;
            armSpeed = look.Raise;
            return false;
        }
        // at the limit, or with the shot's time over before it got there (a type of a short production time)
        bool leaves = !released && (firing ? arm >= look.ArmLimit : wasFiring);
        if (leaves)
        {
            released = true;
            armSpeed = -look.Lower;
        }
        wasFiring = firing;
        StepArm(seconds);
        return leaves;
    }

    // StepArm S 006d5f60: the angle moved by its speed within 0 and the limit, still at either
    void StepArm(float seconds)
    {
        float a = arm + seconds * armSpeed;
        if (a > look.ArmLimit)
        {
            a = look.ArmLimit;
            armSpeed = 0f;
        }
        else if (a < 0f)
        {
            a = 0f;
            armSpeed = 0f;
        }
        arm = a;
    }

    /// <summary>
    /// The yaw in degrees and the arm's angle in radians between the tick before and the last one (<c>UpdateTransform</c>
    /// S 006d61a0), <paramref name="alpha"/> 0 to 1 the part of the tick passed since.
    /// </summary>
    public (float Yaw, float Angle) At(float alpha) =>
        ((yaw - previousYaw) * alpha + previousYaw, (arm - previousArm) * alpha + previousArm);

    /// <summary>
    /// How the frame's bone is turned against its rest (<c>ApplyBoneRotations</c> S 006d5e50: about y by <c>yaw · π/180 + π −
    /// heading</c>, the building's own turn taken off), in Godot's axes, where a turn about y runs the other way.
    /// </summary>
    /// <param name="degrees">the yaw</param>
    /// <param name="heading">the building's turn in degrees</param>
    public static Basis TurnBasis(float degrees, float heading) => new(Vector3.Up, -(Mathf.DegToRad(degrees) + Mathf.Pi - Mathf.DegToRad(heading)));

    /// <summary>
    /// How the arm's bone is turned against its rest (S 006d5e50: about x by −angle; about x the other way too in Godot's axes).
    /// </summary>
    public static Basis ArmBasis(float angle) => new(Vector3.Right, angle);
}
