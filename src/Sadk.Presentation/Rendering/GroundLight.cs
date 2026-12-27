using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The light a level ground gets in the sun's shadow and in the sun, for shaders that mix lit and unlit colours on display values and
/// hand Godot linear ones (<c>shaders/terrain/display.gdshaderinc</c>; docs/remake/renderer.md §10.6 "On display values"): what the
/// original adds (<c>D = lightColor · N.L · shadow + ambient</c>, what the screen shows of a white surface) and the linear light the
/// pass adds in the light model in effect. The frame's four colours are worked out here once (globals <c>sadk_ground_light</c> and, for
/// the pictures of the whole world, <c>sadk_map_ground_light</c>), not in every vertex or pixel.
/// </summary>
/// <param name="ShadeShown">in the sun's shadow, display values</param>
/// <param name="LitShown">in the sun, display values</param>
/// <param name="Shade">in the sun's shadow, linear, as Godot adds it</param>
/// <param name="Lit">in the sun, linear</param>
public readonly record struct GroundLight(Vector3 ShadeShown, Vector3 LitShown, Vector3 Shade, Vector3 Lit)
{
    static Vector3 Each(Vector3 v, Func<float, float> f) => new(f(v.X), f(v.Y), f(v.Z));
    static Vector3 Lin(Vector3 v) => Each(v, static c => MathF.Pow(MathF.Max(c, 0), 2.2f));
    static Vector3 Gamma(Vector3 v) => Each(v, static c => MathF.Pow(MathF.Max(c, 0), 1 / 2.2f));

    /// <summary>
    /// The light of a frame on a level ground.
    /// </summary>
    /// <param name="light">the frame's light</param>
    /// <param name="travelD3D">the direction the light travels, in the original's axes (unit length)</param>
    /// <param name="model">the light model in effect: with Godot's the ambient light and the sun's rest up to the lit value by N · L
    /// (<see cref="EnvironmentRig"/>), with the original's <c>lin(D)</c></param>
    public static GroundLight Of(WorldLight light, Vector3 travelD3D, LightModel model)
    {
        // a sun at or under the horizon, and a light without shadows, keep the two lights apart: the line through them is what counts
        float ndl = MathF.Max(-travelD3D.Y, 0.1f), shadow = MathF.Min(light.Shadow, 0.9f);
        if (model == LightModel.Godot)
        {
            var direct = Each(light.LightColor, static c => MathF.Min(c, 1));
            var away = Lin(light.Ambient);
            Vector3 shade = away.Lerp(Lin(light.Ambient + direct * shadow), ndl), lit = away.Lerp(Lin(light.Ambient + direct), ndl);
            return new(Gamma(shade), Gamma(lit), shade, lit);
        }
        Vector3 shadeShown = light.Ambient + light.LightColor * (ndl * shadow), litShown = light.Ambient + light.LightColor * ndl;
        return new(shadeShown, litShown, Lin(shadeShown), Lin(litShown));
    }

    /// <summary>
    /// The four colours as the columns of a <c>mat4</c> global.
    /// </summary>
    public Projection Columns => new(Column(ShadeShown), Column(LitShown), Column(Shade), Column(Lit));

    static Vector4 Column(Vector3 v) => new(v.X, v.Y, v.Z, 0);
}
