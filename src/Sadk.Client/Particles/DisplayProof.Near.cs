using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The near plane in the proof: a particle that lies on the ground and an additive map object, both passing under the eye, leave
/// on the picture what the graphics card leaves of the same quad in the 3D scene.
/// </summary>
public sealed partial class DisplayProof
{
    async Task Near()
    {
        if (renderer.Display is not { } display) return;
        if (ShaderMap.Of(rc).Find("doodads_shader.fx", null)?.Display is not { } path)
        {
            Fail("doodads_shader.fx has no display shader");
            return;
        }
        const float size = 40;
        var middle = new Vector3(4, -3, EyeZ);
        var lying = new Transform3D(new Basis(Vector3.Right, -Mathf.Pi / 2), middle);
        cells.Clear();
        NoStage();
        Plain();
        Shine(Look.Plain);
        Solid(Grounds[0], Vector2.Zero, new Vector2(400, 300), 0);
        var quad = Solid(Vector3.One, Vector2.Zero, new Vector2(size, size), 0);
        quad.Transform = lying;
        using var plane = new QuadMesh { Size = new Vector2(size, size) };
        var mesh = new DisplayMesh(plane.GetMeshArrays());
        var (camera, usual) = (renderer.Camera, renderer.Camera.Near);
        Line("near plane | eye | way | pixels of the quad | unlike the 3D scene's | more than an edge of them");
        foreach (float near in new[] { 1, 0.05f })
            foreach (var (name, turn) in new[] { ("level", new Vector3()), ("down 30", new Vector3(-30, 0, 0)), ("down 20, turned 35, rolled 25", new Vector3(-20, 35, 25)) })
            {
                camera.Near = near;
                camera.Transform = new Transform3D(Basis.FromEuler(turn * (Mathf.Pi / 180)), new Vector3(0, 0, EyeZ));
                NoLayers();
                quad.Visible = false;
                var before = await Picture(GetViewport);
                quad.Visible = true;
                var want = Covered(before, await Picture(GetViewport));
                quad.Visible = false;
                foreach (bool sheet in new[] { false, true })
                {
                    NoLayers();
                    if (sheet)
                    {
                        var m = new ShaderMaterial { Shader = effects.Shader(path) };
                        m.SetShaderParameter("display_mesh", mesh.Data);
                        m.SetShaderParameter("albedo_tex", Texel(Vector4.One));
                        var b = lying.Basis;
                        Item(mesh.Mesh, m, [b.X.X, b.Y.X, b.Z.X, middle.X, b.X.Y, b.Y.Y, b.Z.Y, middle.Y, b.X.Z, b.Y.Z, b.Z.Z, middle.Z, 0, 0, 0, 0]);
                    }
                    else
                    {
                        Item(fan, Material(3, true), Floats(middle, size, Vector4.One, 3, flat: true));
                    }
                    var picture = await Picture(GetViewport);
                    Save(picture, $"near {near} {name} {(sheet ? "map object" : "particle")}");
                    var got = Covered(before, picture);
                    var (count, unlike, thick) = (0, 0, 0);
                    for (int y = 0; y < got.GetLength(1); y++)
                        for (int x = 0; x < got.GetLength(0); x++)
                        {
                            if (want[x, y]) count++;
                            if (got[x, y] == want[x, y]) continue;
                            unlike++;
                            if (Whole(got, want, x, y)) thick++;
                        }
                    Line($"{near} | {name} | {(sheet ? "map object" : "flat particle")} | {count} | {unlike} | {thick}");
                    if (count == 0 || thick > 0) Fail($"near {near}, {name}: the near plane leaves another shape than in the 3D scene");
                }
            }
        NoLayers();
        mesh.Free();
        camera.Near = usual;
        Front();

        void Item(Rid of, ShaderMaterial m, float[] floats)
        {
            kept.Add(m);
            var item = display.Add(of, m.GetRid(), DrawOrder.DisplaySheets, RenderLayers.Particles, stride: floats.Length);
            item.Set(floats, 1);
            items.Add(item);
        }

        // whether every pixel around this one differs too: more than the edge of a shape
        static bool Whole(bool[,] a, bool[,] b, int x, int y)
        {
            for (int i = Math.Max(0, x - 1); i <= Math.Min(a.GetLength(0) - 1, x + 1); i++)
                for (int j = Math.Max(0, y - 1); j <= Math.Min(a.GetLength(1) - 1, y + 1); j++)
                    if (a[i, j] == b[i, j]) return false;
            return true;
        }
    }

    // the pixels a white shape covers of a dark picture
    static bool[,] Covered(Image before, Image after)
    {
        var (a, b, w, h) = (before.GetData(), after.GetData(), after.GetWidth(), after.GetHeight());
        var covered = new bool[w, h];
        for (int i = 0; i < w * h; i++) covered[i % w, i / w] = b[3 * i] - a[3 * i] > 64;
        return covered;
    }
}
