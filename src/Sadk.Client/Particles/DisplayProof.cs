using System.Globalization;
using System.Text;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Formats.Container;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The proof of the display pass (docs/remake/renderer.md §16.2) as a mode: cells with a known ground, 1, 4, 10 and 30 known
/// layers over it (a third of each cell in front of half of its layers, a third in front of all), drawn by the shaders of the
/// particles and of the additive map objects themselves through a <see cref="WorldRenderer"/>. The picture is read back without
/// and with the layers and compared pixel by pixel with the layers composed on the first picture as Direct3D 9 composes them on
/// an 8-bit target: the pixel shader's colour limited to 0..1, and the sum limited and rounded after every draw.
/// <list type="bullet">
/// <item><description><c>colours</c>: added, mixed, and both in a mixed order, through the picture settings (anti-aliasing,
/// scaling, exposure), the mirror and an attached view, beside the same layers drawn in the 3D scene; and the very first picture
/// with layers.</description></item>
/// <item><description><c>passes</c>: the six passes of <c>particle_shader.fx</c> under a sun, without and with a sphere map, near and
/// in the fog's range.</description></item>
/// <item><description><c>sheets</c>: the shader of the additive map objects, near and in the fog's range.</description></item>
/// <item><description><c>near</c>: a flat particle and a map object that pass under the eye, against the same quad in the 3D
/// scene.</description></item>
/// <item><description><c>edges</c>: thin tilted posts before layers in a scene that stands still: how much the picture changes from
/// frame to frame, beside the 3D scene.</description></item>
/// <item><description><c>moving</c>: items that change from frame to frame and from time to time, with temporal anti-aliasing
/// switched on and off while they are drawn: every picture shows what was set last.</description></item>
/// <item><description><c>garbage</c>: the bytes the main thread makes in a frame.</description></item>
/// <item><description><c>life</c>: the particles of the 3D scene's way, frame by frame, beside the original's update: over the change
/// of an hour, switched off and on, started switched off.</description></item>
/// <item><description><c>cost</c> (only when it is asked for): the time of the main thread and of the graphics card for fires and
/// smoke, in both ways.</description></item>
/// </list>
/// It prints a table, writes it to <c>log</c> with a last line PASSED or FAILED, and ends with exit code 0 or 1.
/// <code><![CDATA[
/// --quit "--emit=core.game.displayproof?log=/path/proof.txt&picture=/path/proof.png&parts=colours,edges"
/// ]]></code>
/// </summary>
[Mode("core.game.displayproof")]
public sealed class DisplayProofMode(ModContext ctx) : Mode<DisplayProofParams>
{
    DisplayProof? view;

    protected override object? Enter(DisplayProofParams p) => view = new DisplayProof(new RenderContext(ctx), p);
}

/// <summary>
/// The display proof's parameters (<see cref="DisplayProofMode"/>).
/// </summary>
public sealed record DisplayProofParams(string? Log = null, string? Picture = null, string Parts = "colours,passes,sheets,near,edges,moving,garbage,life");

/// <summary>
/// The view of <see cref="DisplayProofMode"/>.
/// </summary>
public sealed partial class DisplayProof : Node3D
{
    const int Columns = 12, Rows = 6;
    const float Cell = 8, FirstZ = 0.1f, StepZ = 0.02f, PostZ = 1, EyeZ = 110;
    static readonly Vector3[] Grounds = [new(0.12f, 0.12f, 0.13f), new(0.40f, 0.45f, 0.28f), new(0.80f, 0.76f, 0.66f)];
    static readonly string[] GroundNames = ["dark", "mid", "bright"];

    // the pass of an additive map object, beside the six of the particles
    const int Sheet = 6;

    readonly record struct Layer(int Pass, Vector4 Colour, float Z);
    readonly record struct ProofCell(string Kind, int Ground, Vector2 Centre, Layer[] Layers);

    // what every layer is drawn with: the one texel of its texture, the sphere map's, the light, the fog
    sealed record Look(Vector4 Texel, Vector4 Normal, Vector3 Ambient, Vector3 Light, Vector3 LightDirection, float Exposure = 1, (float Start, float End)? Fog = null)
    {
        public static Look Plain => new(Vector4.One, new Vector4(0, 0, 0, 1), Vector3.One, Vector3.Zero, Vector3.Down);
    }

