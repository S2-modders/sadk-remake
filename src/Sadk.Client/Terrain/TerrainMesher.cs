using System.Numerics;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// One terrain pattern record (the original's <c>TerrainPatternRecord</c>, 0x18 bytes): a map pattern id with the
/// <c>&lt;Pattern&gt;</c> it draws with. <see cref="TerrainMesher.BuildRecords"/> makes them as
/// <c>CTerrainPatternManager::Init</c> S 006bb3a0 does, from every pattern property, whether the map uses it or not.
/// </summary>
public sealed class TerrainRecord
{
    /// <summary>
    /// The pattern (<c>terrain_static_data.xml</c>; the record's <c>+0x00</c> holds its index, <c>patternIdx</c>, S 006bb524), or
    /// null when its type cannot be drawn: its cells are not drawn.
    /// </summary>
    public TerrainPattern? Pattern { get; init; }

    /// <summary>
    /// The map's pattern id (a <c>pa_*</c> property id; <c>+0x04</c>, S 006bb521).
    /// </summary>
    public int MapPatternId { get; init; }

    /// <summary>
    /// The pattern whose textures it uses: an alias's base record's pattern (<c>baseRecordIdx</c>, <c>+0x08</c>), or itself.
    /// </summary>
    public TerrainPattern? TextureSource { get; init; }

    /// <summary>
    /// The blend rank: the pattern's registration index (<c>def+0</c>, <c>TerrainPatterns_RegisterFromXml</c> S 006bade0); -1
    /// without a pattern.
    /// </summary>
    public int Rank => Pattern?.Rank ?? -1;

    /// <summary>
    /// The record's index, which is the draw order of the blend layers (<c>RenderTransitionLayers</c> S 006bbeb0 draws the
    /// records in index order): the patterns without an alias by rank (the original's swap sort), then the aliases in
    /// ascending signed property id [known] S 006bb3a0 (<see cref="TerrainPatternRecords"/>).
    /// </summary>
    public int Order { get; init; }
}

/// <summary>
/// The ground one block draws at one level (renderer.md §10.3), in Godot's axes (the original's z negated): the lattice of its
/// cell triangles, each point one vertex.
/// </summary>
public sealed class TerrainBlockMesh
{
    public List<Vector3> Positions { get; } = new();
    public List<Vector3> Normals { get; } = new();

    /// <summary>
    /// For the refined levels: the vertex's position one level coarser (xyz) and the distance where it starts to blend
    /// toward it (w); empty in the faithful look, which does not blend.
    /// </summary>
    public List<Vector4> Morph { get; } = new();

    /// <summary>
    /// The coarser level's normal at the vertex (xyz, not normalised) and the distance where the blend is complete (w).
    /// </summary>
    public List<Vector4> MorphNormal { get; } = new();

    public List<int> Indices { get; } = new();

    /// <summary>
    /// The vertices on the block's edges, which the stitching to a coarser neighbour moves.
    /// </summary>
    public List<TerrainMesher.BorderVertex> Border { get; } = new();
}

/// <summary>
/// The terrain's rules, without Godot, like the original's <c>CLandscape</c> (sadk-resurrected docs/sim/rendering.md §3.3,
/// docs/remake/renderer.md §10): the pattern records, the cell triangles with the layers each draws (<see cref="LayersOf"/>) and
/// the blocks of 4 × 4 cells. The graphics processor draws them (<see cref="TerrainGpu"/>); <see cref="BuildBlock"/> gives a
/// block's ground as it is drawn there at a level (<see cref="TerrainLodChain"/>), which only sets how finely each cell triangle
/// is split: the tests' model of the drawn terrain.
/// </summary>
public sealed class TerrainMesher
{
    readonly Dictionary<int, TerrainRecord> records = new();
    // the blocks' cells: x0 .. x1, y0 .. y1 inclusive (the last ones are the next block's first)
    readonly (int X0, int Y0, int X1, int Y1)[] blocks;
    Vector3 shallow, deep;
    bool tinted;

