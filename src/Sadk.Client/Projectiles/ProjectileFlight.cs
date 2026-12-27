using Core.Game.Rendering.Particles;
using Godot;

namespace Core.Game.Rendering.Projectiles;

/// <summary>
/// A projectile's flight as it is drawn (<c>Projectile::Launch</c> S 006a3a40, <c>ComputeLaunchVelocity</c> S 006a32b0,
/// <c>Update</c> S 006a3400): a ballistic arc from the launch point that reaches the target point after the remaining flight
/// ticks at a fixed 0.1 s per tick, under its type's gravity (<see cref="ProjectileLook.Gravity"/>): the horizontal speed is the
/// horizontal distance over the flight time, the vertical speed <c>g / 2 · T + dy / T</c>, and the position at <c>t</c> seconds
/// after the launch <c>start + v · t − (0, g t² / 2, 0)</c>. It points along its path or tumbles (<see cref="Pose"/>).
/// Presentation only.
/// </summary>
/// <param name="Start">the launch point</param>
/// <param name="Velocity">the launch velocity</param>
/// <param name="Gravity">the downward acceleration</param>
/// <param name="Tumble">the rates it turns about x (pitch), y (yaw) and z (roll) in radians a second, the original's angles; zero
/// points it along its path</param>
public readonly record struct ProjectileFlight(Vector3 Start, Vector3 Velocity, float Gravity, Vector3 Tumble = default)
{
    /// <summary>
    /// The seconds per flight tick in <c>ComputeLaunchVelocity</c> S 006a32b0 (a constant, not the tick length).
    /// </summary>
    public const float TickSeconds = 0.1f;

    /// <summary>
    /// The gravity of a type that names none: every type's but the catapult stone's (the constant 1.4715 in S 006a32b0 and
    /// S 006a3400; the stone's 2.44269013, S 00881a10 = 0x401c5509, is <c>visuals/projectiles.xml</c>'s).
    /// </summary>
    public const float DefaultGravity = 1.4715f;

    /// <summary>
    /// How far back on its path the direction is taken from (S 006a3400: the position 0.1 s before).
    /// </summary>
    public const float DirectionStep = 0.1f;

    /// <summary>
    /// The seed of the original's process-wide stream of the tumbling (S 0088d9a0, made by the first projectile's constructor
    /// S 006a3720).
    /// </summary>
    public const uint TumbleSeed = 0x7d6;

    /// <summary>
    /// The flight from <paramref name="start"/> to <paramref name="target"/> in <paramref name="flightTicks"/> ticks (0 or less:
    /// one hundredth of a tick, so the projectile lands at once).
    /// </summary>
    public static ProjectileFlight Launch(Vector3 start, Vector3 target, int flightTicks, float gravity, Vector3 tumble = default)
    {
        float t = Math.Max(flightTicks, 0) * TickSeconds;
        if (t <= 0) t = TickSeconds / 100;
        var d = target - start;
        var v = new Vector3(d.X, 0, d.Z) / t;
        v.Y = gravity * 0.5f * t + d.Y / t;
        return new ProjectileFlight(start, v, gravity, tumble);
    }

    /// <summary>
    /// The tumbling of a new projectile (S 006a3720): three draws, each <c>(2 r − 1)</c> of its type's most
    /// (<see cref="ProjectileLook.Rotation"/>); every projectile draws, whether its type tumbles or not.
    /// </summary>
    public static Vector3 Tumbling(ParticleRandom random, Vector3 most)
    {
        float Draw(float limit)
        {
            float r = random.Unit();
            return (r + r - 1f) * limit;
        }
        float x = Draw(most.X), y = Draw(most.Y), z = Draw(most.Z);
        return new Vector3(x, y, z);
    }

    /// <summary>
    /// The position <paramref name="t"/> seconds after the launch.
    /// </summary>
    public Vector3 At(float t) => Start + Velocity * t - new Vector3(0, t * t * Gravity * 0.5f, 0);

    /// <summary>
    /// Where it is and how it is turned <paramref name="t"/> seconds after the launch (<c>Projectile::Update</c> S 006a3400): a
    /// tumbling one by <c>Matrix44::RotationYawPitchRoll(yaw, pitch, roll)</c> of its rates times <paramref name="t"/>, any other
    /// with its model's +z axis (the original's −z, the tip's side) along the last <see cref="DirectionStep"/> of its path
    /// (<see cref="Along"/>).
    /// </summary>
    public Transform3D Pose(float t)
    {
        var at = At(t);
        return new Transform3D(Tumble.LengthSquared() > 0 ? Tumbled(Tumble * t) : Along(at - At(t - DirectionStep)), at);
    }

    /// <summary>
    /// <c>Matrix44::RotationYawPitchRoll</c> S 006e90c0 of the angles (pitch, yaw, roll) in Godot's axes: the roll first, then
    /// the pitch, then the yaw; an angle about x or y turns the other way in the mirrored axes, one about z the same.
    /// </summary>
    public static Basis Tumbled(Vector3 angles) =>
        new Basis(Vector3.Up, -angles.Y) * new Basis(Vector3.Right, -angles.X) * new Basis(Vector3.Back, angles.Z);

    /// <summary>
    /// <c>Matrix44::FromZAxis</c> S 006e99e0 of the way back in Godot's axes: the model's +z looks along
    /// <paramref name="forward"/>, its up as near to the world's as it can be; when that is within acos 0.9 of the vertical
    /// (<c>|up · z| &gt; 0.9</c>) the original's z axis stands in for the up. No turn for a direction of length 0.
    /// </summary>
    public static Basis Along(Vector3 forward)
    {
        if (forward.LengthSquared() <= 0) return Basis.Identity;
        var z = forward.Normalized();
        var up = MathF.Abs(z.Y) > 0.9f ? Vector3.Forward : Vector3.Up;
        // the original: x = up × back, y = back × x; the mirrored axes turn a cross product round
        var x = up.Cross(z).Normalized();
        return new Basis(x, z.Cross(x), z);
    }

    /// <summary>
    /// The point a projectile aims at on a target's box (<c>Projectile::ComputeImpactPoint</c> S 006a3610): the box's bottom
    /// centre, pulled towards the launch point by 0.3 of the box's width and depth and 0.5 of its height along the normalised
    /// direction from the launch point.
    /// </summary>
    public static Vector3 ImpactPoint(Aabb box, Vector3 start)
    {
        var size = box.Size;
        var p = box.GetCenter();
        p.Y -= size.Y * 0.5f;
        var dir = (p - start).Normalized();
        return new Vector3(p.X - size.X * dir.X * 0.3f, p.Y - dir.Y * size.Y * 0.5f, p.Z - size.Z * dir.Z * 0.3f);
    }
}