    sealed partial class ProofRenderer(RenderContext rc, RenderSettings s) : WorldRenderer("core.game.displayproof", rc, s, 100)
    {
        public void ShowNothing()
        {
            foreach (var _ in ShowLayersStepwise()) { }
        }
    }

    readonly DisplayProofParams p = null!;
    readonly RenderSettings settings = new();
    readonly ProofRenderer renderer = null!;
    readonly ParticleEffects effects = null!;
    readonly RenderContext rc = null!;
    readonly List<ProofCell> cells = new();
    readonly StringBuilder text = new();
    readonly Rid fan;
    readonly List<DisplayItem> items = new();
    readonly List<Material> kept = new();
    readonly Node3D stage = new() { Name = "Stage" }, scene = new() { Name = "Layers" };
    Look look = Look.Plain;
    bool failed;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public DisplayProof() { }

    public DisplayProof(RenderContext rc, DisplayProofParams p)
    {
        this.p = p;
        this.rc = rc;
        effects = new ParticleEffects(rc);
        fan = ParticleField.MakeFan();
        settings.Shadows = false;
        settings.ReflectionScale = 1;
        Plain();
        renderer = new ProofRenderer(rc, settings);
        AddChild(renderer);
        AddChild(stage);
        AddChild(scene);
        Front();
    }

    void Plain()
    {
        (settings.ScreenSpaceAA, settings.Msaa, settings.Taa, settings.Upscaler, settings.RenderScale, settings.Fog) =
            (ScreenSpaceAA.Off, MsaaLevel.Off, false, Upscaler.Bilinear, 1, FogMode.Off);
    }

    void Front()
    {
        renderer.Camera.Transform = new Transform3D(Basis.Identity, new Vector3(0, 0, EyeZ));
        renderer.SetView(Vector3.Zero, EyeZ);
    }

    public override void _Ready() => Run();