    /// <summary>
    /// The under-water tint's colours (<see cref="SetWater"/>): whether the ground is tinted, the shallow and the deep colour.
    /// </summary>
    public (bool Tinted, Vector3 Shallow, Vector3 Deep) TintColours => (tinted, shallow, deep);

    /// <summary>
    /// The records by map pattern id; the cells of an id without one are not drawn.
    /// </summary>
    public IReadOnlyDictionary<int, TerrainRecord> Records => records;

    /// <summary>
    /// The surface the vertices are placed on.
    /// </summary>
    public TerrainSurface Surface { get; }

    /// <summary>
    /// The blocks as the level selection sees them.
    /// </summary>
    public TerrainBlockGrid Grid { get; }

    /// <summary>
    /// How far each block's bands reach (the setting <c>Terrain lod="Shape"</c>, the kept ground of every refined detail), so
    /// the refined levels' vertices blend over their blocks' own distances (<see cref="TerrainLodScales.VertexScale"/>); null:
    /// the chain's distances (the faithful look with <c>Terrain lod="Distance"</c>).
    /// </summary>
    public TerrainLodScales? Scales { get; set; }

    /// <summary>
    /// A block's cells: x0 .. x1, y0 .. y1 inclusive (the last ones are the next block's first).
    /// </summary>
    public (int X0, int Y0, int X1, int Y1) CellRect(int block) => blocks[block];

    /// <param name="map">the map</param>
    /// <param name="scaling"><c>graphics.xml &lt;Map scaling&gt;</c>: step x, height scale, step z</param>
    /// <param name="records">the pattern records in the original's order (<see cref="BuildRecords"/>)</param>
    /// <param name="surface">the map's surface when one is made already (the map geometry's), else a new one</param>
    public TerrainMesher(S2mMap map, (float X, float Height, float Z) scaling, IEnumerable<TerrainRecord> records,
        TerrainSurface? surface = null)
    {
        Surface = surface ?? new TerrainSurface(map, scaling);
        foreach (var r in records) this.records.TryAdd(r.MapPatternId, r);
        (blocks, Grid) = MakeBlocks(map.Width, map.Height);
    }

    /// <summary>
    /// The pattern records as <c>CTerrainPatternManager::Init</c> S 006bb3a0 makes them (<see cref="TerrainPatternRecords"/>):
    /// from every pattern property's id and gfx name, the patterns without an alias sorted by rank, then the aliases whose
    /// target has a record, each with its base record's pattern as its texture source; <see cref="TerrainRecord.Order"/> is
    /// the record index. A record whose pattern <c>drawable</c> refuses keeps its place and draws nothing.
    /// </summary>
    /// <param name="properties">every pattern property's id and gfx name</param>
    /// <param name="patterns">the <c>&lt;Pattern&gt;</c> definitions in registration order</param>
    /// <param name="drawable">whether a pattern can be drawn (null: every one)</param>
    public static List<TerrainRecord> BuildRecords(IEnumerable<(int Id, string? GfxName)> properties,
        IReadOnlyList<TerrainPattern> patterns, Func<TerrainPattern, bool>? drawable = null)
    {
        var built = TerrainPatternRecords.Build(properties, patterns);
        // [TODO] S 006bb3a0: a record's ground-cover layer (+0x14, GroundCover_FindLayerIndexByName for a pattern with a
        // groundCover attribute) is not carried: the ground cover renderer (rendering.md §3.6) is not built.
        var list = new List<TerrainRecord>(built.Count);
        for (int i = 0; i < built.Count; i++)
        {
            var b = built[i];
            var p = patterns[b.PatternIndex];
            bool draw = drawable?.Invoke(p) ?? true;
            list.Add(new TerrainRecord
            {
                MapPatternId = b.MapPatternId, Order = i, Pattern = draw ? p : null,
                TextureSource = draw ? b.BaseRecord >= 0 ? patterns[built[b.BaseRecord].PatternIndex] : p : null,
            });
        }
        return list;
    }

