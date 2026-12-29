using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The arithmetic of a world's environment (docs/remake/renderer.md §11, §11.1), apart from Godot's nodes so it can be
/// tested.
/// </summary>
public static class EnvironmentMath
{
    /// <summary>
    /// The factor of the direct light in shadow: 1 − clamp(clamp((|elevation| − 20°) / 20°, 0, 1) × shadowIntensity, 0, 1)
    /// (MapEnvData::ApplyToDevice S 006ae3a0, SetInverseClampedFloat_15c S 004f5120). <c>darkness</c> scales how much
    /// light the shadow takes away (1 = the world's own strength; <see cref="RenderSettings.ShadowDarkness"/>).
    /// </summary>
    public static float ShadowFactor(int elevationDeg, float shadowIntensity, float darkness = 1)
    {
        float e = Math.Clamp((MathF.Abs(elevationDeg) - 20f) / 20f, 0, 1);
        float taken = Math.Clamp(e * shadowIntensity, 0, 1);
        return 1 - Math.Clamp(taken * darkness, 0, 1);
    }

    /// <summary>
    /// The fog's distances for a camera <c>eyeDistance</c> units from its focus (renderer.md §11.1): the world's own up to
    /// the reference eye distance <c>e0</c> (<see cref="WorldRenderer.ReferenceEyeDistance"/>); beyond it, with
    /// <see cref="FogMode.Dynamic"/>, both scaled by <c>eyeDistance / e0</c>. <see cref="FogMode.Off"/> gives no fog (null),
    /// and so does a fog that ends within 1 unit (the world has none).
    /// </summary>
    public static (float Start, float End)? Fog(float start, float end, float eyeDistance, FogMode mode, float e0)
    {
        if (mode == FogMode.Off || end <= 1) return null;
        float scale = mode == FogMode.Dynamic && e0 > 0 && eyeDistance > e0 ? eyeDistance / e0 : 1;
        return (start * scale, end * scale);
    }

    /// <summary>
    /// The camera's far plane: just beyond the fog's end, where nothing more is seen; without fog 3000, or just beyond
    /// <paramref name="reach"/> (the world's farthest point from the eye, <see cref="Reach"/>) when that is farther, so a free
    /// camera far out over a large map sees all of it (the maintainer's tester, 2026-12-11: the map editor cut a map's far
    /// part off, with the fog off) (the remake's own values).
    /// </summary>
    public static float FarPlane((float Start, float End)? fog, float reach = 0) =>
        fog is { } f ? f.End * 1.02f : MathF.Max(3000f, reach * 1.02f);

    /// <summary>
    /// The distance from the eye to the farthest corner of the world's extent (x0, x1, z0, z1) on the ground plane (y 0);
    /// 0 without an extent.
    /// </summary>
    public static float Reach(Vector3 eye, (float X0, float X1, float Z0, float Z1)? bounds)
    {
        if (bounds is not { } b) return 0;
        float dx = MathF.Max(MathF.Abs(eye.X - b.X0), MathF.Abs(eye.X - b.X1));
        float dz = MathF.Max(MathF.Abs(eye.Z - b.Z0), MathF.Abs(eye.Z - b.Z1));
        return MathF.Sqrt(dx * dx + dz * dz + eye.Y * eye.Y);
    }

    /// <summary>
    /// How far the sun's shadow map may reach: <c>range</c> times the eye distance, at least 30 and at most 1500 units, and
    /// never beyond the far plane (the remake's own values). <see cref="FitShadow"/> ends it earlier where the view does.
    /// </summary>
    public static float ShadowDistance(float eyeDistance, float range, float far) =>
        MathF.Min(Math.Clamp(eyeDistance * range, 30f, 1500f), far);

    /// <summary>
    /// The depths along the view between which ground can show whose height is within <paramref name="low"/> ..
    /// <paramref name="high"/>, from the directions of the view's four corners: the nearest is where a corner's ray passes the
    /// highest ground (0 with the eye below it), the farthest where one passes the lowest, infinite as soon as a corner looks level
    /// or upwards. Null when no corner looks down at such ground.
    /// </summary>
    public static (float Near, float Far)? GroundDepths(Vector3 eye, Vector3 forward, ReadOnlySpan<Vector3> corners, float low, float high)
    {
        float near = float.PositiveInfinity, far = 0;
        foreach (var ray in corners)
        {
            if (ray.Y > -1e-4f) { far = float.PositiveInfinity; continue; }
            float depthPerHeight = ray.Dot(forward) / -ray.Y;
            near = MathF.Min(near, (eye.Y - high) * depthPerHeight);
            far = MathF.Max(far, (eye.Y - low) * depthPerHeight);
        }
        return far <= 0 || float.IsInfinity(near) ? null : (MathF.Max(near, 0), far);
    }

    /// <summary>
    /// The sun's shadow map over the ground in view (<see cref="GroundDepths"/>) within <paramref name="range"/>
    /// (<see cref="ShadowDistance"/>): it ends where the ground does, and its first cascade takes the air before the ground, so
    /// that the others share the ground alone. Without ground depths, and where the view reaches past the range, it is the whole
    /// range with Godot's own splits (0.1, 0.2, 0.5) and fade (its last fifth); between the two everything moves without a jump.
    /// <para>
    /// The depths are taken in steps of a twentieth of the range: Godot keeps a shadow's edges still under a moving camera
    /// only while the cascades keep their size, and the eye's height over the ground changes as the camera scrolls.
    /// </para>
    /// </summary>
    public static ShadowReach FitShadow(float range, (float Near, float Far)? ground)
    {
        const float steps = 20;
        float end = 1, air = 0;
        if (ground is { } g && range > 0)
        {
            end = Math.Clamp(MathF.Ceiling(g.Far / range * steps) / steps, 1 / steps, 1);
            air = MathF.Floor(g.Near / range * steps) / steps;
        }
        float first = Math.Clamp(air / end, 0.1f, 0.95f), rest = 1 - first;
        return new ShadowReach(range * end, first, first + rest / 9, first + rest * 4 / 9, MathF.Min(1, 0.8f / end));
    }
}

/// <summary>
/// How the sun's shadow map lies along the view (<see cref="EnvironmentMath.FitShadow"/>).
/// </summary>
/// <param name="Distance">the view depth it ends at</param>
/// <param name="Split1">where the first cascade ends, as a share of the distance (two and four cascades)</param>
/// <param name="Split2">where the second ends (four cascades)</param>
/// <param name="Split3">where the third ends (four cascades)</param>
/// <param name="FadeStart">where the shadows begin to fade out, as a share of the distance</param>
public readonly record struct ShadowReach(float Distance, float Split1, float Split2, float Split3, float FadeStart);