    async void Run()
    {
        try
        {
            renderer.ShowNothing();
            var window = GetViewport().GetTexture();
            Line($"renderer {RenderingServer.GetCurrentRenderingMethod()} on {RenderingServer.GetVideoAdapterName()}, {window.GetWidth()} x {window.GetHeight()}, display pass {(renderer.Display is null ? "no" : "yes")}");
            // the loading panel fades over the first pictures
            await ToSignal(GetTree().CreateTimer(3), SceneTreeTimer.SignalName.Timeout);
            var parts = p.Parts.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                Line($"{part}:");
                switch (part)
                {
                    case "colours": await Colours(); break;
                    case "passes": await Passes(); break;
                    case "sheets": await Sheets(); break;
                    case "near": await Near(); break;
                    case "edges": await Edges(); break;
                    case "moving": await Moving(); break;
                    case "garbage": await Garbage(); break;
                    case "life": await Life(); break;
                    case "cost": await Cost(); break;
                    default: Fail($"no part {part}"); break;
                }
                NoLayers();
                NoStage();
            }
        }
        catch (Exception e) { Fail(e.ToString()); }
        NoLayers();
        RenderingServer.FreeRid(fan);
        foreach (var l in effects.Log) Line("log: " + l);
        Line(failed ? "FAILED" : "PASSED");
        if (p.Log is { } log) System.IO.File.WriteAllText(log, text.ToString());
        GetTree().Quit(failed ? 1 : 0);
    }

    void Line(string line)
    {
        text.AppendLine(line);
        GD.Print("PROOF ", line);
    }

    void Fail(string line)
    {
        failed = true;
        Line("FAILED: " + line);
    }

    void Shine(Look with)
    {
        look = with;
        renderer.Environment.SetLightDirection(with.LightDirection);
        renderer.Environment.SetLight(new WorldLight(with.Light, with.Ambient, 1, Vector3.Zero, with.Fog?.Start ?? 0, with.Fog?.End ?? 0));
        renderer.Environment.SetExtras(Vector4.Zero, with.Exposure, 0);
        settings.Fog = with.Fog is null ? FogMode.Off : FogMode.Fixed;
        settings.NotifyChanged();
    }

    // cells of `kinds` beside one another, each a set of passes and a number of layers, over the three grounds twice
    void MakeCells(params (string Name, int[] Passes, int Count)[] kinds)
    {
        cells.Clear();
        var random = new ParkMiller(20081226);
        float Unit() => random.Next() % 1000001 / 1000000f;
        // the vertex colours of the original are 8 bit
        float Byte(float lo, float hi) => MathF.Round((lo + (hi - lo) * Unit()) * 255) / 255;
        for (int row = 0; row < Rows; row++)
            for (int column = 0; column < kinds.Length; column++)
            {
                var (name, passes, count) = kinds[column];
                bool same = row < 3 && passes is [3];       // the lantern's flame of the tester's picture, over and over
                var layers = new Layer[count];
                for (int i = 0; i < count; i++)
                {
                    int pass = passes[(int)(Unit() * 0.999f * passes.Length)];
                    var c = same ? new Vector4(63 / 255f, 47 / 255f, 16 / 255f, 1)
                        : pass == 3 ? new Vector4(Byte(0, 0.5f), Byte(0, 0.4f), Byte(0, 0.3f), Byte(0.2f, 1))
                        : new Vector4(Byte(0, 1), Byte(0, 1), Byte(0, 1), pass == 5 ? Byte(0.3f, 1) : Byte(0.05f, 0.6f));
                    layers[i] = new Layer(pass, c, FirstZ + i * StepZ);
                }
                cells.Add(new ProofCell(name, row % 3, new Vector2((column - (kinds.Length - 1) / 2f) * Cell, (row - (Rows - 1) / 2f) * Cell), layers));
            }
    }

    // the grounds and, in each cell, a post in front of half of its layers (left) and one in front of all (right)
    void MakeStage()
    {
        NoStage();
        foreach (var c in cells)
        {
            Solid(Grounds[c.Ground], c.Centre, new Vector2(Cell, Cell), 0);
            Solid(new Vector3(0.78f, 0.12f, 0.12f), c.Centre + new Vector2(-Cell / 4, -Cell / 4), new Vector2(Cell / 2, Cell / 2), HalfZ(c));
            Solid(new Vector3(0.12f, 0.20f, 0.78f), c.Centre + new Vector2(Cell / 4, -Cell / 4), new Vector2(Cell / 2, Cell / 2), PostZ);
        }
    }

    Shader? solid;

    MeshInstance3D Solid(Vector3 colour, Vector2 at, Vector2 size, float z, float turn = 0)
    {
        solid ??= new Shader
        {
            Code = """
                shader_type spatial;
                render_mode unshaded, cull_disabled, fog_disabled, shadows_disabled;
                uniform vec3 colour;
                void fragment() { ALBEDO = mix(pow((colour + 0.055) / 1.055, vec3(2.4)), colour / 12.92, lessThan(colour, vec3(0.04045))); }
                """,
        };
        var m = new ShaderMaterial { Shader = solid };
        m.SetShaderParameter("colour", colour);
        var quad = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = size, Material = m }, Transform = new Transform3D(new Basis(Vector3.Forward, turn), new Vector3(at.X, at.Y, z)),
        };
        stage.AddChild(quad);
        return quad;
    }

    void NoStage()
    {
        foreach (var n in stage.GetChildren())
        {
            stage.RemoveChild(n);
            n.QueueFree();
        }
    }

    static float HalfZ(ProofCell c) => FirstZ + (c.Layers.Length / 2 - 0.5f) * StepZ;

    static ImageTexture Texel(Vector4 of)
    {
        var one = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        one.Fill(new Color(of.X, of.Y, of.Z, of.W));
        return ImageTexture.CreateFromImage(one);
    }

    // a pass's shader with the look's texel for the atlas
    ShaderMaterial Material(int pass, bool display)
    {
        var path = display ? effects.Looks.DisplayShader(pass) : effects.Looks.PassShader(pass);
        var m = new ShaderMaterial { Shader = effects.Shader(path!) };
        m.SetShaderParameter("atlas", Texel(look.Texel));
        if (look.Normal != Look.Plain.Normal) m.SetShaderParameter("sphere_normal", Texel(look.Normal));
        if (display) m.SetShaderParameter("emitters", (table ??= MakeTable()).Texture);
        return m;
    }

    // every layer of every cell in one draw, k by k, as ParticleBodies.Write hands them over
    void InDisplay(Func<Rid, Rid, DisplayItem> add)
    {
        var floats = new List<float>();
        for (int k = 0; cells.Any(c => k < c.Layers.Length); k++)
            foreach (var c in cells)
                if (k < c.Layers.Length) floats.AddRange(Floats(new Vector3(c.Centre.X, c.Centre.Y, c.Layers[k].Z), Cell, c.Layers[k].Colour, c.Layers[k].Pass));
        var m = Material(0, true);
        kept.Add(m);
        var item = add(fan, m.GetRid());
        item.Cover([new Aabb(new Vector3(-Columns * Cell, -Rows * Cell, 0), new Vector3(2 * Columns * Cell, 2 * Rows * Cell, 2))]);
        item.Set(floats.ToArray(), floats.Count / ParticleBodies.Stride);
        items.Add(item);
    }

    void InDisplay()
    {
        if (renderer.Display is { } display) InDisplay((mesh, material) => display.Add(mesh, material, 0, RenderLayers.Particles, stride: ParticleBodies.Stride));
    }

    EmitterTable? table;

    // a row for each pass, facing the camera and flat, all with the whole texture
    static EmitterTable MakeTable()
    {
        var made = new EmitterTable();
        made.Room(2 * Sheet);
        for (int row = 0; row < 2 * Sheet; row++) made.Set(row, 1, new Vector4(0, 0, 1, 1), 1, row / 2, row % 2 == 1, VolumeBottom, VolumeHeight);
        made.Upload();
        return made;
    }

    static float[] Floats(Vector3 at, float size, Vector4 c, int pass, bool flat = false)
    {
        var floats = new float[ParticleBodies.Stride];
        ParticleBodies.Put(System.Runtime.InteropServices.MemoryMarshal.Cast<float, Vector4>(floats.AsSpan()), at, size, 0, c, 2 * pass + (flat ? 1 : 0), 0);
        return floats;
    }

    // the same in the 3D scene, as the particles are drawn there, in a fixed order by their priority
    void InScene()
    {
        int order = 0;
        for (int k = 0; cells.Any(c => k < c.Layers.Length); k++)
            foreach (var pass in cells.Where(c => k < c.Layers.Length).GroupBy(c => c.Layers[k].Pass))
            {
                var m = Material(pass.Key, false);
                m.RenderPriority = Math.Min(order++, 127);
                var quads = pass.Select(c => (new Vector3(c.Centre.X, c.Centre.Y, c.Layers[k].Z), c.Layers[k].Colour)).ToList();
                scene.AddChild(new MultiMeshInstance3D { Multimesh = Many(quads, Cell, m), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            }
    }

    static MultiMesh Many(List<(Vector3 At, Vector4 Colour)> quads, float size, Material m)
    {
        var many = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true,
            Mesh = new QuadMesh { Size = Vector2.One, Material = m }, InstanceCount = quads.Count,
        };
        for (int i = 0; i < quads.Count; i++)
        {
            var (at, c) = quads[i];
            many.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.One * size), at));
            many.SetInstanceColor(i, new Color(c.X, c.Y, c.Z, c.W));
        }
        return many;
    }

    void NoLayers()
    {
        foreach (var i in items) i.Free();
        items.Clear();
        foreach (var n in scene.GetChildren())
        {
            scene.RemoveChild(n);
            n.QueueFree();
        }
    }

    async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    static Image Read(Viewport from)
    {
        var image = from.GetTexture().GetImage();
        image.Convert(Image.Format.Rgb8);
        return image;
    }

    async Task<Image> Picture(Func<Viewport> from)
    {
        // temporal anti-aliasing settles over some frames
        await Frames(24);
        return Read(from());
    }

    void Save(Image picture, string name)
    {
        if (p.Picture is { } file) picture.SavePng(file.Replace(".png", $"-{name}.png".Replace(" ", "").Replace("'", "")));
    }

    // how many layers lie over one another, and of which passes
    static readonly int[] Depths = [1, 4, 10, 30];
    static readonly (string Name, int[] Passes)[] Mixtures = [("add", [3]), ("mix", [0]), ("both", [3, 0])];

    async Task Colours()
    {
        MakeCells([.. Mixtures.SelectMany(k => Depths.Select(n => (k.Name, k.Passes, n)))]);
        MakeStage();
        var configs = new (string Name, Action<RenderSettings> Set, float Exposure)[]
        {
            ("no anti-aliasing", _ => { }, 1), ("FXAA", s => s.ScreenSpaceAA = ScreenSpaceAA.Fxaa, 1),
            ("SMAA", s => s.ScreenSpaceAA = ScreenSpaceAA.Smaa, 1), ("MSAA 2x", s => s.Msaa = MsaaLevel.X2, 1),
            ("MSAA 4x", s => s.Msaa = MsaaLevel.X4, 1), ("MSAA 8x", s => s.Msaa = MsaaLevel.X8, 1), ("TAA", s => s.Taa = true, 1),
            ("scale 0.67", s => s.RenderScale = 0.67f, 1), ("scale 0.5", s => s.RenderScale = 0.5f, 1), ("scale 1.5", s => s.RenderScale = 1.5f, 1),
            ("FSR 0.67", s => (s.Upscaler, s.RenderScale) = (Upscaler.Fsr, 0.67f), 1),
            ("FSR2 0.67", s => (s.Upscaler, s.RenderScale) = (Upscaler.Fsr2, 0.67f), 1),
            ("MSAA 4x + FXAA + scale 0.67", s => (s.Msaa, s.ScreenSpaceAA, s.RenderScale) = (MsaaLevel.X4, ScreenSpaceAA.Fxaa, 0.67f), 1),
            ("MSAA 4x + TAA", s => (s.Msaa, s.Taa) = (MsaaLevel.X4, true), 1),
            ("exposure 1.4", _ => { }, 1.4f), ("exposure 0.7", _ => { }, 0.7f),
        };
        Line("config | way | pixels | exact % | within 1 % | mean error | largest error (of 255)");
        var view = renderer.Camera;
        foreach (var (name, set, exposure) in configs)
        {
            Plain();
            set(settings);
            Shine(Look.Plain with { Exposure = exposure });
            bool first = name == configs[0].Name;
            await Compare(name, "display pass", InDisplay, GetViewport, w => view.UnprojectPosition(w), first || exposure != 1, 1);
            if (name is "no anti-aliasing" or "MSAA 4x") await Compare(name, "3D scene", InScene, GetViewport, w => view.UnprojectPosition(w), first);
        }
        Plain();
        Shine(Look.Plain);
        // the mirror about the eye's own height: the whole wall upside down
        renderer.Environment.MirrorPlaneY = 0;
        renderer.Mirror.Set(this, [new Aabb(new Vector3(-50, -30, -1), new Vector3(100, 60, 10))]);
        var mirror = renderer.Environment.Mirror;
        await Compare("the mirror's picture", "display pass", InDisplay, () => mirror, w =>
        {
            var clip = mirror.Projection * mirror.View * new Vector4(w.X, w.Y, w.Z, 1);
            return new Vector2(0.5f + 0.5f * clip.X / clip.W, 0.5f - 0.5f * clip.Y / clip.W) * mirror.Size;
        }, false, 1);
        renderer.Mirror.Clear();
        if (renderer.Display is not { } display) return;

        // an attached view, drawn once each time it is asked: the shared items, then an item of its own
        var small = new SubViewport { Size = new Vector2I(1000, 520), RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        var eye = new Camera3D { Transform = view.Transform, Fov = view.Fov, KeepAspect = view.KeepAspect, Near = view.Near, Far = view.Far, CullMask = view.CullMask, Environment = view.Environment };
        small.AddChild(eye);
        AddChild(small);
        var other = display.Attach(small, eye);
        foreach (bool own in new[] { false, true })
            foreach (var msaa in new[] { Viewport.Msaa.Disabled, Viewport.Msaa.Msaa4X })
            {
                small.Msaa3D = msaa;
                await Compare($"an attached view{(own ? "'s own item" : "")}{(msaa == Viewport.Msaa.Disabled ? "" : ", MSAA 4x")}", "display pass",
                    own ? () => InDisplay((mesh, material) => other.Add(mesh, material, 0, ParticleBodies.Stride)) : InDisplay, () => small, w => eye.UnprojectPosition(w), false, 1, other.Draw);
            }
        NoLayers();
        RemoveChild(small);
        small.QueueFree();
        await FirstPicture();
    }

    // the first picture with layers after a rest without any, and the first ones of another size, beside the settled ones
    async Task FirstPicture()
    {
        foreach (var (name, msaa, start) in new (string, MsaaLevel, Action)[]
                 {
                     ("after a rest", MsaaLevel.Off, () => { }), ("after a rest, MSAA 4x", MsaaLevel.X4, () => { }),
                     ("after another render scale", MsaaLevel.Off, () => { settings.RenderScale = 0.67f; settings.NotifyChanged(); }),
                 })
        {
            Plain();
            settings.Msaa = msaa;
            settings.NotifyChanged();
            NoLayers();
            await Frames(10);
            start();
            InDisplay();
            await Frames(1);
            var first = Read(GetViewport());
            var (changed, _, largest) = Difference(first, await Picture(GetViewport));
            Line($"the first picture {name}: {changed} pixels unlike the settled one, by {largest}");
            if (changed > 0) Fail("the first picture differs");
        }
        Plain();
        settings.NotifyChanged();
    }

    // pixels whose largest channel changed by more than 2, by more than 32, and the largest change
    static (int Changed, int Jumped, int Largest) Difference(Image a, Image b)
    {
        var (x, y) = (a.GetData(), b.GetData());
        if (x.Length != y.Length) return (int.MaxValue, int.MaxValue, 255);
        int changed = 0, jumped = 0, largest = 0;
        for (int i = 0; i + 2 < x.Length; i += 3)
        {
            int d = Math.Max(Math.Abs(x[i] - y[i]), Math.Max(Math.Abs(x[i + 1] - y[i + 1]), Math.Abs(x[i + 2] - y[i + 2])));
            if (d > 2) changed++;
            if (d > 32) jumped++;
            largest = Math.Max(largest, d);
        }
        return (changed, jumped, largest);
    }

    async Task Compare(string name, string way, Action draw, Func<Viewport> from, Func<Vector3, Vector2> project, bool detail, int allowed = 255, Action? ask = null)
    {
        NoLayers();
        ask?.Invoke();
        var before = await Picture(from);
        draw();
        ask?.Invoke();
        var after = await Picture(from);
        Save(after, $"{name}-{way}");
        var sum = new Error();
        var groups = new SortedDictionary<string, Error>();
        foreach (var c in cells)
        {
            string key = $"{c.Kind} {c.Layers.Length,2}";
            var one = groups.TryGetValue(key, out var g) ? g : groups[key] = new Error();
            foreach (var (offset, size, z) in new[]
                     {
                         (new Vector2(0, Cell / 4), new Vector2(Cell, Cell / 2), 0f), (new Vector2(-Cell / 4, -Cell / 4), new Vector2(Cell / 2, Cell / 2), HalfZ(c)),
                         (new Vector2(Cell / 4, -Cell / 4), new Vector2(Cell / 2, Cell / 2), PostZ),
                     })
            {
                // the inside of the region on the screen: its edges are the scene's anti-aliasing
                var centre = c.Centre + offset;
                var (low, high) = (centre - size * 0.35f, centre + size * 0.35f);
                var a = project(new Vector3(low.X, low.Y, z));
                var b = project(new Vector3(high.X, high.Y, z));
                for (int y = (int)MathF.Ceiling(MathF.Min(a.Y, b.Y)); y < (int)MathF.Max(a.Y, b.Y); y++)
                    for (int x = (int)MathF.Ceiling(MathF.Min(a.X, b.X)); x < (int)MathF.Max(a.X, b.X); x++)
                    {
                        if (x < 0 || y < 0 || x >= after.GetWidth() || y >= after.GetHeight()) continue;
                        // where the pixel's centre looks at the layers, for the light that depends on the place
                        var part = (new Vector2(x + 0.5f, y + 0.5f) - a) / (b - a);
                        var want = Direct3D9(before.GetPixel(x, y), c, z, low + (high - low) * part);
                        var got = after.GetPixel(x, y);
                        for (int channel = 0; channel < 3; channel++)
                        {
                            int off = Math.Abs((int)MathF.Round(got[channel] * 255) - want[channel]);
                            sum.Count(off);
                            one.Count(off);
                        }
                    }
            }
        }
        Line($"{name} | {way} | {sum}");
        if (sum.Largest > allowed) Fail($"{name}: an error of {sum.Largest}, {allowed} allowed");
        if (!detail && sum.Largest <= allowed) return;
        foreach (var (kind, e) in groups) Line($"    {kind} | {way} | {e}");
        foreach (var c in cells.GroupBy(c => (c.Kind, c.Layers.Length, c.Ground)).Select(g => g.First()).Where(c => c.Layers.Length >= 10))
        {
            var at = project(new Vector3(c.Centre.X, c.Centre.Y + Cell / 4, 0));
            var want = Direct3D9(before.GetPixelv((Vector2I)at), c, 0, c.Centre + new Vector2(0, Cell / 4));
            var (g, got) = (before.GetPixelv((Vector2I)at), after.GetPixelv((Vector2I)at));
            Line($"    {c.Kind} {c.Layers.Length} on {GroundNames[c.Ground]} {Rgb(g)}: want {want[0]} {want[1]} {want[2]}, got {Rgb(got)}");
        }

        static string Rgb(Color c) => $"{MathF.Round(c.R * 255)} {MathF.Round(c.G * 255)} {MathF.Round(c.B * 255)}";
    }

    // The layers in front of `z` composed on the ground as Direct3D 9 does on an 8-bit target: SrcAlpha / InvSrcAlpha or One / One
    // of the pixel shader's colour, the sum limited to 0..1 and rounded to 8 bits after every draw.
    int[] Direct3D9(Color ground, ProofCell cell, float z, Vector2 at)
    {
        int[] d = [(int)MathF.Round(ground.R * 255), (int)MathF.Round(ground.G * 255), (int)MathF.Round(ground.B * 255)];
        foreach (var l in cell.Layers)
        {
            if (l.Z < z || Shaded(l, new Vector3(cell.Centre.X, cell.Centre.Y, l.Z), new Vector3(at.X, at.Y, l.Z)) is not { } s) continue;
            for (int i = 0; i < 3; i++)
            {
                double sum = s.Alpha is { } a ? Exposed(s.Rgb[i], look.Exposure) * a + d[i] / 255.0 * (1 - a)
                    : Exposed(s.Rgb[i] * s.Weight, look.Exposure) + d[i] / 255.0;
                d[i] = (int)Math.Floor(Math.Clamp(sum, 0, 1) * 255 + 0.5);
            }
        }
        return d;
    }

    // a display colour under the tone mapper's exposure
    static double Exposed(double c, double exposure)
    {
        if (exposure == 1) return c;
        double linear = (c < 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)) * exposure;
        return Math.Clamp(linear < 0.0031308 ? linear * 12.92 : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055, 0, 1);
    }

    sealed class Error
    {
        long count, exact, near, total;

        public int Largest { get; private set; }

        public void Count(int off)
        {
            count++;
            if (off == 0) exact++;
            if (off <= 1) near++;
            total += off;
            Largest = Math.Max(Largest, off);
        }

        public override string ToString() => count == 0 ? "no pixels" : string.Create(CultureInfo.InvariantCulture,
            $"{count / 3} | {100.0 * exact / count:0.00} | {100.0 * near / count:0.00} | {(double)total / count:0.000} | {Largest}");
    }
}