    /// <summary>
    /// The first and last column and row of the blocks holding a cell of an inclusive rectangle of cells (a block's last cells are
    /// the next one's first): those whose layers a change of the cells' patterns works out again.
    /// </summary>
    public (int X0, int Y0, int X1, int Y1) BlocksHolding(int x0, int y0, int x1, int y1)
    {
        const int b = MapGeometry.BlockCells;
        return (Math.Max(0, (x0 - 1) / b), Math.Max(0, (y0 - 1) / b), Math.Min(Grid.Columns - 1, x1 / b), Math.Min(Grid.Rows - 1, y1 / b));
    }

    /// <summary>
    /// The under-water tint's colours: the water preset's shallow and deep colours; without a preset (graphics.xml has no
    /// <c>&lt;WaterProperty&gt;</c>) the ground under water has no tint.
    /// </summary>
    public void SetWater(WaterPreset? water)
    {
        tinted = water?.ShallowColor is { Length: >= 3 } && water.DeepColor is { Length: >= 3 };
        if (!tinted) return;
        var sc = water!.ShallowColor!; var dc = water.DeepColor!;
        shallow = new Vector3(sc[0], sc[1], sc[2]);
        deep = new Vector3(dc[0], dc[1], dc[2]);
    }

    // ── Cell triangles and blocks ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The three corner cells of triangle t of quad (x, y), by row parity (tables S 007fad68 / S 007fad80).
    /// </summary>
    public static Cell[] Triangle(int x, int y, int t)
    {
        Cell c0 = new(x, y), c1 = new(x + 1, y), c2 = new(x, y + 1), c3 = new(x + 1, y + 1);
        if ((y & 1) == 0) return t == 0 ? new[] { c0, c1, c2 } : new[] { c2, c1, c3 };
        return t == 0 ? new[] { c0, c1, c3 } : new[] { c3, c2, c0 };
    }

    /// <summary>
    /// A cell's sample vertex in grid space (<see cref="TerrainSurface"/>).
    /// </summary>
    public static Vector2 Corner(Cell c) => new(4 * c.X + 2 * (c.Y & 1), 4 * c.Y);

    /// <summary>
    /// The cell whose sample vertex a grid-space point is (the inverse of <see cref="Corner"/>).
    /// </summary>
    public static Cell CellAt(Vector2 corner)
    {
        int y = (int)MathF.Round(corner.Y / 4);
        return new Cell((int)MathF.Round((corner.X - 2 * (y & 1)) / 4), y);
    }

    /// <summary>
    /// The most layers a cell triangle draws: a solid one, then a blend one for each of its three corners' patterns.
    /// </summary>
    public const int MaxLayers = 4;

    /// <summary>
    /// One layer of a cell triangle: its pattern (an index into the tables <see cref="LayersOf"/> was given), its kind (0 the
    /// solid layer, 1 a blend layer held at one corner, 2 at two) and its blend corner (0 to 2, the corner the transition mask
    /// is centred on).
    /// </summary>
    public readonly record struct Layer(int Pattern, int Kind, int Corner);

