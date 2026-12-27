using Godot;
using Sadk.Presentation.Rendering;

namespace Sadk.Presentation.Diagnostics;

/// <summary>
/// Which looks were drawn for the first time in a frame (docs/development.md "Game", the <c>LONG FRAME</c> line of
/// <c>--stats</c>). Godot counts the graphics pipelines it builds and names none of them, so the renderer says itself what
/// joined the scene: every mesh node that enters the tree, and each batch and each node whose mesh or material changes in place
/// by a call here. A look is named once, by the first surface of its kind (<see cref="LookSurface.Key"/>): those are the ones
/// that can have built a pipeline.
/// <para>
/// Off (<see cref="On"/>) it costs a test of a field. The interface's and the display pass's own shaders are not named, only
/// counted (<c>canvas</c>).
/// </para>
/// </summary>
public static class LookTrace
{
    static readonly HashSet<(ulong, long, bool)> known = new();
    static readonly List<GeometryInstance3D> entered = new();
    // the looks of the frame being made, and of the last frame drawn
    static List<string> now = new(), drawn = new();
    static SceneTree? tree;

    /// <summary>
    /// Whether looks are named. Switching it on forgets the looks known before.
    /// </summary>
    public static bool On
    {
        get => tree is not null;
        set
        {
            if (value == On) return;
            if (value)
            {
                tree = Godot.Engine.GetMainLoop() as SceneTree;
                if (tree is null) return;
                tree.NodeAdded += Entered;
                RenderingServer.FramePreDraw += Draw;
                return;
            }
            tree!.NodeAdded -= Entered;
            RenderingServer.FramePreDraw -= Draw;
            tree = null;
            known.Clear();
            entered.Clear();
            now.Clear();
            drawn.Clear();
        }
    }

    /// <summary>
    /// A look joins the scene: its surfaces, by the layer that draws it and its name.
    /// </summary>
    public static void Note(string layer, string look, IReadOnlyList<LookSurface> surfaces)
    {
        if (tree is null) return;
        foreach (var s in surfaces)
            if (s.Material is not null && known.Add(s.Key)) now.Add($"{layer}: {look} ({s.Shader}{(s.Skinned ? ", skinned" : "")})");
    }

    /// <summary>
    /// A mesh node is drawn with another mesh or other materials than those it entered the tree with.
    /// </summary>
    public static void Changed(GeometryInstance3D node)
    {
        if (tree is not null) entered.Add(node);
    }

    /// <summary>
    /// The looks first drawn in the last frame, taken: the next call names the next frame's.
    /// </summary>
    public static IReadOnlyList<string> Take()
    {
        var taken = drawn;
        drawn = new List<string>();
        return taken;
    }

    static void Entered(Node node)
    {
        if (node is MeshInstance3D or MultiMeshInstance3D) entered.Add((GeometryInstance3D)node);
    }

    // the frame is about to be drawn: its nodes have their meshes and materials by now
    static void Draw()
    {
        foreach (var node in entered)
        {
            if (!GodotObject.IsInstanceValid(node) || !node.IsInsideTree()) continue;
            var (mesh, skinned) = node switch
            {
                MeshInstance3D m => (m.Mesh, m.Skin is not null),
                MultiMeshInstance3D m => (m.Multimesh?.Mesh, false),
                _ => (null, false),
            };
            if (mesh is null) continue;
            Note(Place(node), mesh.ResourceName is { Length: > 0 } name ? name : node.Name, LookSurface.Of(mesh, Materials(node), skinned));
        }
        entered.Clear();
        drawn.AddRange(now);
        now.Clear();
    }

    static Material?[]? Materials(GeometryInstance3D node)
    {
        if (node.MaterialOverride is { } all) return [all];
        if (node is not MeshInstance3D m) return null;
        var own = new Material?[m.GetSurfaceOverrideMaterialCount()];
        for (int s = 0; s < own.Length; s++) own[s] = m.GetSurfaceOverrideMaterial(s) ?? m.Mesh.SurfaceGetMaterial(s);
        return own;
    }

    // the last three names on the way to the node
    static string Place(Node node)
    {
        var names = new List<string>();
        for (Node? n = node; n is not null && names.Count < 3; n = n.GetParent()) names.Insert(0, n.Name);
        return string.Join('/', names);
    }
}
