using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The build overlay's icons in the display pass (<see cref="DisplayPass"/>; docs/remake/renderer.md §16.2), over the additive
/// sheets and under the particles as <c>Scene::RenderPostFxAndOverlay</c> S 00680a00 draws them. All icons in view are one
/// draw: the blocks far to near, the cells of each in their order (<see cref="BuildOverlayLayer"/>), put together anew when the
/// view or an icon changed. A picture of the whole map that shows the overlays gets all of them; the picture of a selected object
/// has none, as <c>Scene::RenderPreviewTexture</c> S 00681300 draws the passes alone.
/// </summary>
sealed class BuildOverlayDisplay
{
    /// <summary>
    /// The shader, an asset of core.game.
    /// </summary>
    public const string ShaderPath = "shaders/overlay/buildicons_display.gdshader";

    readonly DisplayPass display;
    readonly Rid mesh, material;
    readonly DisplayItem item;
    readonly List<(DisplayView View, DisplayItem Item)> views = new();
    readonly FrustumPlanes frustum = new();
    readonly List<(float Distance, int Block)> order = new();
    readonly (float[] Floats, int Count, Aabb Box)[] blocks;
    float[] floats = new float[64 * DisplayItem.Stride];
    Aabb[] boxes = [];
    Projection projection;
    Transform3D view;
    bool stale = true;

    public BuildOverlayDisplay(DisplayPass display, ShaderMaterial material, int blocks)
    {
        this.display = display;
        this.material = material.GetRid();
        this.blocks = new (float[], int, Aabb)[blocks];
        Array.Fill(this.blocks, ([], 0, default));
        mesh = RenderingServer.MeshCreate();
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector2[] { new(-0.5f, 0), new(0.5f, 0), new(-0.5f, 1), new(0.5f, 1) };
        arrays[(int)Mesh.ArrayType.TexUV] = new Vector2[] { new(0, 1), new(1, 1), new(0, 0), new(1, 0) };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2, 3, 2, 1 };
        MeshSurfaces.Add(mesh, RenderingServer.PrimitiveType.Triangles, arrays, RenderingServer.ArrayFormat.FlagUse2DVertices);
        item = display.Add(mesh, material.GetRid(), DrawOrder.DisplayBuildIcons, RenderLayers.Overlays, everyView: false);
        display.Warm(mesh, material.GetRid(), RenderLayers.Overlays);
    }

    /// <summary>
    /// Whether the icons are drawn.
    /// </summary>
    public bool Visible
    {
        set => item.Visible = value;
    }

    /// <summary>
    /// The icons of a block: the points of their cells and their table entries; <paramref name="reach"/> is how far a quad
    /// reaches from its point.
    /// </summary>
    public void Set(int block, IReadOnlyList<(Vector3 At, float Entry)> icons, float reach)
    {
        stale = true;
        var (room, _, box) = blocks[block];
        if (room.Length < icons.Count * DisplayItem.Stride) room = new float[icons.Count * DisplayItem.Stride];
        for (int i = 0; i < icons.Count; i++)
        {
            var (at, entry) = icons[i];
            var into = room.AsSpan(i * DisplayItem.Stride, DisplayItem.Stride);
            into.Clear();
            (into[0], into[1], into[2], into[3], into[4]) = (at.X, at.Y, at.Z, entry, 1);
            box = i == 0 ? new Aabb(at, Vector3.Zero) : box.Expand(at);
        }
        blocks[block] = (room, icons.Count, box.Grow(reach));
    }

    /// <summary>
    /// The frame's icons as <paramref name="camera"/> sees them.
    /// </summary>
    [HotPath]
    public void Frame(Camera3D camera)
    {
        if (display.Views.Count > 0) Pictures();
        var (p, v) = (camera.GetCameraProjection(), camera.GetCameraTransform());
        if (!stale && p == projection && v == view) return;
        (stale, projection, view) = (false, p, v);
        Fill(item, camera);
    }

    void Pictures()
    {
        const uint Wanted = RenderLayers.OverviewMarker | RenderLayers.Overlays;
        foreach (var picture in display.Views)
        {
            if (!picture.Drawing || (picture.Camera.CullMask & Wanted) != Wanted) continue;
            views.RemoveAll(v => !display.Views.Contains(v.View));
            int known = views.FindIndex(v => v.View == picture);
            if (known < 0)
            {
                known = views.Count;
                views.Add((picture, picture.Add(mesh, material, DrawOrder.DisplayBuildIcons)));
            }
            Fill(views[known].Item, picture.Camera);
            stale = true;
        }
    }

    void Fill(DisplayItem item, Camera3D camera)
    {
        var eye = camera.GlobalPosition;
        var planes = frustum.Read(camera);
        order.Clear();
        int count = 0;
        for (int b = 0; b < blocks.Length; b++)
        {
            ref readonly var block = ref blocks[b];
            if (block.Count == 0 || !MirrorRequests.InFrustum(planes, block.Box)) continue;
            order.Add((block.Box.GetCenter().DistanceSquaredTo(eye), b));
            count += block.Count;
        }
        if (count == 0)
        {
            item.Clear();
            return;
        }
        order.Sort(static (a, b) => b.Distance.CompareTo(a.Distance));
        int room = floats.Length / DisplayItem.Stride;
        while (room < count) room *= 2;
        if (room * DisplayItem.Stride != floats.Length) floats = new float[room * DisplayItem.Stride];
        if (boxes.Length < order.Count) boxes = new Aabb[Math.Max(order.Count, 2 * boxes.Length)];
        int at = 0;
        for (int i = 0; i < order.Count; i++)
        {
            ref readonly var block = ref blocks[order[i].Block];
            block.Floats.AsSpan(0, block.Count * DisplayItem.Stride).CopyTo(floats.AsSpan(at));
            at += block.Count * DisplayItem.Stride;
            boxes[i] = block.Box;
        }
        item.Set(floats, count);
        item.Cover(boxes.AsSpan(0, order.Count));
    }

    public void Free()
    {
        item.Free();
        foreach (var (picture, own) in views)
            if (display.Views.Contains(picture)) own.Free();
        RenderingServer.FreeRid(mesh);
    }
}