    /// <summary>
    /// The layers of a cell triangle with corner patterns <paramref name="a"/>, <paramref name="b"/>, <paramref name="c"/>
    /// (dense indices, in <see cref="Triangle"/>'s corner order) in drawing order:
    /// the solid one, the lowest rank, of equal ranks the last in record order; then a blend layer for each pattern at one or
    /// two corners whose rank is not the block's lowest and that has a transition mask, in record order, centred on the corner
    /// holding it (one corner) or the one without it (two corners). Returns their count.
    /// </summary>
    public static int LayersOf(int a, int b, int c, int blockLowest, ReadOnlySpan<int> rank, ReadOnlySpan<int> order, ReadOnlySpan<bool> hasMask,
        Span<Layer> layers)
    {
        int solid = a;
        if (rank[b] < rank[solid] || (rank[b] == rank[solid] && order[b] > order[solid])) solid = b;
        if (rank[c] < rank[solid] || (rank[c] == rank[solid] && order[c] > order[solid])) solid = c;
        layers[0] = new Layer(solid, 0, 0);
        int count = 1;
        Span<int> corners = stackalloc int[] { a, b, c };
        Span<int> dp = stackalloc int[3];
        Span<int> dn = stackalloc int[3];
        int nd = 0;
        foreach (int p in corners)
        {
            int at = dp[..nd].IndexOf(p);
            if (at >= 0) { dn[at]++; continue; }
            dp[nd] = p; dn[nd] = 1; nd++;
        }
        for (int i = 1; i < nd; i++)
            for (int j = i; j > 0 && order[dp[j]] < order[dp[j - 1]]; j--)
            {
                (dp[j], dp[j - 1]) = (dp[j - 1], dp[j]);
                (dn[j], dn[j - 1]) = (dn[j - 1], dn[j]);
            }
        for (int d = 0; d < nd; d++)
        {
            if (dn[d] == 3 || rank[dp[d]] == blockLowest || !hasMask[dp[d]]) continue;
            int corner = 0;
            for (int k = 0; k < 3; k++)
                if ((corners[k] == dp[d]) == (dn[d] == 1)) corner = k;
            layers[count++] = new Layer(dp[d], dn[d], corner);
        }
        return count;
    }

    // the blocks of 4 x 4 cells that hold triangles: (W - 1 + 3) / 4 across, (H - 1 + 3) / 4 down. The original makes
    // ceil(W / 4) x ceil(H / 4) terrain cells (CTerrainCellMgr::CreateTerrainCells S 006b73b0, cell size 4 at S 00881e7c,
    // as the water's blocks, WaterMesher.BlockCount); with W = 4k + 1 its last column starts at the last vertex, x0 = x1 =
    // W - 1 with an overhang of 4, and TerrainCell::BuildPatches S 006b6840 walks x0 <= x < x1, so that cell has no patches
    // (the overhang only widens its box): the same triangles
    /// <summary>
    /// The terrain blocks of a map of <paramref name="width"/> × <paramref name="height"/> cells: <see cref="MapGeometry.BlockCells"/>
    /// cell quads per block along each axis, the last ones holding what is left.
    /// </summary>
    public static (int Columns, int Rows) BlockCounts(int width, int height)
    {
        const int b = MapGeometry.BlockCells;
        return (Math.Max(1, (width - 1 + b - 1) / b), Math.Max(1, (height - 1 + b - 1) / b));
    }

    ((int, int, int, int)[], TerrainBlockGrid) MakeBlocks(int W, int H)
    {
        const int b = MapGeometry.BlockCells;
        var (columns, rows) = BlockCounts(W, H);
        var list = new (int, int, int, int)[columns * rows];
        var centres = new Vector2[list.Length];
        var rects = new (Vector2, Vector2)[list.Length];
        for (int by = 0; by < rows; by++)
            for (int bx = 0; bx < columns; bx++)
            {
                int x0 = bx * b, y0 = by * b, x1 = Math.Min(x0 + b, W - 1), y1 = Math.Min(y0 + b, H - 1);
                list[by * columns + bx] = (x0, y0, x1, y1);
                var min = new Vector2(float.MaxValue); var max = new Vector2(float.MinValue);
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                        for (int t = 0; t < 2; t++)
                            foreach (var cc in Triangle(x, y, t))
                            {
                                var g = Corner(cc);
                                var xz = new Vector2(Surface.X(g.X), Surface.Z(g.Y));
                                min = Vector2.Min(min, xz); max = Vector2.Max(max, xz);
                            }
                if (min.X > max.X) { min = max = Vector2.Zero; }
                centres[by * columns + bx] = (min + max) / 2;
                rects[by * columns + bx] = (min, max);
            }
        return (list, new TerrainBlockGrid(columns, rows, centres, rects));
    }

