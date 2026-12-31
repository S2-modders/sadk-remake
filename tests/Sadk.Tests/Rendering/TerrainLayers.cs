using Core.Game.Rendering.Terrain;
using Sadk.Formats.Map;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The layers a map's cell triangles draw, worked out per block as <see cref="TerrainGpu"/> does.
/// </summary>
static class TerrainLayers
{
    /// <summary>
    /// A cell triangle with its layers in drawing order, whose patterns are the map's ids.
    /// </summary>
    public sealed record Triangle(int Block, Cell[] Corners, TerrainMesher.Layer[] Layers);

    /// <summary>
    /// Every triangle of the map, block by block; each pattern has a transition mask.
    /// </summary>
    public static List<Triangle> OfMap(TerrainMesher mesher, S2mMap m)
    {
        var ids = m.Patterns.Distinct().ToList();
        var dense = ids.Select((id, d) => (id, d)).ToDictionary(p => p.id, p => p.d);
        var records = ids.Select(id => mesher.Records.GetValueOrDefault(id)).ToList();
        int[] rank = records.Select(r => r?.Rank ?? -1).ToArray(), order = records.Select(r => r?.Order ?? -1).ToArray();
        var mask = Enumerable.Repeat(true, ids.Count).ToArray();
        int At(Cell c) => dense[m.Patterns[m.CellIndex(c.X, c.Y)]];
        var list = new List<Triangle>();
        var found = new TerrainMesher.Layer[TerrainMesher.MaxLayers];
        for (int b = 0; b < mesher.Grid.Count; b++)
        {
            var (x0, y0, x1, y1) = mesher.CellRect(b);
            int low = int.MaxValue;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++) low = Math.Min(low, rank[At(new Cell(x, y))]);
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                    for (int t = 0; t < 2; t++)
                    {
                        var c = TerrainMesher.Triangle(x, y, t);
                        int n = TerrainMesher.LayersOf(At(c[0]), At(c[1]), At(c[2]), low, rank, order, mask, found);
                        list.Add(new Triangle(b, c, found[..n].Select(l => l with { Pattern = ids[l.Pattern] }).ToArray()));
                    }
        }
        return list;
    }
}
