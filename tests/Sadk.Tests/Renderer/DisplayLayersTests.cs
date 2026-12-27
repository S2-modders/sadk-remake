using System.Text;
using System.Xml.Linq;
using Core.Game.Rendering.Objects;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Presentation.Rendering;
using Xunit;

namespace Sadk.Tests.Renderer;

/// <summary>
/// What the display pass takes over from the 3D scene, without Godot (docs/remake/renderer.md §16.2): whose shader draws an
/// element when a mod changed one of its two, the shapes of a mesh in it, and the loop its particles are moved in. How it blends is
/// measured in the game (<c>core.game.displayproof</c>).
/// </summary>
public sealed class DisplayLayersTests
{
    const string Particles = "visuals/particles.xml", FxMap = "shaders/fx-map.xml";

    static string Document(string process = "p/process.gdshader", string shader = "p/scene.gdshader", string? display = "p/display.gdshader") =>
        $"""
        <ParticleLooks><Effects folder="e"/><Textures atlas="a.tga"/>
          <Shaders process="{process}"><Pass index="3" shader="{shader}"{(display is null ? "" : $" display=\"{display}\"")}/></Shaders>
        </ParticleLooks>
        """;

    static string Map(string add = "p/scene.gdshader", string display = "p/display.gdshader") =>
        $"""<ShaderMap><Fx id="doodads_shader.fx" opaque="o.gdshader" add="{add}" display="{display}"/></ShaderMap>""";