    /// <summary>
    /// The blocks whose drawn geometry reads the surface inside an inclusive rectangle of grid vertices: those whose cell
    /// triangles' lattice points (from the first cell's sample vertex to the last one's, odd rows' half step included) overlap
    /// it (renderer.md §10.6).
    /// </summary>
    public IEnumerable<int> BlocksTouching(int vx0, int vy0, int vx1, int vy1)
    {
        var (c0, c1) = Run(true, vx0, vx1, open: false);
        var (r0, r1) = Run(false, vy0, vy1, open: false);
        return Blocks(c0, c1, r0, r1);
    }

    // the blocks of the columns c0 .. c1 - 1 and the rows r0 .. r1 - 1, row by row: the order of the blocks' array
    IEnumerable<int> Blocks(int c0, int c1, int r0, int r1)
    {
        for (int row = r0; row < r1; row++)
            for (int column = c0; column < c1; column++)
                yield return row * Grid.Columns + column;
    }

    /// <summary>
    /// The columns (<paramref name="alongX"/>) or rows whose blocks' lattice overlaps <paramref name="lo"/> .. <paramref name="hi"/>
    /// along that axis, as first and end: a block overlaps a rectangle when its column and its row do, since its lattice is its
    /// column's along x and its row's along z (the blocks lie row by row). A block's lattice start and
    /// end grow with its column and row, so those that lie wholly before make a run at the start and those wholly after one at
    /// the end; a walk along the first row or column finds the run between them, and the blocks of the runs come out in the
    /// order a walk of every block met them, at a cost of the columns and rows instead of the blocks (65,536 on a 1024 × 1024
    /// map). <paramref name="open"/>: a lattice that only touches the interval at an end does not overlap.
    /// </summary>
    (int First, int End) Run(bool alongX, float lo, float hi, bool open)
    {
        int count = alongX ? Grid.Columns : Grid.Rows, stride = alongX ? 1 : Grid.Columns;
        int first = 0;
        while (first < count)
        {
            var b = blocks[first * stride];
            float end = alongX ? 4 * b.X1 + 2 : 4 * b.Y1;
            if (open ? end > lo : end >= lo) break;
            first++;
        }
        int last = first;
        while (last < count)
        {
            var b = blocks[last * stride];
            float start = alongX ? 4 * b.X0 : 4 * b.Y0;
            if (open ? start >= hi : start > hi) break;
            last++;
        }
        return (first, last);
    }

    /// <summary>
    /// The blocks a box of Godot's x, z keeps (<see cref="KeptGround"/>, <see cref="TerrainLodScales.Keep"/>): those whose
    /// lattice (from the first cell's sample vertex to the last one's, odd rows' half step included) overlaps the box grown by
    /// one fine step, so no edge a kept block stitches to a coarser neighbour runs under the box.
    /// </summary>
    public IEnumerable<int> BlocksUnder(KeptGround.Area area)
    {
        var p = Surface.ToGrid(area.MinX, area.MaxZ);
        var q = Surface.ToGrid(area.MaxX, area.MinZ);
        // grid x of a vertex in an odd row is its column + 1/2: the box's columns reach half a step further down
        float u0 = MathF.Min(p.X, q.X) - 1.5f, u1 = MathF.Max(p.X, q.X) + 1, r0 = MathF.Min(p.Y, q.Y) - 1, r1 = MathF.Max(p.Y, q.Y) + 1;
        var (c0, c1) = Run(true, u0, u1, open: true);
        var (w0, w1) = Run(false, r0, r1, open: true);
        return Blocks(c0, c1, w0, w1);
    }

