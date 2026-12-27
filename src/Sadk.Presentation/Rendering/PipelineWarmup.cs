using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// Looks drawn once ahead of their first use (renderer.md §8.7): a mesh with its materials is put before the camera at a
/// size below a pixel for <see cref="Frames"/> frames, so that the graphics driver builds its pipelines while a world's first
/// picture is made (under the loading panel: <see cref="WorldRenderer.Preparing"/> is true while <see cref="Pending"/>),
/// not in the frame in which the look first appears in play.
/// <para>
/// The remake's own. Godot builds a surface's pipelines when the surface first joins the scene ("surface cache", counted by
/// <c>RenderingServer.RenderingInfo.PipelineCompilationsSurface</c>), and the first surface of a shader pays for the
/// shader: on the maintainer's rig the first crop of a match (the first use of the wheat shader) held a frame for 90 ms
/// (2026-12-19). A layer that knows looks its world does not show yet, but a match can bring, hands them over here: in its
/// <c>Show</c>, or where it prepares them for the match. It need not pick: a look whose surfaces are all drawn with the
/// pipelines of looks handed over before (<see cref="LookSurface.Key"/>) is left out.
/// </para>
/// <example>
/// A layer's flag, whose cloth is one mesh with the material put on the instance:
/// <code><![CDATA[
/// renderer.Warmup.Add(flagMesh, RenderLayers.Objects, batched: false, [flagMaterial]);
/// ]]></code>
/// </example>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class PipelineWarmup
{
    /// <summary>
    /// How many frames a look is drawn.
    /// </summary>
    public const int Frames = 3;

    /// <summary>
    /// The scale a look is drawn at: a model of 50 units is half a pixel wide at <see cref="Distance"/>.
    /// </summary>
    public const float Scale = 1e-4f;

    /// <summary>
    /// How far before the camera a look is drawn, in world units (beyond the near plane).
    /// </summary>
    public const float Distance = 8f;

    sealed class Entry
    {
        public Rid Mesh, Multimesh, Instance, Skeleton;
        public uint Layers;
        public bool Batched, Skinned;
        // the materials in place of the mesh's own, one per surface or a single one for all, and the mesh: held until it is drawn
        public IReadOnlyList<Material?>? Materials;
        public Mesh? Held;
        public int Left = Frames;
    }

    readonly List<Entry> entries = new();
    // the pipelines the looks handed over since the world was shown need
    readonly HashSet<(ulong, long, bool)> known = new();

    /// <summary>
    /// Whether looks are still to be drawn.
    /// </summary>
    public bool Pending => entries.Count > 0;

    /// <summary>
    /// How many looks were drawn since the object was made (for reports and tests).
    /// </summary>
    public int Drawn { get; private set; }

    /// <summary>
    /// Asks for a mesh to be drawn ahead of its use. The mesh and its surface materials stay the caller's and must live
    /// until <see cref="Pending"/> is false or the world is taken away.
    /// </summary>
    /// <param name="mesh">the rendering server's mesh, its surfaces with their materials</param>
    /// <param name="layers">the render layers its real instances are on (<see cref="RenderLayers"/>)</param>
    /// <param name="batched">whether the real instances are multimeshes (with colour and custom data): the look is then
    /// drawn as one, so the pipelines the engine optimizes in the background are the real ones'</param>
    public void Add(Rid mesh, uint layers, bool batched)
    {
        if (!mesh.IsValid) return;
        entries.Add(new Entry { Mesh = mesh, Layers = layers, Batched = batched });
    }

    /// <summary>
    /// Asks for a look to be drawn ahead of its use, unless looks handed over before are drawn with the same pipelines. The mesh
    /// and the materials are held here until it is drawn.
    /// </summary>
    /// <param name="mesh">the mesh</param>
    /// <param name="layers">the render layers its real instances are on (<see cref="RenderLayers"/>)</param>
    /// <param name="batched">whether the real instances are multimeshes</param>
    /// <param name="materials">the materials the instances are drawn with in place of the mesh's own: one per surface
    /// (<c>SetSurfaceOverrideMaterial</c>), or a single one for all of them (<c>MaterialOverride</c>); none for the mesh's own</param>
    /// <param name="skinned">whether the real instances have a skeleton</param>
    /// <returns>whether it is drawn</returns>
    [ModApi(Since = "0.4.1")]
    public bool Add(Mesh mesh, uint layers, bool batched, IReadOnlyList<Material?>? materials = null, bool skinned = false)
    {
        if (!New(LookSurface.Of(mesh, materials, skinned))) return false;
        entries.Add(new Entry { Mesh = mesh.GetRid(), Layers = layers, Batched = batched, Skinned = skinned, Materials = materials, Held = mesh });
        return true;
    }

    /// <summary>
    /// As <see cref="Add(Rid, uint, bool)"/>, unless looks handed over before are drawn with the pipelines of
    /// <paramref name="surfaces"/>.
    /// </summary>
    /// <returns>whether it is drawn</returns>
    [ModApi(Since = "0.4.1")]
    public bool Add(Rid mesh, uint layers, bool batched, IReadOnlyList<LookSurface> surfaces)
    {
        if (!mesh.IsValid || !New(surfaces)) return false;
        Add(mesh, layers, batched);
        return true;
    }

    // whether a surface needs pipelines no look handed over before does; they are known from now on
    bool New(IReadOnlyList<LookSurface> surfaces)
    {
        bool added = false;
        foreach (var s in surfaces) added |= s.Material is not null && known.Add(s.Key);
        Diagnostics.LookTrace.Note("warm-up", "", surfaces);
        return added;
    }

    /// <summary>
    /// The frame's step: the waiting looks join the scenario before the camera, those drawn for <see cref="Frames"/> frames
    /// leave it.
    /// </summary>
    public void Frame(Rid scenario, Camera3D camera)
    {
        if (entries.Count == 0) return;
        var view = camera.IsInsideTree() ? camera.GlobalTransform : camera.Transform;
        var place = new Transform3D(Basis.FromScale(new Vector3(Scale, Scale, Scale)), view.Origin - view.Basis.Z * Distance);
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            if (e.Left-- <= 0)
            {
                Free(e);
                entries.RemoveAt(i);
                Drawn++;
                continue;
            }
            if (!e.Instance.IsValid)
            {
                Rid drawn = e.Mesh;
                if (e.Batched)
                {
                    e.Multimesh = RenderingServer.MultimeshCreate();
                    RenderingServer.MultimeshSetMesh(e.Multimesh, e.Mesh);
                    RenderingServer.MultimeshAllocateData(e.Multimesh, 1, RenderingServer.MultimeshTransformFormat.Transform3D, true, true);
                    RenderingServer.MultimeshInstanceSetTransform(e.Multimesh, 0, Transform3D.Identity);
                    RenderingServer.MultimeshInstanceSetColor(e.Multimesh, 0, Colors.White);
                    drawn = e.Multimesh;
                }
                e.Instance = RenderingServer.InstanceCreate2(drawn, scenario);
                RenderingServer.InstanceSetLayerMask(e.Instance, e.Layers);
                if (e.Materials is { } materials) Dress(e, materials);
                if (e.Skinned)
                {
                    // at rest: a skeleton at all is what gives the instance vertices of its own
                    e.Skeleton = RenderingServer.SkeletonCreate();
                    RenderingServer.SkeletonAllocateData(e.Skeleton, Bones);
                    for (int b = 0; b < Bones; b++) RenderingServer.SkeletonBoneSetTransform(e.Skeleton, b, Transform3D.Identity);
                    RenderingServer.InstanceAttachSkeleton(e.Instance, e.Skeleton);
                }
                // never culled by its size or by a box of its own shader's motion: the point is that it is drawn
                RenderingServer.InstanceSetIgnoreCulling(e.Instance, true);
            }
            RenderingServer.InstanceSetTransform(e.Instance, place);
        }
    }

    /// <summary>
    /// The world is taken away: nothing is drawn any more.
    /// </summary>
    public void Clear()
    {
        foreach (var e in entries) Free(e);
        entries.Clear();
        known.Clear();
    }

    // the bones of a drawn look's skeleton: more than any skin of the game names
    const int Bones = 256;

    static void Dress(Entry e, IReadOnlyList<Material?> materials)
    {
        if (materials.Count == 1)
        {
            if (materials[0] is { } all) RenderingServer.InstanceGeometrySetMaterialOverride(e.Instance, all.GetRid());
            return;
        }
        for (int s = 0; s < materials.Count && s < e.Held!.GetSurfaceCount(); s++)
            if (materials[s] is { } m) RenderingServer.InstanceSetSurfaceOverrideMaterial(e.Instance, s, m.GetRid());
    }

    static void Free(Entry e)
    {
        if (e.Instance.IsValid) RenderingServer.FreeRid(e.Instance);
        if (e.Multimesh.IsValid) RenderingServer.FreeRid(e.Multimesh);
        if (e.Skeleton.IsValid) RenderingServer.FreeRid(e.Skeleton);
        e.Instance = e.Multimesh = e.Skeleton = default;
    }
}
