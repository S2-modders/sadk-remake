using Core.Game.Rendering.Objects;
using Godot;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The passes of <c>particle_shader.fx</c> and the additive map objects in the proof, and what the original's shaders make of a
/// layer (sadk-resurrected docs/sim/particles.md §3.11; <c>doodads_shader.fx</c>).
/// </summary>
public sealed partial class DisplayProof
{
    // the emitter's box of the volume pass
    const float VolumeBottom = -30, VolumeHeight = 70;

    // the shipped sun of the day (daytimes.xml: heading 55, elevation 50), as it travels in the original's axes
    static readonly Look Sun = new(new Vector4(204, 153, 102, 179) / 255, new Vector4(0, 0, 0, 1), new Vector3(0.6f, 0.5f, 0.6f), new Vector3(0.9375f, 0.898f, 0.781f),
        new Vector3(-0.3687f, -0.7660f, 0.5265f).Normalized());

    // the original's pixel of a layer: its colour, and its alpha where it is mixed or its weight where it is added; null: discarded
    (Vector3 Rgb, double? Alpha, double Weight)? Shaded(in Layer l, Vector3 middle, Vector3 at)
    {
        var t = look.Texel;
        var texel = new Vector3(t.X, t.Y, t.Z);
        // FillVertices S 004f0530, RenderPerInstance S 006b8600: the squared distance from the eye to the middle
        double fade = 1;
        if (look.Fog is { } fog)
            fade = 1 - (middle.DistanceSquaredTo(new Vector3(0, 0, EyeZ)) - fog.Start * (double)fog.Start) / (fog.End * (double)fog.End - fog.Start * (double)fog.Start);
        if (l.Pass == Sheet)
        {
            // ambient + direct light on the vertex, both limited; the light's direction in Godot's axes against the quad's normal
            var direct = Limit(look.Light * Math.Clamp(look.LightDirection.Z, 0, 1));
            return (Limit(texel * (look.Ambient + direct)), null, t.W * Math.Clamp(fade, 0, 1));
        }
        // the D3DCOLOR of the vertex S 004a8380
        var rgb = new Vector3(l.Colour.X, l.Colour.Y, l.Colour.Z);
        double a = Math.Floor(Math.Clamp(l.Colour.W * fade, 0, 1) * 255 + 0.5) / 255;
        var tint = Limit((look.Ambient + look.Light) * rgb);
        switch (l.Pass)
        {
            case 0: return (tint * texel, a * t.W, 1);
            case 3: return (rgb * texel * (float)a, null, 1);
            case 4: return (Limit(Lit(Normal(texel).Dot(-look.LightDirection)) * rgb), a, 1);
            case 5: return a * t.W < 128 / 255.0 ? null : (tint * texel, 1, 1);
        }
        // the light toward the sun in the camera's axes, which are the world's here
        var light = new Vector3(-look.LightDirection.X, -look.LightDirection.Y, look.LightDirection.Z);
        float dot = Normal(new Vector3(look.Normal.X, look.Normal.Y, look.Normal.Z)).Dot(light) * look.Normal.W;
        if (l.Pass == 2)
        {
            var n = new Vector3(at.X, at.Y - VolumeBottom / VolumeHeight, -at.Z).Normalized();
            float w = 1 - MathF.Abs(at.Y - VolumeBottom) / (2 * VolumeHeight);
            dot += w * (n.Dot(-look.LightDirection) - dot);
        }
        return (Limit(rgb * texel * Lit(dot)), a * t.W, 1);

        static Vector3 Normal(Vector3 texel) => 2 * texel - Vector3.One;
        static Vector3 Limit(Vector3 c) => c.Clamp(Vector3.Zero, Vector3.One);
        Vector3 Lit(float f) => look.Light * Math.Clamp(f, 0, 1) + look.Ambient;
    }

    // the techniques of particle_shader.fx by their pass
    static readonly string[] PassNames = ["flat", "spherical", "volume", "additive", "flatnormal", "alphatest"];

    async Task Passes()
    {
        MakeCells([.. PassNames.SelectMany((name, pass) => Depths.Where(n => n is 1 or 10).Select(n => (name, new[] { pass }, n)))]);
        MakeStage();
        Plain();
        Line("light | way | pixels | exact % | within 1 % | mean error | largest error (of 255)");
        foreach (var (name, with) in new[]
                 {
                     ("a sun", Sun), ("a sun and a sphere map", Sun with { Normal = new Vector4(150, 210, 230, 255) / 255 }),
                     // the eye is 110 from the wall: in the middle of the range, and the corners farther
                     ("in the fog", Sun with { Fog = (90, 130) }), ("under exposure 1.4", Sun with { Exposure = 1.4f }),
                 })
        {
            Shine(with);
            await Compare(name, "display pass", InDisplay, GetViewport, w => renderer.Camera.UnprojectPosition(w), false, 1);
        }
        // one layer in the 3D scene: the passes there have the original's colour too, but not its blending
        Shine(Sun);
        await Compare("a sun", "3D scene", InScene, GetViewport, w => renderer.Camera.UnprojectPosition(w), true);
    }

