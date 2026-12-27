using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;
using Sadk.Formats.Gltf;
using Sadk.Presentation.Assets;

namespace Core.Game.Rendering.Borders;

/// <summary>
/// core.game's territory border layer (docs/remake/renderer.md §15.2; sadk-resurrected docs/sim/rendering.md §3.8): the
/// border posts of every player (<see cref="TerritoryBorders"/>), the land posts with the <c>limes</c> model and the water
/// posts with the <c>buoy</c> model (<c>BorderMgr::ctor</c> S 006b3290), one instance per post without rotation or scale,
/// tinted with the owner's colour (<c>Render_GetPlayerColorOrWhite</c> S 006d8d00, <see cref="MapData.Players"/>). Drawn as
/// one MultiMesh per region and kind, the owner's colour per instance (INSTANCE_CUSTOM), on the objects' render layer.
/// The posts cast shadows only from shadow quality level 5 (<see cref="ShadowCasters.Borders"/>) [known]:
/// <c>BorderMgr::RenderWithEffect</c> S 006b2d80 draws both sets into the shadow map, called only by
/// <c>CMapRenderer::RenderWithExternalEffect</c> S 006884a0 (the <c>IShadowCaster</c> face, called by
/// <c>ShadowManager::RenderCasters</c> S 0069e2a0) when bit 0x20 is in the shadow mask that
/// <c>Scene::RenderShadowMapPass</c> S 006810b0 copies in, and <c>Scene::ApplyShadowQuality</c> S 0067f420 sets that bit only
/// from level 5 (0x3FF; 8 at level 2, 0xC at 3 and 4).
/// <para>
/// The original clears and rebuilds every player's list on every territory change (slot 3 of <c>NMap::CallbackReceiver</c>,
/// S 0067f010, S 006883c0). The remake rebuilds only the regions a change touches: <c>MapChanged(Territory, rect)</c>, and
/// heights, since the land posts stand at their cell's height. The original's posts keep the height they had when their
/// list was built until the next territory change (its height callback leaves them alone): a presentation quirk the
/// remake does not keep.
/// </para>
/// <para>
/// A post's kind is what the rule <c>borders.postKind</c> answers (<see cref="IBorderPostKindRule"/>: the base game's land and
/// water, a mod's own); its model, shader and height are the kind's look (<see cref="BorderLooks"/>, <c>visuals/borders.xml</c>
/// over the original's code constants), a kind without one drawn with the document's default and reported once.
/// </para>
/// </summary>
public sealed class BorderLayer : IMapLayer, IMapChangeListener
{
    const int Stride = 12 + 4;

    // a post kind's look and its model as drawn
    sealed class Set(BorderPostLook look)
    {
        public readonly BorderPostLook Look = look;
        public Rid Mesh;
        public Aabb Bounds;
        public readonly List<LookSurface> Surfaces = new();
    }

    sealed class Batch
    {
        public Rid Multimesh, Instance;
        public int Count;
    }

    static readonly IBorderPostKindRule baseRule = new CoreGameBorderPostKind();

    // by kind: the kinds with a look from the start, any other when its first post is laid. Never null for the layer; without a
    // mesh when its model cannot be drawn
    readonly Dictionary<string, Set> sets = new(StringComparer.Ordinal);
    readonly Dictionary<(int X, int Y, string Kind), Batch> batches = new();
    // the posts of the region being built, by kind; kept from region to region
    readonly Dictionary<string, List<(Vector3 Position, Color Colour)>> laid = new(StringComparer.Ordinal);
    readonly HashSet<(int X, int Y)> dirty = new();
    readonly List<string> log = new();
    MapRenderer? renderer;
    MapData? map;
    PlayerColours? colours;
    BorderLooks? looks;
    IBorderPostKindRule rule = baseRule;
    int regionBlocks = 1, regionsX, regionsY;
    int rebuilt;
    double rebuildMs;
    bool castShadows;

    public string Name => "core.game.borders";

