using Core.Game.Rendering;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Terrain;
using Godot;
using Sadk.Formats.Map;
using Sadk.Presentation.Rendering;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.Renderer;

/// <summary>
/// A ground decal's mesh as it is drawn (<see cref="DecalMeshes.Split"/>, renderer.md §13.1 "Ground decal"): split along
/// the terrain's triangles, so that with every vertex on the terrain level drawn under it (<c>shaders/terrain/drawn.gdshaderinc</c>,
/// <see cref="TerrainSurface.LevelHeight"/> on the CPU), the mesh lies on the drawn ground between its
/// vertices too.
/// </summary>
public sealed class DecalMeshTests(ITestOutputHelper output)
{
    static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    // a square of side s at the model's origin as two triangles, its texture coordinates 0..1 with u along +x, v along +z
    static (Vector3[] P, Vector2[] Uv, Vector3[] N) Square(float s) => (
        new[] { new Vector3(0, 0, 0), new Vector3(s, 0, 0), new Vector3(0, 0, s), new Vector3(s, 0, 0), new Vector3(s, 0, s), new Vector3(0, 0, s) },
        new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
        Enumerable.Repeat(Vector3.Up, 6).ToArray());

    static float Area(IReadOnlyList<Vector3> p)
    {
        float a = 0;
        for (int i = 0; i < p.Count; i += 3)
            a += MathF.Abs((p[i + 1].X - p[i].X) * (p[i + 2].Z - p[i].Z) - (p[i + 2].X - p[i].X) * (p[i + 1].Z - p[i].Z)) / 2;
        return a;
    }

    static Transform3D Placed(float turn, float x, float z) => new(new Basis(Vector3.Up, turn), new Vector3(x, 0, z));

    // no vertex of a mesh lies inside an edge of another of its triangles: the mesh is closed
    static void AssertClosed(Vector3[] sp)
    {
        var vertices = sp.Distinct().ToArray();
        for (int i = 0; i < sp.Length; i += 3)
            for (int e = 0; e < 3; e++)
            {
                Vector3 a = sp[i + e], b = sp[i + (e + 1) % 3];
                // where an edge runs past a lattice point the cuts lie closer together than the tolerance below
                if ((a - b).LengthSquared() < 1e-4f) continue;
                foreach (var v in vertices)
                {
                    if (v == a || v == b) continue;
                    float t = (v - a).Dot(b - a) / (b - a).LengthSquared();
                    if (t <= 1e-3f || t >= 1 - 1e-3f) continue;
                    Assert.True((a + (b - a) * t - v).Length() > 1e-4f, $"vertex {v} lies inside the edge {a} .. {b}");
                }
            }
    }

    [Theory]
    [InlineData(9f, 0f, 0f, 0f)]
    [InlineData(9f, 0.9f, 1.3f, -2.1f)]
    [InlineData(1f, 2.5f, 0.4f, 0.2f)]
    [InlineData(0.2f, 0f, 0.5f, 0.3f)]
    public void ThePiecesCoverTheSameGroundAndNoneCrossesALineOfTheLattice(float side, float turn, float x, float z)
    {
        var g = new MapGeometry(Hills(), Scaling);
        var (p, uv, n) = Square(side);
        var lattice = new DecalLattice(g, Placed(turn, x, z));
        var (sp, suv, sn) = DecalMeshes.Split(p, uv, n, lattice);
        Assert.Equal(0, sp.Length % 3);
        Assert.Equal(sp.Length, suv.Length);
        Assert.Equal(sp.Length, sn.Length);
        Assert.Equal(side * side, Area(sp), 3);
        AssertClosed(sp);
        for (int i = 0; i < sp.Length; i += 3)
        {
            var at = Enumerable.Range(i, 3).Select(k => lattice.At(sp[k])).ToArray();
            foreach (var along in new Func<(double U, double V), double>[] { c => c.U, c => c.V, c => c.U + c.V })
            {
                double low = at.Min(along), high = at.Max(along);
                Assert.True(high - Math.Floor(low + 2e-3) <= 1 + 2e-3, $"a piece from {low} to {high} lattice lines");
            }
        }
        // the square maps u along x and v along z: every vertex keeps that
        for (int i = 0; i < sp.Length; i++)
        {
            Assert.Equal(sp[i].X / side, suv[i].X, 4);
            Assert.Equal(sp[i].Z / side, suv[i].Y, 4);
            Assert.Equal(Vector3.Up, sn[i]);
        }
    }

    [Fact]
    public void TwoTrianglesCutTheirSharedEdgeAlike()
    {
        // a long thin triangle beside a small one
        var p = new[]
        {
            new Vector3(0, 0, 0), new Vector3(8, 0, 0), new Vector3(0, 0, 1),
            new Vector3(8, 0, 0), new Vector3(8.5f, 0, 1), new Vector3(0, 0, 1),
        };
        var uv = p.Select(v => new Vector2(v.X, v.Z)).ToArray();
        var (sp, _, _) = DecalMeshes.Split(p, uv, Enumerable.Repeat(Vector3.Up, 6).ToArray(),
            new DecalLattice(new MapGeometry(Hills(), Scaling), Placed(0.3f, 2.2f, 1.7f)));
        AssertClosed(sp);
        Assert.Equal(Area(p), Area(sp), 3);
    }