    // ── One block at one level ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A vertex on one of its block's four edges (not a corner): its index, the side (0: x − 1, 1: x + 1, 2: y − 1, 3: y + 1), the
    /// cell triangle edge in grid space and the vertex's place along it (0 .. 1).
    /// </summary>
    public readonly record struct BorderVertex(int Index, int Side, Vector2 P0, Vector2 P1, float T);

    /// <summary>
    /// One block's ground at one level of a chain, with the edges of the sides in <paramref name="stitch"/> (bit per side,
    /// <see cref="TerrainLodSelector.Stitch"/>) moved onto the edges of the neighbours there, which are one level coarser. The
    /// refined levels carry their next coarser level's position in every vertex, the last one its own, which it never blends to.
    /// </summary>
    public TerrainBlockMesh BuildBlock(int block, TerrainLodChain chain, int level, int stitch = 0)
    {
        var (x0, y0, x1, y1) = blocks[block];
        int n = chain.Resolutions[level];
        var (start, end) = chain.Morph[level];
        int nc = !chain.Faithful && level + 1 < chain.Count && start < TerrainLodChain.Never ? chain.Resolutions[level + 1] : 0;
        var mesh = new TerrainBlockMesh();
        var cache = new Dictionary<long, (float H, Vector3 N)>();
        var shared = new Dictionary<long, int>();
        var local = new int[n + 1, n + 1];
        // a lattice point's weights on the triangle's corners (the blocks holding it set its blend distances)
        Span<float> weights = stackalloc float[3];
        // the block side a cell triangle edge lies on
        int SideOf(Cell p, Cell q) =>
            p.X == x0 && q.X == x0 ? 0 : p.X == x1 && q.X == x1 ? 1 : p.Y == y0 && q.Y == y0 ? 2 : p.Y == y1 && q.Y == y1 ? 3 : -1;
        void Edge(int index, Cell p, Cell q, int k)
        {
            if (k > 0 && k < n && SideOf(p, q) is >= 0 and var side)
                mesh.Border.Add(new BorderVertex(index, side, Corner(p), Corner(q), (float)k / n));
        }
        // Godot's front faces are clockwise from above, the corners of every cell triangle turn the other way (TerrainGpu.OneWinding)
        void Face(int a, int b, int c) => mesh.Indices.AddRange([a, c, b]);
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                for (int t = 0; t < 2; t++)
                {
                    var tri = Triangle(x, y, t);
                    Vector2 a = Corner(tri[0]), b = Corner(tri[1]), c = Corner(tri[2]);
                    for (int j = 0; j <= n; j++)
                        for (int i = 0; i <= n - j; i++)
                        {
                            var p = LatticePoint(a, b, c, i, j, n);
                            if (shared.TryGetValue(Key(p), out int index)) { local[i, j] = index; continue; }
                            local[i, j] = shared[Key(p)] = index = mesh.Positions.Count;
                            var (h, normal) = SurfaceAt(p, chain.Mode, cache);
                            var pos = new Vector3(Surface.X(p.X), h, Surface.Z(p.Y));
                            mesh.Positions.Add(pos);
                            mesh.Normals.Add(normal);
                            if (nc > 0)
                            {
                                var (mp, mn) = Coarser(i, j, n, nc, a, b, c, chain.Mode, cache);
                                weights[0] = (float)(n - i - j) / n; weights[1] = (float)i / n; weights[2] = (float)j / n;
                                float scale = Scales?.VertexScale(tri, weights, level) ?? 1;
                                mesh.Morph.Add(new Vector4(mp, start * scale));
                                mesh.MorphNormal.Add(new Vector4(mn, end * scale));
                            }
                            else if (!chain.Faithful)
                            {
                                mesh.Morph.Add(new Vector4(pos, TerrainLodChain.Never));
                                mesh.MorphNormal.Add(new Vector4(normal, TerrainLodChain.Never));
                            }
                            if (j == 0) Edge(index, tri[0], tri[1], i);
                            if (i == 0) Edge(index, tri[0], tri[2], j);
                            if (i + j == n) Edge(index, tri[1], tri[2], j);
                        }
                    for (int j = 0; j < n; j++)
                        for (int i = 0; i < n - j; i++)
                        {
                            Face(local[i, j], local[i + 1, j], local[i, j + 1]);
                            if (i + j < n - 1) Face(local[i + 1, j], local[i + 1, j + 1], local[i, j + 1]);
                        }
                }
        foreach (var v in mesh.Border)
        {
            if ((stitch & (1 << v.Side)) == 0) continue;
            if (!chain.Faithful)
                (mesh.Positions[v.Index], mesh.Normals[v.Index], mesh.Morph[v.Index], mesh.MorphNormal[v.Index]) = RefinedStitch(v, chain, level + 1);
            else if (FaithfulStitch(v, n) is { } s)
            {
                mesh.Positions[v.Index] = mesh.Positions[v.Index] with { Y = s.H };
                mesh.Normals[v.Index] = s.N;
            }
        }
        return mesh;
    }

