using Sadk.Tests.Base;
using Core.Game.Rendering.Terrain;
using Sadk.Formats.Map;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The terrain's surface gives the same ground however it is read: by one reader after the other or by many workers at once (the
/// first of which makes the smooth normals), and after a height change as a surface of the new heights.
/// </summary>
public class TerrainDeterminismTests
{
    static TerrainMesher Mesher(S2mMap m) => new(m, TestMaps.Scaling, []);

    static string Digest(TerrainBlockMesh b)
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        void All<T>(List<T> values) where T : unmanaged =>
            sha.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(values)));
        All(b.Positions);
        All(b.Normals);
        All(b.Morph);
        All(b.MorphNormal);
        All(b.Indices);
        return System.Convert.ToHexString(sha.GetHashAndReset());
    }

    [Heavy]
    [Theory]
    [InlineData(TerrainDetail.Faithful)]
    [InlineData(TerrainDetail.Moderate)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void BlocksAreTheSameInSequenceAndInParallel(TerrainDetail detail)
    {
        var map = TestMaps.Ground(48, 48, TestMaps.Hills);
        var chain = TerrainLodChain.For(detail, 50, TestMaps.Scaling.X, TestMaps.Scaling.Z);
        var a = Mesher(map);
        var jobs = Enumerable.Range(0, a.Grid.Count).SelectMany(b => Enumerable.Range(0, chain.Count).Select(l => (b, l))).ToArray();
        var seq = jobs.ToDictionary(j => j, j => Digest(a.BuildBlock(j.b, chain, j.l)));
        for (int run = 0; run < 3; run++)
        {
            var m = Mesher(map);
            var par = new System.Collections.Concurrent.ConcurrentDictionary<(int, int), string>();
            Parallel.ForEach(jobs.Reverse(), j => par[j] = Digest(m.BuildBlock(j.b, chain, j.l)));
            var differing = jobs.Where(j => par[j] != seq[j]).ToArray();
            Assert.True(differing.Length == 0, $"run {run}: {differing.Length} of {jobs.Length} blocks differ, e.g. {string.Join(", ", differing.Take(5))}");
        }
    }

    [Heavy]
    [Theory]
    [InlineData(TerrainDetail.Faithful)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void AnUpdatedSurfaceGivesTheBlocksOfAFreshOne(TerrainDetail detail)
    {
        var map = TestMaps.Ground(48, 48, TestMaps.Hills);
        var chain = TerrainLodChain.For(detail, 50, TestMaps.Scaling.X, TestMaps.Scaling.Z);
        var a = Mesher(map);
        var jobs = Enumerable.Range(0, a.Grid.Count).SelectMany(b => Enumerable.Range(0, chain.Count).Select(l => (b, l))).ToArray();
        foreach (var j in jobs) a.BuildBlock(j.b, chain, j.l);      // the lazy smooth normals made before the change
        // a crater: the heights of a rectangle lowered
        var heights = (int[])map.Heights.Clone();
        int x0 = 60, y0 = 70, x1 = 75, y1 = 84;
        for (int vy = y0; vy <= y1; vy++)
            for (int vx = x0; vx <= x1; vx++) heights[vy * map.VertexWidth + vx] -= 3000;
        a.Surface.UpdateHeights(heights, x0, y0, x1, y1);
        var fresh = TestMaps.Ground(48, 48, TestMaps.Hills);
        fresh.Heights = heights;
        var b2 = Mesher(fresh);
        var differing = jobs.Where(j => Digest(a.BuildBlock(j.b, chain, j.l)) != Digest(b2.BuildBlock(j.b, chain, j.l))).ToArray();
        Assert.True(differing.Length == 0, $"{differing.Length} of {jobs.Length} blocks differ from a fresh build, e.g. {string.Join(", ", differing.Take(8))}");
    }
}