    async Task Sheets()
    {
        if (renderer.Display is not { } display) return;
        MakeCells([.. Depths.Select(n => ("sheet", new[] { Sheet }, n))]);
        MakeStage();
        Plain();
        var element = ShaderMap.Of(rc).Find("doodads_shader.fx", null);
        if (element?.Display is not { } path)
        {
            Fail("doodads_shader.fx has no display shader");
            return;
        }
        // (unit instances: the original's light takes the normal as the object's matrix leaves it, with its scale)
        using var plane = new QuadMesh { Size = new Vector2(Cell, Cell) };
        var mesh = new DisplayMesh(plane.GetMeshArrays());
        Line("light | way | pixels | exact % | within 1 % | mean error | largest error (of 255)");
        foreach (var (name, with) in new[]
                 {
                     // a fog sheet's texels are faint
                     ("faint sheets", Sun with { Texel = new Vector4(180, 200, 220, 20) / 255 }), ("strong sheets", Sun with { Texel = new Vector4(255, 240, 200, 200) / 255 }),
                     ("sheets in the fog", Sun with { Texel = new Vector4(180, 200, 220, 60) / 255, Fog = (90, 130) }),
                     ("sheets under exposure 1.4", Sun with { Texel = new Vector4(180, 200, 220, 60) / 255, Exposure = 1.4f }),
                 })
        {
            Shine(with);
            await Compare(name, "display pass", () =>
            {
                var m = new ShaderMaterial { Shader = effects.Shader(path) };
                m.SetShaderParameter("display_mesh", mesh.Data);
                m.SetShaderParameter("albedo_tex", Texel(with.Texel));
                kept.Add(m);
                var floats = new List<float>();
                foreach (var c in cells)
                    foreach (var l in c.Layers)
                        floats.AddRange([1, 0, 0, c.Centre.X, 0, 1, 0, c.Centre.Y, 0, 0, 1, l.Z, 0, 0, 0, 0]);
                var item = display.Add(mesh.Mesh, m.GetRid(), DrawOrder.DisplaySheets, RenderLayers.Objects);
                item.Set(floats.ToArray(), floats.Count / DisplayItem.Stride);
                items.Add(item);
            }, GetViewport, w => renderer.Camera.UnprojectPosition(w), false, 1);
        }
        NoLayers();
        mesh.Free();
    }

    // Of the 1,440,000 of a picture: a held depth that is taken for another at a post's edge. One or two are seen with temporal
    // anti-aliasing, where the 3D scene has hundreds to thousands; with MSAA beside it that scene has next to none either.
    const int FewPixels = 8;

    // Thin tilted posts before layers in a scene that stands still. Temporal anti-aliasing draws it a part of a pixel beside the
    // last frame every time: a layer compared with that frame's depth jumps at every silhouette.
    async Task Edges()
    {
        cells.Clear();
        NoStage();
        Solid(Grounds[1], Vector2.Zero, new Vector2(120, 70), -2);
        for (int i = 0; i < 24; i++) Solid(new Vector3(0.12f, 0.20f, 0.25f), new Vector2(-44 + i * 3.8f, 0), new Vector2(0.5f, 40), 2, 0.2f + i * 0.05f);
        for (int x = -4; x <= 4; x++)
            for (int y = -2; y <= 2; y++)
                cells.Add(new ProofCell("edge", 0, new Vector2(x, y) * Cell, [.. Enumerable.Range(0, 10).Select(k => new Layer(3, new Vector4(63, 47, 16, 255) / 255, k * 0.05f))]));
        Line("config | way | pixels that change by more than 2 in a frame, mean and worst | by more than 32, worst | largest change");
        foreach (var (name, set) in new (string, Action<RenderSettings>)[]
                 {
                     ("no anti-aliasing", _ => { }), ("TAA", s => s.Taa = true), ("FSR2 0.67", s => (s.Upscaler, s.RenderScale) = (Upscaler.Fsr2, 0.67f)),
                     ("FSR2 0.5", s => (s.Upscaler, s.RenderScale) = (Upscaler.Fsr2, 0.5f)), ("MSAA 4x", s => s.Msaa = MsaaLevel.X4),
                     ("MSAA 4x + TAA", s => (s.Msaa, s.Taa) = (MsaaLevel.X4, true)), ("scale 0.5", s => s.RenderScale = 0.5f),
                 })
        {
            Plain();
            set(settings);
            Shine(Look.Plain);
            int[] jumps = [0, 0];
            foreach (bool display in new[] { true, false })
            {
                NoLayers();
                if (display) InDisplay();
                else InScene();
                await Frames(60);
                var before = Read(GetViewport());
                Save(before, $"edge-{name}-{(display ? "display" : "scene")}");
                int worst = 0, jumped = 0, largest = 0;
                long changed = 0;
                const int frames = 40;
                for (int i = 0; i < frames; i++)
                {
                    await Frames(1);
                    var now = Read(GetViewport());
                    var (c, j, l) = Difference(before, now);
                    (changed, worst, jumped, largest) = (changed + c, Math.Max(worst, c), Math.Max(jumped, j), Math.Max(largest, l));
                    before = now;
                }
                Line($"{name} | {(display ? "display pass" : "3D scene")} | {changed / frames}, {worst} | {jumped} | {largest}");
                jumps[display ? 0 : 1] = jumped;
            }
            if (jumps[0] > Math.Max(jumps[1], FewPixels)) Fail($"{name}: {jumps[0]} pixels jump at the silhouettes, {jumps[1]} in the 3D scene");
        }
        Plain();
        settings.NotifyChanged();
    }
}