    /// <summary>
    /// The posts drawn now, by kind.
    /// </summary>
    public IReadOnlyDictionary<string, int> Posts =>
        batches.GroupBy(b => b.Key.Kind).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(b => b.Value.Count));

    /// <summary>
    /// The map the kind's rule may read (<see cref="BorderPostQuery.Map"/>): a match's grid mirror, set by its feeds; null without
    /// a world.
    /// </summary>
    public Func<IMapView?>? Grids { get; set; }

    /// <summary>
    /// The regions rebuilt since the map was shown, and the milliseconds that took.
    /// </summary>
    public (int Regions, double Milliseconds) Rebuilt => (rebuilt, rebuildMs);

    public void Show(MapRenderer r, MapData m)
    {
        renderer = r;
        map = m;
        regionBlocks = Math.Max(1, r.Settings.RegionBlocks);
        int side = MapGeometry.BlockCells * regionBlocks;
        regionsX = (m.Map.Width + side - 1) / side;
        regionsY = (m.Map.Height + side - 1) / side;
        looks = BorderLooks.Of(r.Context);
        foreach (var p in looks.Problems) Note(p);
        rule = r.Context.Rules.TryGet<IBorderPostKindRule>(out var top) ? top : baseRule;
        // a territory without a coast shows no water post until its border reaches one
        foreach (var look in looks.ByKind.Values)
        {
            var set = sets[look.Kind] = Load(look);
            if (set.Mesh.IsValid) r.Warmup.Add(set.Mesh, RenderLayers.Objects, batched: true, set.Surfaces);
        }
        colours = m.Players;
        if (colours is not null) colours.Changed += ColourChanged;
        castShadows = ShadowCasters.Casts(r.Settings.ShadowQuality, ShadowCasters.Borders);
        r.Settings.Changed += SettingsChanged;
        for (int y = 0; y < regionsY; y++)
            for (int x = 0; x < regionsX; x++) dirty.Add((x, y));
    }

    public void Clear()
    {
        if (colours is not null) colours.Changed -= ColourChanged;
        colours = null;
        if (renderer is not null) renderer.Settings.Changed -= SettingsChanged;
        foreach (var b in batches.Values) Free(b);
        batches.Clear();
        dirty.Clear();
        foreach (var s in sets.Values)
            if (s.Mesh.IsValid) RenderingServer.FreeRid(s.Mesh);
        sets.Clear();
        laid.Clear();
        looks = null;
        rule = baseRule;
        Grids = null;
        log.Clear();
        rebuilt = 0;
        rebuildMs = 0;
        map = null;
        renderer = null;
    }

    // the shadow quality level decides whether the posts are drawn into the shadow map (S 0067f420, S 006884a0)
    void SettingsChanged()
    {
        if (renderer is null) return;
        bool casts = ShadowCasters.Casts(renderer.Settings.ShadowQuality, ShadowCasters.Borders);
        if (casts == castShadows) return;
        castShadows = casts;
        foreach (var b in batches.Values) RenderingServer.InstanceGeometrySetCastShadowsSetting(b.Instance, CastSetting);
    }

    RenderingServer.ShadowCastingSetting CastSetting => castShadows ? RenderingServer.ShadowCastingSetting.On : RenderingServer.ShadowCastingSetting.Off;

    void ColourChanged(int player)
    {
        for (int y = 0; y < regionsY; y++)
            for (int x = 0; x < regionsX; x++) dirty.Add((x, y));
    }

    /// <summary>
    /// Territory or heights changed: the regions the rectangles touch are built again in the next frame.
    /// </summary>
    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (map is null) return;
        foreach (var c in changes)
        {
            GridRect cells;
            if (c.Layer == MapLayer.Territory) cells = c.Rect;
            // the cells whose sample vertices lie in the rectangle of vertices
            else if (c.Layer == MapLayer.Heights) cells = new GridRect((c.Rect.X0 - 2) / 4, c.Rect.Y0 / 4, (c.Rect.X1 + 3) / 4, (c.Rect.Y1 + 3) / 4);
            else continue;
            var r = cells.Clamp(map.Map.Width, map.Map.Height);
            if (r.IsEmpty) continue;
            int side = MapGeometry.BlockCells * regionBlocks;
            for (int y = r.Y0 / side; y <= r.Y1 / side; y++)
                for (int x = r.X0 / side; x <= r.X1 / side; x++) dirty.Add((x, y));
        }
    }

    public void Frame(double delta)
    {
        if (renderer is null || map is null || dirty.Count == 0 || !renderer.IsInsideTree()) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var scenario = renderer.GetWorld3D().Scenario;
        foreach (var region in dirty) Build(region, scenario);
        rebuilt += dirty.Count;
        dirty.Clear();
        rebuildMs += sw.Elapsed.TotalMilliseconds;
    }

    // the set of a kind: a kind without a look has one of its own with the default's (reported once)
    Set SetOf(string kind)
    {
        if (sets.TryGetValue(kind, out var set)) return set;
        Note($"borders: post kind {kind}: no <Post> in {BorderLooks.Path}: drawn with the default look");
        return sets[kind] = Load(looks!.Default with { Kind = kind });
    }

    // one region's posts of every kind, in place of what it had
    void Build((int X, int Y) region, Rid scenario)
    {
        var m = map!;
        var g = m.Geometry;
        int side = MapGeometry.BlockCells * regionBlocks;
        var cells = new GridRect(region.X * side, region.Y * side, region.X * side + side - 1, region.Y * side + side - 1);
        var grids = Grids?.Invoke();
        foreach (var list in laid.Values) list.Clear();
        foreach (var p in TerritoryBorders.Points(m.Map, cells))
        {
            var at = g.CellCenter(new MapPos(p.X, p.Y));
            var kind = rule.Kind(new BorderPostQuery { Cell = new MapPos(p.X, p.Y), Owner = p.Owner, Water = p.Water, Map = grids });
            // the water posts stand at the water level (TerrainGrid::GetSeaLevelHeight S 00687050), bobbing in the shader
            if (SetOf(kind).Look.AtSeaLevel) at.Y = g.WaterY;
            if (!laid.TryGetValue(kind, out var posts)) laid[kind] = posts = new();
            posts.Add((at, colours?.Of(p.Owner) ?? Colors.White));
        }
        // every kind met so far, so a region's last post of a kind takes its batch with it
        foreach (var (kind, list) in laid)
        {
            var key = (region.X, region.Y, kind);
            var set = sets[kind];
            if (list.Count == 0 || !set.Mesh.IsValid)
            {
                if (batches.Remove(key, out var gone)) Free(gone);
                continue;
            }
            if (!batches.TryGetValue(key, out var b))
            {
                b = new Batch { Multimesh = RenderingServer.MultimeshCreate() };
                RenderingServer.MultimeshSetMesh(b.Multimesh, set.Mesh);
                b.Instance = RenderingServer.InstanceCreate2(b.Multimesh, scenario);
                Sadk.Presentation.Diagnostics.LookTrace.Note("borders", kind, set.Surfaces);
                RenderingServer.InstanceSetLayerMask(b.Instance, RenderLayers.Objects);
                RenderingServer.InstanceGeometrySetCastShadowsSetting(b.Instance, CastSetting);
                batches[key] = b;
            }
            var buffer = new float[list.Count * Stride];
            Aabb? box = null;
            for (int i = 0; i < list.Count; i++)
            {
                var (pos, c) = list[i];
                int o = i * Stride;
                buffer[o] = 1; buffer[o + 3] = pos.X;
                buffer[o + 5] = 1; buffer[o + 7] = pos.Y;
                buffer[o + 10] = 1; buffer[o + 11] = pos.Z;
                buffer[o + 12] = c.R; buffer[o + 13] = c.G; buffer[o + 14] = c.B; buffer[o + 15] = 1;
                var bb = new Aabb(set.Bounds.Position + pos, set.Bounds.Size);
                box = box is { } a ? a.Merge(bb) : bb;
            }
            RenderingServer.MultimeshAllocateData(b.Multimesh, list.Count, RenderingServer.MultimeshTransformFormat.Transform3D, false, true);
            RenderingServer.MultimeshSetBuffer(b.Multimesh, buffer);
            // the water posts bob 0.05 up and down
            if (box is { } bx) RenderingServer.MultimeshSetCustomAabb(b.Multimesh, bx.Grow(0.1f));
            b.Count = list.Count;
        }
    }

    static void Free(Batch b)
    {
        if (b.Instance.IsValid) RenderingServer.FreeRid(b.Instance);
        if (b.Multimesh.IsValid) RenderingServer.FreeRid(b.Multimesh);
    }

    // a kind's model with its materials (every mesh of the file with a diffuse texture, as the map objects); without a mesh when
    // it cannot be drawn (reported)
    Set Load(BorderPostLook look)
    {
        var set = new Set(look);
        var reference = look.Model;
        var rc = renderer!.Context;
        if (rc.Find(reference, AssetKinds.Model) is not { } entry) { Note($"borders: model {reference} not found: those posts are not drawn"); return set; }
        ModelAsset model;
        Shader shader;
        try
        {
            if (rc.Assets.Load<object>(entry.Path, AssetKinds.Model) is not ModelAsset ma) { Note($"borders: {entry.Path} is not a model"); return set; }
            model = ma;
            shader = rc.Assets.Load<Shader>(look.Shader, AssetKinds.Shader);
        }
        catch (AssetLoadException x) { Note($"borders: {x.Message}"); return set; }
        int surfaces = 0;
        bool first = true;
        foreach (var m in model.Data.Meshes)
        {
            if (!model.Meshes.TryGetValue(m.Name, out var arrayMesh)) continue;
            int surface = 0;
            foreach (var p in m.Primitives.Where(p => p.Indices.Length > 0))
            {
                int si = surface++;
                if (p.Material?.Texture(SadkTextureUsage.DiffuseColor)?.Path is not { } path || rc.Texture(path) is not { } tex)
                {
                    Note($"borders: {entry.Path}: {m.Name} has no diffuse texture: not drawn");
                    continue;
                }
                var mat = new ShaderMaterial { Shader = shader };
                mat.SetShaderParameter("albedo_tex", tex);
                mat.SetShaderParameter("normal_scale", model.Data.Source?.UnitScale ?? 1f);
                mat.SetShaderParameter("receive_shadow", true);
                set.Surfaces.Add(new LookSurface(mat, (long)arrayMesh.SurfaceGetFormat(si)));
                if (!set.Mesh.IsValid) set.Mesh = RenderingServer.MeshCreate();
                model.AddSurfaceTo(set.Mesh, m.Name, si);
                RenderingServer.MeshSurfaceSetMaterial(set.Mesh, surfaces++, mat.GetRid());
                set.Bounds = first ? arrayMesh.GetAabb() : set.Bounds.Merge(arrayMesh.GetAabb());
                first = false;
            }
        }
        if (!set.Mesh.IsValid) Note($"borders: nothing of {entry.Path} can be drawn");
        return set;
    }

    public void Report(List<string> lines)
    {
        if (map is null) return;
        var posts = Posts.Count == 0 ? "no" : string.Join(", ", Posts.Select(p => $"{p.Value} {p.Key}"));
        var c = System.Globalization.CultureInfo.InvariantCulture;
        lines.Add(string.Create(c, $"territory borders: {posts} posts in {batches.Count} batches; {rebuilt} regions built in {rebuildMs:0.0} ms"));
        lines.AddRange(log);
    }

    void Note(string line)
    {
        if (log.Contains(line)) return;
        log.Add(line);
        renderer?.Context.LogProblems(line);
    }
}
