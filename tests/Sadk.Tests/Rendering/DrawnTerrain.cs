using System.Numerics;
using Core.Game.Rendering.Terrain;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The terrain as drawn from a selection point: every block at the level the selector chose, its edges stitched to coarser
/// neighbours (<see cref="TerrainMesher.BuildBlock"/>), its vertices blended as the vertex shader blends them (common.gdshaderinc:
/// toward CUSTOM0.xyz by the x, z distance between CUSTOM0.w and CUSTOM1.w). The blend keeps a vertex's x, z (the coarser
/// level's position at the same lattice point), so the triangle under a point is found once per mesh.
/// </summary>
internal sealed class DrawnTerrain(TerrainMesher mesher, TerrainLodChain chain)
{
    readonly TerrainLodSelector selector = new(mesher.Grid, chain, mesher.Scales);
    readonly Dictionary<(int Block, int Level, int Stitch), TerrainBlockMesh> meshes = new();
    readonly Dictionary<(int Block, int Level, int Stitch, Vector2 Point), (int T, Vector3 W)?> hits = new();
    Vector2 eye;

    public IReadOnlyList<int> Levels => selector.Levels;

    /// <summary>
    /// Every block's stitch bits (<see cref="TerrainLodSelector.Stitch"/>).
    /// </summary>
    public IReadOnlyList<int> Stitch => selector.Stitch;

    public void Look(Vector2 at)
    {
        eye = at;
        selector.Update(at);
    }

    TerrainBlockMesh Mesh(int b)
    {
        var key = (b, selector.Levels[b], selector.Stitch[b]);
        if (!meshes.TryGetValue(key, out var m)) meshes[key] = m = mesher.BuildBlock(b, chain, key.Item2, key.Item3);
        return m;
    }

    public int Triangles(int b) => Mesh(b).Indices.Count / 3;

    // the drawn height at a point, or null when no block's triangle holds it
    public float? HeightAt(Vector2 p)
    {
        for (int b = 0; b < mesher.Grid.Count; b++)
        {
            var (min, max) = mesher.Grid.Rects[b];
            if (p.X < min.X - 2 || p.X > max.X + 2 || p.Y < min.Y - 2 || p.Y > max.Y + 2) continue;
            var key = (b, selector.Levels[b], selector.Stitch[b], p);
            if (!hits.TryGetValue(key, out var hit))
            {
                hit = Find(Mesh(b), p);
                hits[key] = hit;
            }
            if (hit is not { } h) continue;
            var mesh = Mesh(b);
            float y = 0;
            for (int k = 0; k < 3; k++)
            {
                int i = mesh.Indices[h.T + k];
                var v = mesh.Positions[i];
                if (mesh.Morph.Count > 0)
                {
                    var mo = mesh.Morph[i];
                    float m = Math.Clamp((Vector2.Distance(new Vector2(v.X, v.Z), eye) - mo.W) / MathF.Max(mesh.MorphNormal[i].W - mo.W, 1e-3f), 0, 1);
                    v = Vector3.Lerp(v, new Vector3(mo.X, mo.Y, mo.Z), m);
                }
                y += h.W[k] * v.Y;
            }
            return y;
        }
        return null;
    }

    static (int, Vector3)? Find(TerrainBlockMesh s, Vector2 p)
    {
        for (int t = 0; t < s.Indices.Count; t += 3)
        {
            Vector2 P(int k) { var v = s.Positions[s.Indices[t + k]]; return new Vector2(v.X, v.Z); }
            Vector2 a = P(0), b = P(1), c = P(2);
            float d = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
            if (MathF.Abs(d) < 1e-9f) continue;
            float wb = ((p.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (p.Y - a.Y)) / d;
            float wc = ((b.X - a.X) * (p.Y - a.Y) - (p.X - a.X) * (b.Y - a.Y)) / d;
            float wa = 1 - wb - wc;
            if (wa < -1e-4f || wb < -1e-4f || wc < -1e-4f) continue;
            return (t, new Vector3(wa, wb, wc));
        }
        return null;
    }
}