    static long Key(Vector2 p) => ((long)MathF.Round(p.X * 48) << 32) ^ (uint)(int)MathF.Round(p.Y * 48);

    (float H, Vector3 N) SurfaceAt(Vector2 p, SurfaceMode mode, Dictionary<long, (float, Vector3)> cache)
    {
        long k = Key(p);
        if (cache.TryGetValue(k, out var v)) return v;
        v = Surface.At(p, mode);
        cache[k] = v;
        return v;
    }

    // a lattice point (i, j) of resolution res of the cell triangle with the corners a, b, c (grid space)
    static Vector2 LatticePoint(Vector2 a, Vector2 b, Vector2 c, float i, float j, int res) =>
        a + (b - a) * (i / res) + (c - a) * (j / res);

    /// <summary>
    /// The position and normal one level coarser at lattice point (i, j) of resolution n of the cell triangle a, b, c: the
    /// coarser level's triangle through its own vertices, interpolated linearly (its normal not normalised).
    /// </summary>
    (Vector3 P, Vector3 N) Coarser(int i, int j, int n, int nc, Vector2 a, Vector2 b, Vector2 c, SurfaceMode mode,
        Dictionary<long, (float, Vector3)> cache)
    {
        float ci = (float)i * nc / n, cj = (float)j * nc / n;
        int i0 = (int)MathF.Floor(ci + 1e-4f), j0 = (int)MathF.Floor(cj + 1e-4f);
        float fi = Math.Max(0, ci - i0), fj = Math.Max(0, cj - j0);
        Span<(int I, int J, float W)> corners = stackalloc (int, int, float)[3];
        if (fi + fj <= 1 + 1e-4f) { corners[0] = (i0, j0, 1 - fi - fj); corners[1] = (i0 + 1, j0, fi); corners[2] = (i0, j0 + 1, fj); }
        else { corners[0] = (i0 + 1, j0 + 1, fi + fj - 1); corners[1] = (i0, j0 + 1, 1 - fi); corners[2] = (i0 + 1, j0, 1 - fj); }
        Vector3 p = Vector3.Zero, nn = Vector3.Zero;
        foreach (var (ki, kj, w) in corners)
        {
            if (w <= 1e-5f) continue;
            var q = LatticePoint(a, b, c, ki, kj, nc);
            var (h, qn) = SurfaceAt(q, mode, cache);
            p += w * new Vector3(Surface.X(q.X), h, Surface.Z(q.Y));
            nn += w * qn;
        }
        return (p, nn);
    }

