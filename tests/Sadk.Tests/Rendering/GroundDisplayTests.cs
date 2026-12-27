using System.Text.RegularExpressions;
using Sadk.Presentation.Rendering;
using Vec3 = Sadk.Tests.Rendering.ShaderFunctions.Vec3;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The ground's colours on display values (docs/remake/renderer.md §10.6; <c>shaders/terrain/display.gdshaderinc</c>, whose functions
/// run here as they stand in the file): what Godot's linear light and linear blending make of the ALBEDO, EMISSION and ALPHA is the
/// original's picture, <c>shown = D · a + e</c> (<c>terrain_shader.fx</c>) and <c>lerp(below, layer, alpha)</c> of the 8-bit values.
/// </summary>
public sealed class GroundDisplayTests
{
    const string Includes = """
        vec3 sadk_lin(vec3 c) { return pow(max(c, vec3(0.0)), vec3(2.2)); }
        vec3 sadk_gamma(vec3 c) { return pow(max(c, vec3(0.0)), vec3(1.0 / 2.2)); }
        """;

    static readonly ShaderFunctions Functions = new("shaders/terrain/display.gdshaderinc", Includes);

    public static TheoryData<bool> Models => new() { false, true };

    // graphics.xml's daylight: the light, the ambient light, the shadow's share of the light; a level ground under a sun at 45 degrees
    static readonly Vec3 Light = new(0.9, 0.85, 0.75), Ambient = new(0.3, 0.32, 0.38);
    const double Shadow = 0.45, Ndl = 0.7071;

    static double Lin(double v) => Math.Pow(Math.Max(v, 0), 2.2);
    static double Gamma(double v) => Math.Pow(Math.Max(v, 0), 1 / 2.2);

    // the linear light a pass gives a level pixel, `shade` the share of the sun that reaches it (1: lit, Shadow: in the shadow map's
    // shadow): the original's light() (light/diffuse.gdshaderinc), or Godot's (EnvironmentRig.ApplyLightModel)
    static double LightOf(bool godot, int c, double share, double ndl = Ndl) => godot
        ? Lin(Ambient[c]) + ndl * (Lin(Ambient[c] + Math.Min(Light[c], 1) * share) - Lin(Ambient[c]))
        : Lin(Ambient[c] + Light[c] * ndl * share);

    static (ShaderFunctions F, object Lights) Ground(bool godot)
    {
        static Godot.Vector3 V(Vec3 v) => new((float)v.R, (float)v.G, (float)v.B);
        static Vec3 W(Godot.Vector3 v) => new(v.X, v.Y, v.Z);
        var light = GroundLight.Of(new WorldLight(V(Light), V(Ambient), (float)Shadow, default, 0, 0), new(0, (float)-Ndl, (float)Ndl),
            godot ? LightModel.Godot : LightModel.Original);
        return (Functions, Functions.Call("ground_light", (object)new[] { W(light.ShadeShown), W(light.LitShown), W(light.Shade), W(light.Lit) })[0]);
    }

    static Vec3 Random(Random r, double top = 1) => new(r.NextDouble() * top, r.NextDouble() * top, r.NextDouble() * top);

    [Theory]
    [MemberData(nameof(Models))]
    public void TheLightsAreThePassesOwn(bool godot)
    {
        var (_, lights) = Ground(godot);
        for (int c = 0; c < 3; c++)
        {
            Assert.Equal(LightOf(godot, c, 1), ShaderFunctions.Member(lights, "lit")[c], 6);
            Assert.Equal(LightOf(godot, c, Shadow), ShaderFunctions.Member(lights, "shade")[c], 6);
            Assert.Equal(Gamma(LightOf(godot, c, 1)), ShaderFunctions.Member(lights, "lit_d")[c], 6);
        }
    }

    [Fact]
    public void AHalfCoveredTransitionShowsTheMeanOfWhatIsShown()
    {
        // 0.2 half covered by 0.6 under a light of 1: the original's 8-bit picture holds 102; linear light mixed half and half shows 117
        var (f, _) = Ground(godot: true);
        static double Srgb(double v) => v < 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
        var o = f.Call("ground_over", new Vec3(0.3), new Vec3(0.2), 0.5);
        double alpha = (double)o[0], shown = ((Vec3)o[1])[0] * alpha + (1 - alpha) * Lin(0.2);
        Assert.Equal(102, Math.Round(Srgb(shown) * 255));
        Assert.Equal(117, Math.Round(Srgb((Lin(0.2) + Lin(0.6)) / 2) * 255));
    }