    /// <summary>
    /// The owners whose plots lie on the grid alike share one split mesh: a building type's on every cell; another turn or a
    /// place between the vertices has its own.
    /// </summary>
    [Fact]
    public void PlotsOnEveryCellLieOnTheGridAlike()
    {
        var g = new MapGeometry(Hills(), Scaling);
        DecalLattice Of(int x, int y, float turn, Vector3 off = default) =>
            new(g, new Transform3D(new Basis(Vector3.Up, turn), g.CellCenter(new Cell(x, y)) + off));
        var first = Of(0, 0, 0.7f);
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                Assert.Equal(first, Of(x, y, 0.7f));
        Assert.NotEqual(first, Of(0, 0, 0.8f));
        Assert.NotEqual(first, Of(0, 0, 0.7f, new Vector3(0.4f, 0, 0)));
        g.Lod = TerrainLodChain.For(TerrainDetail.VeryHigh, 50, Scaling.X, Scaling.Z);
        Assert.NotEqual(first, Of(0, 0, 0.7f));
    }

    // 8 × 8 cells of rolling hills (KeptGroundTests' ground without its levelled plot); spiky: every vertex up to 1.5 units
    // from its neighbours, as the ground of a harbour place, which nobody levels, can be
    static S2mMap Hills(bool spiky = false)
    {
        const int w = 8, h = 8;
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        var rng = new Random(5);
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++)
                m.Heights[vy * m.VertexWidth + vx] = (int)(2000 * MathF.Sin(vx * 0.37f) * MathF.Cos(vy * 0.23f)) + 40 * vx + (spiky ? rng.Next(1500) : 0);
        m.Patterns = new int[w * h];
        Array.Fill(m.Patterns, 1);
        return m;
    }

    /// <summary>
    /// A plot of 9 by 9 units split as it is drawn, every vertex on a terrain level: between its vertices it lies in the
    /// level's own triangles, on ground as sharp as a map has it, at every level of every terrain detail.
    /// </summary>
    [Theory]
    [InlineData(TerrainDetail.Faithful, false)]
    [InlineData(TerrainDetail.Faithful, true)]
    [InlineData(TerrainDetail.Low, true)]
    [InlineData(TerrainDetail.Moderate, true)]
    [InlineData(TerrainDetail.High, false)]
    [InlineData(TerrainDetail.High, true)]
    [InlineData(TerrainDetail.VeryHigh, false)]
    [InlineData(TerrainDetail.VeryHigh, true)]
    public void BetweenItsVerticesTheMeshLiesOnTheDrawnGround(TerrainDetail detail, bool spiky)
    {
        var g = new MapGeometry(Hills(spiky), Scaling);
        var s = g.Surface;
        var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z);
        g.Lod = chain;
        var (p, uv, n) = Square(9);
        var (x0, x1, z0, z1) = g.Extent;
        Span<System.Numerics.Vector2> corners = stackalloc System.Numerics.Vector2[3];
        Span<float> weights = stackalloc float[3];
        foreach (int resolution in chain.Resolutions)
        {
            var mode = resolution <= TerrainLayer.FineResolution ? SurfaceMode.Flat : chain.Mode;
            float worst = 0;
            int triangles = 0;
            float Height(Vector3 at, Span<System.Numerics.Vector2> c, Span<float> w) => s.LevelHeight(s.ToGrid(at.X, at.Z), resolution, mode, c, w);
            // the plot at three places of the ground, turned
            foreach (var (origin, turn) in new[] { (new Vector3(x0 + 6, 0, z0 + 15), 0.9f), (new Vector3((x0 + x1) / 2 - 4.5f, 0, (z0 + z1) / 2 - 4.5f), 0f), (new Vector3(x1 - 20, 0, z1 - 17), 0.3f) })
            {
                var toWorld = new Transform3D(new Basis(Vector3.Up, turn), origin);
                var (sp, _, _) = DecalMeshes.Split(p, uv, n, new DecalLattice(g, toWorld));
                triangles = sp.Length / 3;
                for (int i = 0; i < sp.Length; i += 3)
                {
                    Vector3 a = toWorld * sp[i], b = toWorld * sp[i + 1], c = toWorld * sp[i + 2];
                    float ha = Height(a, corners, weights), hb = Height(b, corners, weights), hc = Height(c, corners, weights);
                    foreach (var (wa, wb, wc) in Inside)
                    {
                        var q = a * wa + b * wb + c * wc;
                        worst = MathF.Max(worst, MathF.Abs(wa * ha + wb * hb + wc * hc - Height(q, corners, weights)));
                    }
                }
            }
            output.WriteLine($"{detail}, level {resolution}: {triangles} triangles a plot of 9 x 9, at most {worst:0.0000} from the level's surface between vertices");
            // the turn to 1/10,000 and the place to 1/1,000 of a step: a few thousandths of a unit at a spike
            Assert.True(worst < 0.01f, $"{detail}, level {resolution}: {worst} from the drawn level between the mesh's vertices");
        }
    }

    static readonly (float A, float B, float C)[] Inside =
        { (1 / 3f, 1 / 3f, 1 / 3f), (0.5f, 0.5f, 0), (0, 0.5f, 0.5f), (0.5f, 0, 0.5f), (0.7f, 0.2f, 0.1f), (0.1f, 0.7f, 0.2f), (0.2f, 0.1f, 0.7f) };

    [Theory]
    [InlineData(TerrainDetail.Faithful)]
    [InlineData(TerrainDetail.Low)]
    [InlineData(TerrainDetail.Moderate)]
    [InlineData(TerrainDetail.High)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void TheChainsGlobalCarriesItsLevels(TerrainDetail detail)
    {
        var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z);
        var v = chain.GlobalValue();
        Assert.Equal(chain.Count, v.Y);
        Assert.Equal(chain.MirrorLevel, v.Z);
        // as shaders/terrain/drawn.gdshaderinc reads it (tg_chain_resolution)
        for (int l = 0; l < chain.Count; l++) Assert.Equal(chain.Resolutions[l], (v.X >> (5 * l)) & 31);
    }
}