    // ── Stitching ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The faithful stitch of a vertex on a block edge (TerrainDrawBatch::AddPatch S 006bd940): an odd vertex of the
    /// edge at its own resolution takes the average height and normal of its two neighbours on the edge; x and z
    /// stay. Null for an even vertex, which keeps its own.
    /// </summary>
    public (float H, Vector3 N)? FaithfulStitch(BorderVertex v, int resolution)
    {
        int k = (int)MathF.Round(v.T * resolution);
        if ((k & 1) == 0) return null;
        var (h0, n0) = Surface.At(Vector2.Lerp(v.P0, v.P1, (float)(k - 1) / resolution), SurfaceMode.Flat);
        var (h1, n1) = Surface.At(Vector2.Lerp(v.P0, v.P1, (float)(k + 1) / resolution), SurfaceMode.Flat);
        return ((h0 + h1) / 2, (n0 + n1) / 2);
    }

    /// <summary>
    /// The refined stitch of a vertex on a block edge toward a coarser neighbour: what the neighbour's level draws at
    /// the same place on the shared edge (its position, normal, coarser position and blend distances), so that both
    /// blocks move the edge alike.
    /// </summary>
    public (Vector3 P, Vector3 N, Vector4 Morph, Vector4 MorphNormal) RefinedStitch(BorderVertex v, TerrainLodChain chain, int neighbourLevel)
    {
        int nn = chain.Resolutions[neighbourLevel];
        float s = v.T * nn;
        int s0 = (int)MathF.Floor(s + 1e-4f);
        float f = Math.Max(0, s - s0);
        var d0 = EdgeVertex(v.P0, v.P1, (float)s0 / nn, chain, neighbourLevel);
        if (f < 1e-4f) return d0;
        var d1 = EdgeVertex(v.P0, v.P1, (float)(s0 + 1) / nn, chain, neighbourLevel);
        return (Vector3.Lerp(d0.P, d1.P, f), Vector3.Lerp(d0.N, d1.N, f),
                Vector4.Lerp(d0.Morph, d1.Morph, f), Vector4.Lerp(d0.MorphNormal, d1.MorphNormal, f));
    }

    /// <summary>
    /// A level's vertex at a lattice point of a cell triangle edge (t a multiple of one over the level's resolution).
    /// </summary>
    (Vector3 P, Vector3 N, Vector4 Morph, Vector4 MorphNormal) EdgeVertex(Vector2 p0, Vector2 p1, float t, TerrainLodChain chain, int level)
    {
        var q = Vector2.Lerp(p0, p1, t);
        var (h, n) = Surface.At(q, chain.Mode);
        var pos = new Vector3(Surface.X(q.X), h, Surface.Z(q.Y));
        var morph = chain.Morph[level];
        if (level + 1 >= chain.Count || morph.Start >= TerrainLodChain.Never)
            return (pos, n, new Vector4(pos, TerrainLodChain.Never), new Vector4(n, TerrainLodChain.Never));
        int nc = chain.Resolutions[level + 1];
        float s = t * nc;
        int s0 = (int)MathF.Floor(s + 1e-4f);
        float f = Math.Max(0, s - s0);
        (Vector3 P, Vector3 N) At(float tt)
        {
            var qq = Vector2.Lerp(p0, p1, tt);
            var (hh, nn) = Surface.At(qq, chain.Mode);
            return (new Vector3(Surface.X(qq.X), hh, Surface.Z(qq.Y)), nn);
        }
        var c0 = At((float)s0 / nc);
        if (f >= 1e-4f)
        {
            var c1 = At((float)(s0 + 1) / nc);
            c0 = (Vector3.Lerp(c0.P, c1.P, f), Vector3.Lerp(c0.N, c1.N, f));
        }
        // the blend distances the blocks holding this point give it (the same in both blocks of the edge)
        float sc = Scales is { } scales
            ? scales.VertexScale(stackalloc Cell[] { CellAt(p0), CellAt(p1) }, stackalloc float[] { 1 - t, t }, level) : 1;
        return (pos, n, new Vector4(c0.P, morph.Start * sc), new Vector4(c0.N, morph.End * sc));
    }
}