    [Fact]
    public void ALitLayerOverLitGroundIsExactInAnyLight()
    {
        var (f, _) = Ground(godot: false);
        var r = new Random(1);
        for (int n = 0; n < 3000; n++)
        {
            Vec3 below = Random(r), layer = Random(r, 1.4);
            double a = n % 9 == 0 ? 1 : r.NextDouble(), light = 0.02 + r.NextDouble();
            var o = f.Call("ground_over", new Vec3(layer.R * a, layer.G * a, layer.B * a), below, a);
            double alpha = (double)o[0];
            var albedo = (Vec3)o[1];
            Assert.InRange(alpha, 1 - 1.3 * (1 - a) - 1e-9, 1);   // what lies there shows little more through it than in the original
            for (int c = 0; c < 3; c++)
            {
                Assert.True(albedo[c] >= 0);
                double picture = albedo[c] * light * alpha + (1 - alpha) * Lin(below[c]) * light;
                Assert.Equal(Gamma(light) * ((1 - a) * below[c] + a * layer[c]), Gamma(picture), 4);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void WhatReplacesTheLitColourIsMixedOnDisplayValuesInTheSunAndInTheShadow(bool godot)
    {
        var (f, lights) = Ground(godot);
        var r = new Random(2);
        for (int n = 0; n < 3000; n++)
        {
            // the lava's lerp(lit, glow, alpha): a = texture · (1 - alpha), e = glow · alpha
            double alpha = n % 11 == 0 ? 0 : r.NextDouble();
            Vec3 texture = Random(r), glow = Random(r);
            Vec3 a = new(texture.R * (1 - alpha), texture.G * (1 - alpha), texture.B * (1 - alpha)), e = new(glow.R * alpha, glow.G * alpha, glow.B * alpha);
            var o = f.Call("ground_split", lights, a, e);
            Vec3 albedo = (Vec3)o[0], emission = (Vec3)o[1];
            for (int c = 0; c < 3; c++)
            {
                Assert.True(albedo[c] >= 0 && emission[c] >= 0);
                foreach (double share in new[] { 1, Shadow })
                {
                    double light = LightOf(godot, c, share);
                    Assert.Equal(Gamma(light) * a[c] + e[c], Gamma(albedo[c] * light + emission[c]), 1e-4);
                }
                // a shadow's soft edge: the straight line between the two stays within three steps of 255
                double half = LightOf(godot, c, (1 + Shadow) / 2);
                Assert.InRange(Gamma(albedo[c] * half + emission[c]) - (Gamma(half) * a[c] + e[c]), -3.0 / 255, 1.0 / 255);
            }
        }
    }

    /// <summary>
    /// The two lights are a level ground's: on a slope the lit and the unlit part keep to the straight line through them, near the
    /// original's sum.
    /// </summary>
    [Theory]
    [MemberData(nameof(Models))]
    public void ASlopeStaysNearTheOriginalsSum(bool godot)
    {
        var (f, lights) = Ground(godot);
        var r = new Random(7);
        double worst = 0, sum = 0;
        int count = 0;
        for (int n = 0; n < 1000; n++)
        {
            double alpha = r.NextDouble();
            Vec3 texture = Random(r), glow = Random(r);
            Vec3 a = new(texture.R * (1 - alpha), texture.G * (1 - alpha), texture.B * (1 - alpha)), e = new(glow.R * alpha, glow.G * alpha, glow.B * alpha);
            var o = f.Call("ground_split", lights, a, e);
            Vec3 albedo = (Vec3)o[0], emission = (Vec3)o[1];
            foreach (double ndl in new[] { 0.4, 0.55, 0.85, 1 })
                foreach (double share in new[] { 1, Shadow })
                    for (int c = 0; c < 3; c++, count++)
                    {
                        double light = LightOf(godot, c, share, ndl), off = Math.Abs(Gamma(albedo[c] * light + emission[c]) - (Gamma(light) * a[c] + e[c]));
                        worst = Math.Max(worst, off);
                        sum += off;
                    }
        }
        Assert.InRange(sum / count * 255, 0, 1);
        Assert.InRange(worst * 255, 0, 7);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void ALayerOverGlowingGroundIsTheOriginalsBlendInTheSunAndInTheShadow(bool godot)
    {
        var (f, lights) = Ground(godot);
        var r = new Random(3);
        for (int n = 0; n < 3000; n++)
        {
            double cover = n % 9 == 0 ? 1 : r.NextDouble();
            Vec3 a = Random(r), e = n % 3 == 0 ? new(0) : Random(r, 0.4), belowA = Random(r), belowE = n % 4 == 0 ? new(0) : Random(r, 0.4);
            Vec3 Times(Vec3 v) => new(v.R * cover, v.G * cover, v.B * cover);
            var o = f.Call("ground_over_unlit", lights, Times(a), Times(e), belowA, belowE, cover);
            double alpha = (double)o[0];
            Vec3 albedo = (Vec3)o[1], emission = (Vec3)o[2];
            Assert.InRange(alpha, 1 - 1.3 * (1 - cover) - 1e-9, 1);
            for (int c = 0; c < 3; c++)
            {
                Assert.True(albedo[c] >= 0 && emission[c] >= 0);
                foreach (double share in new[] { 1, Shadow })
                {
                    double light = LightOf(godot, c, share), d = Gamma(light);
                    double picture = (albedo[c] * light + emission[c]) * alpha + (1 - alpha) * Lin(d * belowA[c] + belowE[c]);
                    double original = (1 - cover) * (d * belowA[c] + belowE[c]) + cover * (d * a[c] + e[c]);
                    Assert.True(Math.Abs(original - Gamma(picture)) < 3.0 / 255, $"{n} {c} {share}: {Gamma(picture)} for {original}");
                }
            }
        }
    }

    [Fact]
    public void ALayerThatRunsOutLeavesWhatLiesBelow()
    {
        // whatever is drawn there (another colour than the ground worked out, not black), a cover near 0 changes it by next to nothing: no seam
        var (f, _) = Ground(godot: true);
        var r = new Random(4);
        for (int n = 0; n < 1000; n++)
        {
            Vec3 Some() => new(0.15 + 0.85 * r.NextDouble(), 0.15 + 0.85 * r.NextDouble(), 0.15 + 0.85 * r.NextDouble());
            Vec3 below = Some(), there = Some(), layer = Random(r);
            const double a = 0.001;
            var o = f.Call("ground_over", new Vec3(layer.R * a, layer.G * a, layer.B * a), below, a);
            double alpha = (double)o[0];
            for (int c = 0; c < 3; c++)
                Assert.InRange(Gamma(((Vec3)o[1])[c] * alpha + (1 - alpha) * Lin(there[c])) - there[c], -3.0 / 255, 3.0 / 255);
        }
    }

    /// <summary>
    /// Where the ground really drawn differs from the one worked out (a plant or a shadow under the water, a street under a street) the
    /// picture stays near the original's, and nearer than Godot's plain blend of linear light.
    /// </summary>
    [Fact]
    public void WhatTheGroundBelowIsNotKnownForIsFollowed()
    {
        var (f, _) = Ground(godot: true);
        var r = new Random(6);
        double off = 0, plain = 0;
        const int count = 4000;
        for (int n = 0; n < count; n++)
        {
            Vec3 below = new(0.2 + 0.5 * r.NextDouble()), layer = new(0.2 + 0.7 * r.NextDouble());
            double a = 0.2 + 0.6 * r.NextDouble(), there = below.R * (0.6 + 0.8 * r.NextDouble());
            var o = f.Call("ground_over", new Vec3(layer.R * a), below, a);
            double alpha = (double)o[0], original = (1 - a) * there + a * layer.R;
            off += Math.Abs(Gamma(((Vec3)o[1]).R * alpha + (1 - alpha) * Lin(there)) - original) * 255 / count;
            plain += Math.Abs(Gamma(a * Lin(layer.R) + (1 - a) * Lin(there)) - original) * 255 / count;
        }
        Assert.InRange(off, 0, 2);
        Assert.True(plain > 3 * off, $"{off} against {plain}");
    }

    /// <summary>
    /// The ground's sways are the original's, worked out at the vertices (<c>terrain_shader.fx</c> lines 125 to 179): the lava's surface by
    /// 0.02 at the rate 1.3, the picture and the normal map alike, its glow looked up at the resting coordinate moved by 0.04 at the rate
    /// 2.25; the ground under water by 0.008 below 0.7; the swamp's surface by 0.004 and its view direction by 5.
    /// </summary>
    [Fact]
    public void TheGroundSwaysAsTheOriginalsVertices()
    {
        static string Part(string name) => ShaderSources.Text($"shaders/terrain/types/{name}.gdshaderinc");
        var lava = Part("lava0");
        Assert.Contains("return vec4(sin((sadk_sway_time + (v.zx + v.y) * 0.4) * 1.3) * 0.02, sin((sadk_sway_time + (v.zx + v.y)) * 2.25) * 0.04);", lava);
        Assert.Contains("return uv - terrain_swayed.xy;", lava);
        Assert.Contains("terrain_layer_normal_tex(layer, p.xz * layer.scales.xy + terrain_swayed.zw).a", lava);
        Assert.Contains("float s = v.y > -0.15 ? 0.0 : v.y > -0.7 ? -v.y * 1.42 * 0.008 : 0.008;", Part("underwater"));
        Assert.Contains("s * sin((sadk_sway_time + (v.zx + v.y) / 0.4) * 2.25)", Part("underwater"));
        Assert.Contains("sin((sadk_sway_time + (v.x + v.y) * 0.1) * 1.5) * 0.004, sin((sadk_sway_time * 1.5 + v.x + v.z) * 1.5) * 5.0", Part("swamp"));
        foreach (var name in new[] { "lava0", "underwater", "swamp" })
        {
            // (no wave worked out per pixel: only terrain_sway, which the vertex stage calls)
            var part = Part(name);
            Assert.DoesNotContain("sin(", part[part.IndexOf("common.gdshaderinc\"", StringComparison.Ordinal)..]);
        }
        foreach (var pass in new[] { "run", "solid", "blend" })
            Assert.Matches(@"terrain_normal_at\(layer, terrain_uv\(p\.xz \* (layer\.scales\.zw|nrm_scale), p\)\)", ShaderSources.Text($"shaders/terrain/passes/{pass}.gdshaderinc"));
    }

    /// <summary>
    /// The base game's type parts work on display values and say so; a part without the define (a mod's, a map's own look) hands over
    /// linear values, which every pass still takes.
    /// </summary>
    [Fact]
    public void TheTypePartsNameTheirValues()
    {
        foreach (var part in new[] { "plain", "underwater", "swamp", "lava0", "lava1", "ice" })
        {
            var text = ShaderSources.Text($"shaders/terrain/types/{part}.gdshaderinc");
            Assert.True(text.IndexOf("#define TERRAIN_SURFACE_DISPLAY", StringComparison.Ordinal) is var at and >= 0
                        && at < text.IndexOf("#include", StringComparison.Ordinal), part);
            Assert.DoesNotContain("sadk_lin", Regex.Replace(text, "//[^\n]*", ""));
        }
        foreach (var pass in new[] { "run", "solid", "blend" })
        {
            var text = ShaderSources.Text($"shaders/terrain/passes/{pass}.gdshaderinc");
            Assert.Contains("#ifdef TERRAIN_SURFACE_DISPLAY", text);
            Assert.Contains("sadk_gamma(s", text);
        }
    }

    /// <summary>
    /// What lies on the ground finds the cell triangle under a pixel (<c>terrain/below.gdshaderinc</c>): the one whose corner cells
    /// (<c>TerrainMesher.Triangle</c>, tables S 007fad68 and S 007fad80) stand around the point, in even and odd rows alike.
    /// </summary>
    [Fact]
    public void TheCellTriangleUnderAPointIsTheOneAroundIt()
    {
        var text = Regex.Match(ShaderSources.Text("shaders/terrain/layers.gdshaderinc"), @"vec3 tg_cell_triangle\([^{]*\{.*?\n\}", RegexOptions.Singleline).Value;
        var f = new ShaderFunctions("shaders/terrain/display.gdshaderinc", Includes + "\n" + text);
        const int columns = 7, rows = 6;
        var r = new Random(5);
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < columns; x++)
                for (int t = 0; t < 2; t++)
                {
                    var c = Core.Game.Rendering.Terrain.TerrainMesher.Triangle(x, y, t);
                    for (int i = 0; i < 8; i++)
                    {
                        double a = 0.02 + 0.94 * r.NextDouble(), b = (0.98 - a) * r.NextDouble() + 0.01, d = 1 - a - b;
                        double gx = 0, gy = 0;
                        foreach (var (cell, w) in c.Zip(new[] { a, b, d }))
                        {
                            gx += w * (4 * cell.X + 2 * (cell.Y & 1));
                            gy += w * 4 * cell.Y;
                        }
                        Assert.Equal(new Vec3(x, y, t), f.Call("tg_cell_triangle", gx, gy, columns, rows)[0]);
                    }
                }
    }

    /// <summary>
    /// A street's border and the selection markers lie on the ground on display values: the street works the ground's colour out from
    /// the terrain's data, and every shader of the ground takes the markers' light as the texture holds it (<c>decal_shader.fx</c>
    /// <c>RenderDecal</c>: SrcAlpha, One, the vertex colour white, <c>SelectionMarker::CreateDecal</c> S 006b0b50).
    /// </summary>
    [Theory]
    [InlineData("forward_plus")]
    [InlineData("mobile")]
    public void WhatLiesOnTheGroundIsMixedOnDisplayValues(string renderer)
    {
        var street = ShaderSources.For("shaders/streets/street.gdshader", renderer);
        Assert.Contains("ground_over_unlit(", street);
        Assert.DoesNotContain("hint_screen_texture", street);
        Assert.Contains("(sadk_srgb_encode(src) + added)", ShaderSources.For("shaders/buildings/decal.gdshader", renderer));
        foreach (var shader in new[] { "shaders/streets/street.gdshader", "shaders/buildings/decal.gdshader", "shaders/terrain/plain.gdshader" })
        {
            var text = ShaderSources.For(shader, renderer);
            Assert.Contains("sadk_markers_shown(", text);
            Assert.Matches(@"sadk_marker_textures\s*:\s*(?!.*source_color)", text);
        }
    }

    /// <summary>
    /// The water is mixed over the ground worked out under it, in both looks and every reflection mode, without the screen; the
    /// Compatibility renderer, whose picture holds display values, blends plainly and has none of the terrain's pictures (its samplers
    /// are few), as the street there.
    /// </summary>
    [Theory]
    [InlineData("water")]
    [InlineData("water_plain")]
    [InlineData("water_ssr")]
    [InlineData("refined")]
    [InlineData("refined_plain")]
    [InlineData("refined_ssr")]
    public void TheWaterIsMixedOnDisplayValues(string shader)
    {
        var text = ShaderSources.For($"shaders/water/{shader}.gdshader", "forward_plus");
        Assert.Contains("ALPHA = water_over(", text);
        Assert.Contains("return ground_over(", text);
        if (!shader.EndsWith("_ssr", StringComparison.Ordinal)) Assert.DoesNotContain("hint_screen_texture", text);
        foreach (var plain in new[] { $"shaders/water/{shader}.gdshader", "shaders/streets/street.gdshader" })
        {
            var old = ShaderSources.For(plain, "compatibility");
            Assert.DoesNotContain("sadk_tg_pictures", old);
            Assert.DoesNotContain("ground_below(", old);
        }
    }

    /// <summary>
    /// What a terrain type shows unlit under another type's layer is data (<c>types.xml</c>): the lava, the ice and the swamp their
    /// mean glow, the ground under the water its tint; a value that is no colour is reported and left out.
    /// </summary>
    [Fact]
    public void WhatATypeShowsUnlitIsRead()
    {
        var types = Core.Game.Rendering.Terrain.TerrainTypes.Read(System.Xml.Linq.XDocument.Parse(ShaderSources.Text("shaders/terrain/types.xml")));
        Assert.Empty(types.Problems);
        foreach (int id in new[] { 2, 4, 5, 6 })
        {
            Assert.NotNull(types.Get(id)!.Glow);
            Assert.False(types.Get(id)!.Tinted);
        }
        Assert.Equal(new System.Numerics.Vector3(1, 0.4f, 0.1f), types.Get(4)!.Glow);
        Assert.Null(types.Get(0)!.Glow);
        Assert.True(types.Get(1)!.Tinted);
        var wrong = Core.Game.Rendering.Terrain.TerrainTypes.Read(System.Xml.Linq.XDocument.Parse(
            """<TerrainTypes><Type id="0" name="a" solid="a" blend="b" glow="1 2"/></TerrainTypes>"""));
        Assert.Null(wrong.Get(0)!.Glow);
        Assert.Contains(wrong.Problems, p => p.Contains("glow=", StringComparison.Ordinal));
    }

    /// <summary>
    /// No layer of the ground reads the screen back for its blend: the terrain works the ground below out from its own data.
    /// </summary>
    [Fact]
    public void TheTerrainsBlendsReadNoScreen()
    {
        foreach (var shader in ShaderSources.SpatialShaders().Where(s => s.StartsWith("shaders/terrain/", StringComparison.Ordinal) && s.EndsWith("_blend.gdshader", StringComparison.Ordinal)
                                                                         && !s.Contains("_ssr", StringComparison.Ordinal)))
            Assert.DoesNotContain("hint_screen_texture", ShaderSources.For(shader, "forward_plus"));
    }
}