    // core.game's files with a mod's over them
    static VirtualFileSystem Files(params (string Path, string Text)[] mod)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new MemoryLayer("base:core.game", new Dictionary<string, string>
        {
            [Particles] = Document(),
            [FxMap] = Map(),
            ["p/scene.gdshader"] = "shader_type spatial;\n#include \"shared.gdshaderinc\"\n",
            ["p/shared.gdshaderinc"] = "// both\n",
            ["p/only_scene.gdshaderinc"] = "// the 3D scene's\n",
            ["p/process.gdshader"] = "shader_type particles;\n#include \"vfs://p/only_scene.gdshaderinc\"\n",
            ["p/display.gdshader"] = "shader_type canvas_item;\n#include \"vfs://p/shared.gdshaderinc\"\n#include \"vfs://shaders/sadk/display.gdshaderinc\"\n",
            ["shaders/sadk/display.gdshaderinc"] = "// the engine's\n",
        }.Select(f => KeyValuePair.Create(f.Key, Encoding.UTF8.GetBytes(f.Value)))));
        if (mod.Length > 0) vfs.Mount(new MemoryLayer("mod:glow", mod.Select(f => KeyValuePair.Create(f.Path, Encoding.UTF8.GetBytes(f.Text)))));
        return vfs;
    }

    static ParticleLooks Looks(string text) => ParticleLooks.Parse(XDocument.Parse(text));

    static string? WhyInScene(string merged, params (string, string)[] mod)
    {
        using var vfs = Files(mod);
        return Looks(merged).WhyInScene(3, ParticleLooks.Parse(DisplayShaders.Shipped(vfs, Particles)), vfs);
    }

    [Fact]
    public void AShippedPassIsDrawnInTheDisplayPass()
    {
        Assert.Null(WhyInScene(Document()));
        Assert.NotNull(WhyInScene(Document(display: null)));
    }

    [Theory]
    [InlineData("p/scene.gdshader")]
    [InlineData("p/process.gdshader")]
    [InlineData("p/only_scene.gdshaderinc")]                     // a part only the 3D scene's shaders include
    public void AModThatReplacesOnlyAShaderOfThe3DSceneGetsItDrawn(string file)
    {
        var why = WhyInScene(Document(), (file, "// the mod's\n"));
        Assert.NotNull(why);
        Assert.Contains(file, why);
        Assert.Contains("mod:glow", why);
    }

    [Theory]
    [InlineData("p/display.gdshader")]
    [InlineData("p/shared.gdshaderinc")]                         // a part both include
    [InlineData("shaders/sadk/display.gdshaderinc")]             // the engine's
    public void AModThatReplacesTheDisplayPassesShaderOrAPartOfBothIsDrawnThere(string file) =>
        Assert.Null(WhyInScene(Document(), (file, "// the mod's\n")));

    [Fact]
    public void AModThatBringsBothShadersIsDrawnInTheDisplayPass() =>
        Assert.Null(WhyInScene(Document(), ("p/scene.gdshader", "// a\n"), ("p/display.gdshader", "// b\n")));

    [Fact]
    public void AModsDocumentThatNamesOnlyAShaderOfThe3DSceneGetsItDrawn()
    {
        Assert.Contains("p/glow.gdshader", WhyInScene(Document(shader: "p/glow.gdshader"), ("p/glow.gdshader", "")));
        Assert.Contains("p/glow.gdshader", WhyInScene(Document(process: "p/glow.gdshader"), ("p/glow.gdshader", "")));
        // with one of its own beside it, the display pass draws that
        Assert.Null(WhyInScene(Document(shader: "p/glow.gdshader", display: "p/glow_display.gdshader"), ("p/glow.gdshader", ""), ("p/glow_display.gdshader", "")));
    }

    [Fact]
    public void AnAdditiveMapObjectIsDrawnByTheShaderAModChanged()
    {
        Assert.Equal("p/display.gdshader", Shown(Map()).Display);
        Assert.Null(Shown(Map(), ("p/scene.gdshader", "// the mod's\n")).Display);
        Assert.Null(Shown(Map(add: "p/glow.gdshader"), ("p/glow.gdshader", "")).Display);
        Assert.Equal("p/display.gdshader", Shown(Map(), ("p/scene.gdshader", ""), ("p/display.gdshader", "")).Display);

        static FxEntry Shown(string merged, params (string, string)[] mod)
        {
            using var vfs = Files(mod);
            var map = ShaderMap.Parse(XDocument.Parse(merged)).Overrule(vfs);
            var entry = Assert.Single(map.Entries);
            // a change of place is told
            Assert.Equal(entry.Display is null ? 1 : 0, map.Problems.Count);
            return entry;
        }
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(4096, 4096, 1)]
    [InlineData(4097, 4096, 2)]
    [InlineData(20000, 4096, 5)]
    public void AMeshOfAnySizeHasRoomInItsTexture(int shapes, int rows, int columns) => Assert.Equal((rows, columns), DisplayMesh.Layout(shapes));

    [Fact]
    public void OnlyTheEdgesOfOneTriangleAreOpen()
    {
        // a square of two triangles: the diagonal is shared, whichever way round it goes
        Vector3 a = new(0, 0, 0), b = new(1, 0, 0), c = new(1, 0, 1), d = new(0, 0, 1);
        var floats = DisplayMesh.Coloured([a, b, c, a, c, d], [.. Enumerable.Repeat(new Color(0.25f, 0.5f, 0.75f, 0.4f), 6)], 3);
        Assert.Equal(6 * DisplayMesh.Stride, floats.Length);
        // bit i: the edge across from corner i; a-c lies across from b, and from d
        Assert.Equal(0b101, (int)floats[3]);
        Assert.Equal(0b011, (int)floats[3 * DisplayMesh.Stride + 3]);
        Assert.Equal([0.25f, 0.5f, 0.75f, 0.4f], floats[4..8]);
    }

    [Fact]
    public void ALineHasItsTwoEnds()
    {
        var floats = DisplayMesh.Coloured([new(1, 2, 3), new(4, 5, 6), new(9, 9, 9)], [Colors.White, Colors.Black, Colors.White], 2);
        Assert.Equal(2 * DisplayMesh.Stride, floats.Length);
        Assert.Equal([4f, 5f, 6f, 0f, 0f, 0f, 0f, 1f], floats[DisplayMesh.Stride..]);
    }

    /// <summary>
    /// A mark's colour in the display pass looks as in the 3D scene, which mixes light: the same colour for an opaque one, and
    /// over the grounds of a map a picture near to the scene's, where the colour as it is written would be far off.
    /// </summary>
    [Theory]
    [InlineData(0.15f, 0.45f, 1f, 1f, 0.002f, 0.2f)]
    [InlineData(0.15f, 0.45f, 1f, 0.95f, 0.02f, 0.2f)]
    [InlineData(0.2f, 0.9f, 0.3f, 0.6f, 0.06f, 0.2f)]
    [InlineData(1f, 1f, 0.6f, 0.55f, 0.06f, 0.15f)]
    public void AMarksColourLooksAsInTheScene(float r, float g, float b, float a, float near, float asWritten)
    {
        var colour = new Color(r, g, b, a);
        var given = DisplayMesh.AsInTheScene(colour);
        float worst = 0, before = 0;
        for (float ground = 0.1f; ground < 0.75f; ground += 0.1f)
        {
            var light = new Color(ground, ground, ground).SrgbToLinear();
            var scene = light.Lerp(colour with { A = 1 }, a).LinearToSrgb();
            worst = Math.Max(worst, Off(given, scene));
            before = Math.Max(before, Off(colour, scene));

            float Off(Color c, Color wanted)
            {
                var got = new Color(ground, ground, ground).Lerp(c with { A = 1 }, c.A);
                return Math.Max(Math.Abs(got.R - wanted.R), Math.Max(Math.Abs(got.G - wanted.G), Math.Abs(got.B - wanted.B)));
            }
        }
        Assert.InRange(worst, 0, near);
        Assert.InRange(before, asWritten, 1);
    }

    [Fact]
    public void AFrameLoopRunsEveryPieceOnceAndAllocatesNothing()
    {
        var loop = new FrameLoop();
        var hits = new int[500];
        Action<int> body = i => Interlocked.Increment(ref hits[i]);
        for (int round = 0; round < 200; round++) loop.Run(hits.Length, body);
        Assert.All(hits, h => Assert.Equal(200, h));
        loop.Run(0, body);
        loop.Run(1, body);
        Assert.Equal(201, hits[0]);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int round = 0; round < 100; round++) loop.Run(hits.Length, body);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // begun early in the frame, finished late: the threads work in between, and what they leave is the caller's
    [Fact]
    public void AFrameLoopThatIsStartedIsDoneWhenItIsFinished()
    {
        var loop = new FrameLoop();
        var ran = new int[500];
        Action<int> body = i => Interlocked.Increment(ref ran[i]);
        for (int n = 1; n <= 200; n++)
        {
            loop.Start(ran.Length, body);
            if (n % 3 == 0) Thread.SpinWait(2000);
            loop.Finish();
            Assert.All(ran, times => Assert.Equal(n, times));
        }
        // nothing to do is done
        loop.Start(0, body);
        loop.Finish();
    }

    [Fact]
    public void WhatAPieceOfAFrameLoopThrowsReachesTheCallerAndTheLoopGoesOn()
    {
        var loop = new FrameLoop();
        for (int round = 0; round < 50; round++)
        {
            int bad = round;
            Assert.Throws<InvalidOperationException>(() => loop.Run(50, i =>
            {
                if (i == bad) throw new InvalidOperationException("piece");
            }));
            int done = 0;
            loop.Run(50, _ => Interlocked.Increment(ref done));
            Assert.Equal(50, done);
        }
    }
}
