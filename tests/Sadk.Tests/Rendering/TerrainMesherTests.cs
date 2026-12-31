using Sadk.Tests.Base;
using System.Numerics;
using System.Xml.Linq;
using Core.Game.Rendering.Terrain;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Sadk.Tests.Rendering;

/// <summary>
/// core.game's terrain mesher (docs/remake/renderer.md §10.1) on small made-up maps.
/// </summary>
public class TerrainMesherTests
{
    static S2mMap Map(int w, int h, Func<int, int, int> pattern, Func<int, int, int>? height = null)
    {
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w, VertexHeight = 4 * h };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++) m.Heights[vy * m.VertexWidth + vx] = height?.Invoke(vx, vy) ?? 0;
        m.Patterns = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) m.Patterns[y * w + x] = pattern(x, y);
        return m;
    }

    static TerrainPattern Pattern(string name, int rank, string? alias = null) => new() { Name = name, Rank = rank, Alias = alias };

    static TerrainMesher Mesher(S2mMap m, params (int Id, TerrainPattern? P)[] patterns)
    {
        // every id a pattern property, its pattern the one named by its gfx name (CTerrainPatternManager::Init S 006bb3a0)
        var defs = patterns.Where(p => p.P is not null).Select(p => p.P!).Distinct().ToList();
        return new TerrainMesher(m, TestMaps.Scaling, TerrainMesher.BuildRecords(patterns.Select(p => (p.Id, p.P?.Name)), defs));
    }

    static WaterPreset Water() => new()
    {
        Name = "test", ShallowColor = new[] { 0f, 0.8f, 0.5f }, DeepColor = new[] { 0f, 0f, 0.1f },
        WaterColor = new[] { 0.3f, 0.5f, 0.7f }, WaveColor = new[] { 1f, 1f, 1f }, Opacity = new[] { 0.6f, 1f },
        ReflectionNoise = new[] { 1f, 1f }, ReflectionFactor = 0.8f,
    };

    static TerrainLodChain Faithful => TerrainLodChain.For(TerrainDetail.Faithful, 50, TestMaps.Scaling.X, TestMaps.Scaling.Z);

    static List<TerrainLayers.Triangle> Layers(TerrainMesher mesher, S2mMap m) => TerrainLayers.OfMap(mesher, m);

    [Theory]
    [InlineData(0, 4)]      // level 0: a cell triangle's edges split four times (the original's 15 vertices, 16 triangles)
    [InlineData(1, 2)]      // level 1: twice (6 and 4)
    [InlineData(2, 1)]      // level 2: the corners
    public void TheOriginalsLevelsSplitACellTriangleFourTwoAndOneTimes(int level, int splits)
    {
        var m = Map(8, 8, (_, _) => 1, (vx, vy) => vx * 37 + vy * 11);
        var mesher = Mesher(m, (1, Pattern("low", 0)));
        var block = mesher.BuildBlock(0, Faithful, level);
        // 4 x 4 cell quads of two triangles, which share their vertices
        Assert.Equal(4 * 4 * 2 * splits * splits * 3, block.Indices.Count);
        Assert.Equal((4 * splits + 1) * (4 * splits + 1), block.Positions.Count);
        // every vertex of a faithful level is a sample vertex of the fine grid, at its sample's height
        foreach (var v in block.Positions)
        {
            var g = mesher.Surface.ToGrid(v.X, v.Z);
            int vy = (int)MathF.Round(g.Y), vx = (int)MathF.Round(g.X - 0.5f * (vy & 1));
            Assert.Equal(mesher.Surface.Sample(vx, vy), v.Y, 4);
        }
    }

    [Fact]
    public void OnePatternIsDrawnSolidEverywhere()
    {
        var m = Map(8, 8, (_, _) => 7);
        var layers = Layers(Mesher(m, (7, Pattern("grass", 0))), m);
        // every cell quad between the outermost samples: (w - 1) x (h - 1) quads, 2 triangles
        Assert.Equal(7 * 7 * 2, layers.Count);
        Assert.All(layers, t => Assert.Equal(new TerrainMesher.Layer(7, 0, 0), Assert.Single(t.Layers)));
    }

    [Fact]
    public void AHigherPatternInOneCellIsBlendedOverTheSixTrianglesAroundIt()
    {
        // pattern 2 (rank 1) in cell (3, 3) of pattern 1 (rank 0): it holds one corner of the six triangles around the cell
        var m = Map(8, 8, (x, y) => x == 3 && y == 3 ? 2 : 1);
        var layers = Layers(Mesher(m, (1, Pattern("low", 0)), (2, Pattern("high", 1))), m);
        // the low pattern is solid under it: every triangle of the map
        Assert.All(layers, t => Assert.Equal((1, 0), (t.Layers[0].Pattern, t.Layers[0].Kind)));
        var blended = layers.Where(t => t.Layers.Length > 1).ToList();
        Assert.Equal(6, blended.Count);
        // the mask is the one for one corner, centred on the cell
        Assert.All(blended, t => Assert.Equal(new TerrainMesher.Layer(2, 1, Array.IndexOf(t.Corners, new Cell(3, 3))), Assert.Single(t.Layers[1..])));
    }

    [Fact]
    public void ALowerPatternInOneCellIsDrawnSolidAndNotBlended()
    {
        // the cell's pattern ranks below its neighbours: its triangles are solid for it, the neighbour blends over it with the
        // mask for two corners, centred on the cell
        var m = Map(8, 8, (x, y) => x == 3 && y == 3 ? 1 : 2);
        var layers = Layers(Mesher(m, (1, Pattern("low", 0)), (2, Pattern("high", 1))), m);
        var around = layers.Where(t => t.Corners.Contains(new Cell(3, 3))).ToList();
        Assert.Equal(6, around.Count);
        Assert.All(around, t => Assert.Equal([new(1, 0, 0), new(2, 2, Array.IndexOf(t.Corners, new Cell(3, 3)))], t.Layers));
        Assert.All(layers.Except(around), t => Assert.Equal(2, Assert.Single(t.Layers).Pattern));
    }

    [Fact]
    public void APatternWithoutDefinitionHasNoRecordAndIsBlendedNowhere()
    {
        var m = Map(8, 8, (x, _) => x < 4 ? 1 : 9);
        var mesher = Mesher(m, (1, Pattern("grass", 0)), (9, null));
        Assert.DoesNotContain(9, mesher.Records.Keys);
        // below every rank: the solid layer wherever it holds a corner, which draws nothing (TerrainGpu)
        Assert.All(Layers(mesher, m), t =>
        {
            Assert.Equal(t.Corners.Any(c => c.X >= 4) ? 9 : 1, t.Layers[0].Pattern);
            Assert.DoesNotContain(t.Layers[1..], l => l.Pattern == 9);
        });
    }

    [Fact]
    public void OfEqualRanksTheLastRecordIsSolidAndAPatternWithoutAMaskIsNotBlended()
    {
        // patterns 1 and 2 of one rank under 3; dense tables as the game hands them over
        int[] rank = [9, 0, 0, 1], order = [9, 0, 1, 2];
        var found = new TerrainMesher.Layer[TerrainMesher.MaxLayers];
        Assert.Equal(2, TerrainMesher.LayersOf(1, 2, 3, 0, rank, order, [true, true, true, true], found));
        Assert.Equal([new(2, 0, 0), new(3, 1, 2)], found[..2]);
        Assert.Equal(1, TerrainMesher.LayersOf(1, 2, 3, 0, rank, order, [true, true, true, false], found));
        // above the block's lowest rank the solid pattern is blended too, in record order: four layers at most
        Assert.Equal(4, TerrainMesher.LayersOf(3, 2, 1, -1, rank, order, [true, true, true, true], found));
        Assert.Equal([new(2, 0, 0), new(1, 1, 2), new(2, 1, 1), new(3, 1, 0)], found);
    }

    [Fact]
    public void FrontFacesAreClockwiseSeenFromAbove()
    {
        var m = Map(8, 8, (_, _) => 1, (vx, vy) => (vx * 37 + vy * 11) % 500);
        var mesher = Mesher(m, (1, Pattern("a", 0)));
        for (int block = 0; block < mesher.Grid.Count; block++)
        {
            var s = mesher.BuildBlock(block, Faithful, 0);
            for (int i = 0; i < s.Indices.Count; i += 3)
            {
                Vector3 a = s.Positions[s.Indices[i]], b = s.Positions[s.Indices[i + 1]], c = s.Positions[s.Indices[i + 2]];
                Assert.True(Vector3.Cross(b - a, c - a).Y < 0);
            }
        }
    }

    [Theory]
    [InlineData(34, 20, 9, 5)]
    [InlineData(33, 21, 8, 5)]      // 33 cells: a ninth column would hold only the outermost sample points
    [InlineData(2, 2, 1, 1)]
    public void TheBlocksHoldTheCellQuads(int w, int h, int columns, int rows) =>
        Assert.Equal((columns, rows), TerrainMesher.BlockCounts(w, h));

    [Fact]
    public void RecordsAreThePatternPropertiesBasesByRankThenAliasesByIdNotByFirstUse()
    {
        // first use by the map: 5 (alias), 1 (rank 5), 4 (alias), 2 (rank 2); property 6 the map does not use
        var m = Map(8, 8, (x, _) => x < 2 ? 5 : x < 4 ? 1 : x < 6 ? 4 : 2);
        var mesher = Mesher(m, (1, Pattern("p5", 5)), (2, Pattern("p2", 2)), (5, Pattern("alias5", 0, alias: "p2")),
            (4, Pattern("alias4", 1, alias: "p5")), (6, Pattern("unused", 3)));
        // CTerrainPatternManager::Init S 006bb3a0: bases 2 (rank 2), 6 (rank 3), 1 (rank 5); then the aliases in id order
        Assert.Equal(0, mesher.Records[2].Order);
        Assert.Equal(1, mesher.Records[6].Order);
        Assert.Equal(2, mesher.Records[1].Order);
        Assert.Equal(3, mesher.Records[4].Order);
        Assert.Equal(4, mesher.Records[5].Order);
        Assert.Equal("p5", mesher.Records[4].TextureSource!.Name);
    }

    [Fact]
    public void AChangedCellBelongsToEveryBlockItIsACellOf()
    {
        var mesher = Mesher(Map(12, 12, (_, _) => 1), (1, Pattern("grass", 0)));
        for (int y = 0; y < 12; y++)
            for (int x = 0; x < 12; x++)
            {
                var (bx0, by0, bx1, by1) = mesher.BlocksHolding(x, y, x, y);
                for (int b = 0; b < mesher.Grid.Count; b++)
                {
                    var r = mesher.CellRect(b);
                    int bx = b % mesher.Grid.Columns, by = b / mesher.Grid.Columns;
                    Assert.Equal(x >= r.X0 && x <= r.X1 && y >= r.Y0 && y <= r.Y1, bx >= bx0 && bx <= bx1 && by >= by0 && by <= by1);
                }
            }
    }

    [Fact]
    public void AnAliasWithoutARecordOfItsTargetGetsNoRecord()
    {
        var m = Map(8, 8, (x, _) => x < 4 ? 1 : 2);
        var mesher = Mesher(m, (1, Pattern("grass", 0)), (2, Pattern("lonely", 1, alias: "missing")));
        Assert.DoesNotContain(2, mesher.Records.Keys);
    }

    [Fact]
    public void TheGroundIsTintedInTheWaterPresetsColours()
    {
        var mesher = Mesher(Map(8, 8, (_, _) => 1), (1, Pattern("ground", 0)));
        Assert.False(mesher.TintColours.Tinted);
        mesher.SetWater(Water());
        Assert.Equal((true, new Vector3(0, 0.8f, 0.5f), new Vector3(0, 0, 0.1f)), mesher.TintColours);
        mesher.SetWater(null);
        Assert.False(mesher.TintColours.Tinted);
    }

    [Fact]
    public void TheTypeTableReadsItsEntriesAndNamesWhatItCannotRead()
    {
        var doc = XDocument.Parse("""
            <TerrainTypes>
              <Type id="0" name="plain" solid="a.gdshader" blend="a_blend.gdshader"/>
              <Type id="6" name="ice" solid="i.gdshader" blend="i_blend.gdshader" mirror="true"/>
              <Type id="2" name="swamp" solid="s.gdshader" blend="s_blend.gdshader" environmentCube="true"/>
              <Type id="x" solid="b.gdshader" blend="b.gdshader"/>
              <Type id="7" solid="c.gdshader"/>
            </TerrainTypes>
            """);
        var t = TerrainTypes.Read(doc);
        Assert.Equal(new[] { 0, 2, 6 }, t.ById.Keys.Order());
        Assert.True(t.Get(6)!.Mirror);
        Assert.True(t.Get(2)!.EnvironmentCube);
        Assert.False(t.Get(0)!.Mirror || t.Get(0)!.EnvironmentCube);
        Assert.Null(t.Get(7));
        Assert.Equal(2, t.Problems.Count);
        Assert.Single(TerrainTypes.Read(null).Problems);
    }

    [Theory]
    [InlineData(TerrainDetail.Low)]
    [InlineData(TerrainDetail.Moderate)]
    [InlineData(TerrainDetail.High)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void EveryPointHasOnePositionAndOneBlendInAllItsBlocks(TerrainDetail detail)
    {
        // wherever vertices of blocks meet, at the edges toward finer or coarser neighbours too, they have one height and, where
        // they move, one blend target and one blend range
        var m = Map(40, 40, (_, _) => 1,
            (vx, vy) => (int)(2000 * MathF.Sin(vx * 0.37f) * MathF.Cos(vy * 0.23f)) + (vx % 7 == 0 ? 1500 : 0));
        var mesher = Mesher(m, (1, Pattern("low", 0)));
        var chain = TerrainLodChain.For(detail, 50, 1.5f, 1.2990375f);
        var grid = mesher.Grid;
        var failures = new List<string>();
        foreach (var eye in new[] { grid.Centres[grid.Count / 2], grid.Centres[0], grid.Centres[grid.Count / 3 + 3] })
        {
            var selector = new TerrainLodSelector(grid, chain);
            selector.Update(eye);
            var seen = new Dictionary<(long, long), (Vector3 P, Vector4 Morph)>();
            for (int b = 0; b < grid.Count; b++)
            {
                var s = mesher.BuildBlock(b, chain, selector.Levels[b], selector.Stitch[b]);
                for (int i = 0; i < s.Positions.Count; i++)
                {
                    var p = s.Positions[i];
                    var morph = s.Morph[i];
                    var key = ((long)MathF.Round(p.X * 512), (long)MathF.Round(p.Z * 512));
                    if (!seen.TryGetValue(key, out var o)) { seen[key] = (p, morph); continue; }
                    // a vertex whose target is itself (a coarser level's own vertex) does not move: its range does not matter
                    bool moves = Vector3.Distance(new Vector3(morph.X, morph.Y, morph.Z), p) > 1e-4f
                                 || Vector3.Distance(new Vector3(o.Morph.X, o.Morph.Y, o.Morph.Z), o.P) > 1e-4f;
                    if (MathF.Abs(o.P.Y - p.Y) > 1e-4f || (moves && Vector4.Distance(o.Morph, morph) > 1e-3f))
                        failures.Add($"eye {eye}: ({p.X:0.###}, {p.Z:0.###}) {o.P.Y} {o.Morph} against {p.Y} {morph}");
                }
            }
        }
        Assert.True(failures.Count == 0, $"{failures.Count} points differ, e.g.\n" + string.Join("\n", failures.Take(5)));
    }
}
