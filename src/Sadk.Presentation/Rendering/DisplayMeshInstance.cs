using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// A mesh of the world that is drawn in the display pass (<see cref="DisplayPass"/>; docs/remake/renderer.md §16.2), where it
/// has its place among the additive sheets, the icons and the particles, which lie over the whole 3D scene. Its <c>Mesh</c>
/// stays what the 3D scene draws where there is no such pass, with the Compatibility renderer. It is hidden, moved and freed like
/// any other node of the renderer's world; a view of its own on that world shows it once it is attached
/// (<see cref="DisplayPass.Attach"/>).
/// </summary>
public partial class DisplayMeshInstance : MeshInstance3D
{
    /// <summary>
    /// What the display pass draws in place of one surface of the mesh.
    /// </summary>
    /// <param name="Corners">its corners (<see cref="DisplayMesh"/>)</param>
    /// <param name="Each">3 for triangles, 2 for lines</param>
    /// <param name="Material">a <c>canvas_item</c> shader's that takes <c>display_mesh</c>; the instance has a copy of its own</param>
    /// <param name="Order">its place in the pass</param>
    public readonly record struct Part(float[] Corners, int Each, ShaderMaterial Material, int Order);

    // the most triangles or lines of one item: a part with more is cut into several in its order, so that what lies out of the view
    // costs nothing (an overlay of the map editor covers the whole map)
    const int MostInItem = 4096;

    readonly List<Shown> shown = new();
    readonly float[] floats = new float[DisplayItem.Stride];

    /// <summary>
    /// One part for each surface of the mesh, set before the node enters the tree. A mesh with other surfaces besides is drawn in
    /// the 3D scene.
    /// </summary>
    public IReadOnlyList<Part> Parts { get; set; } = [];

    // a part, or one of the pieces of a large one: its box in the mesh, its part's order
    readonly record struct Shown(DisplayItem Item, DisplayMesh Mesh, ShaderMaterial Material, Aabb Box, int Order);

    /// <summary>
    /// Its place in the pass, for all of its <see cref="Parts"/> in their sequence; null: the parts' own. Instances of the same
    /// place have no order among them, so of several that lie over one another each needs one.
    /// </summary>
    public int? Order
    {
        get => order;
        set
        {
            order = value;
            foreach (var s in shown) s.Item.Order = value ?? s.Order;
        }
    }

    int? order;

    /// <summary>
    /// Sets a parameter of its materials in the display pass, while it is in the tree; one it is to have from the beginning is
    /// set on the material of its <see cref="Parts"/>.
    /// </summary>
    public void SetDisplayParameter(StringName name, Variant value)
    {
        foreach (var s in shown) s.Material.SetShaderParameter(name, value);
    }

    public override void _Notification(int what)
    {
        switch ((long)what)
        {
            case NotificationEnterTree: Appear(); break;
            case NotificationExitTree: Leave(); break;
            case NotificationVisibilityChanged:
                foreach (var s in shown) s.Item.Visible = IsVisibleInTree();
                break;
            case NotificationTransformChanged: Place(); break;
        }
    }

    void Appear()
    {
        if (Mesh is null || Parts.Count == 0 || Mesh.GetSurfaceCount() != Parts.Count) return;
        if (DisplayPass.Of(this) is not { } display) return;
        foreach (var p in Parts)
        {
            int most = MostInItem * p.Each * DisplayMesh.Stride;
            for (int from = 0; from < p.Corners.Length; from += most)
            {
                var corners = p.Corners.AsSpan(from, Math.Min(most, p.Corners.Length - from));
                var mesh = new DisplayMesh(corners, p.Each);
                var material = (ShaderMaterial)p.Material.Duplicate();
                material.SetShaderParameter("display_mesh", mesh.Data);
                var item = display.Add(mesh.Mesh, material.GetRid(), order ?? p.Order, Layers);
                item.Within = shown.Count;
                shown.Add(new(item, mesh, material, BoxOf(corners), p.Order));
            }
        }
        RenderingServer.InstanceSetLayerMask(GetInstance(), 0);
        SetNotifyTransform(true);
        Place();
        foreach (var s in shown) s.Item.Visible = IsVisibleInTree();
    }

    static Aabb BoxOf(ReadOnlySpan<float> corners)
    {
        var (lo, hi) = (Vector3.Inf, -Vector3.Inf);
        for (int i = 0; i + 2 < corners.Length; i += DisplayMesh.Stride)
        {
            var at = new Vector3(corners[i], corners[i + 1], corners[i + 2]);
            (lo, hi) = (lo.Min(at), hi.Max(at));
        }
        return new Aabb(lo, hi - lo);
    }

    void Place()
    {
        var at = GlobalTransform;
        var (x, y, z, o) = (at.Basis.X, at.Basis.Y, at.Basis.Z, at.Origin);
        ReadOnlySpan<float> rows = [x.X, y.X, z.X, o.X, x.Y, y.Y, z.Y, o.Y, x.Z, y.Z, z.Z, o.Z];
        rows.CopyTo(floats);
        foreach (var s in shown)
        {
            s.Item.Set(floats, 1);
            s.Item.Cover([at * s.Box]);
        }
    }

    void Leave()
    {
        if (shown.Count == 0) return;
        foreach (var s in shown)
        {
            s.Item.Free();
            s.Mesh.Free();
        }
        shown.Clear();
        RenderingServer.InstanceSetLayerMask(GetInstance(), Layers);
    }
}
