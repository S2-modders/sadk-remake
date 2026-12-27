using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// One surface of a look as the graphics driver tells looks apart: its material, the vertex arrays its mesh has and whether a
/// skeleton moves it. Two surfaces with the same <see cref="Key"/> are drawn with the same pipelines, whatever their textures
/// and values, so one of them drawn ahead of its use (<see cref="PipelineWarmup"/>) serves both.
/// </summary>
[ModApi(Since = "0.4.1")]
public readonly record struct LookSurface
{
    /// <summary>
    /// A surface drawn with <paramref name="material"/>, its mesh's vertex arrays <paramref name="format"/>.
    /// </summary>
    public LookSurface(Material? material, long format) => (Material, Format) = (material, format);

    /// <summary>
    /// The material the surface is drawn with, an override included; none draws nothing of its own.
    /// </summary>
    public Material? Material { get; init; }

    /// <summary>
    /// The mesh's vertex arrays (<c>ArrayMesh.SurfaceGetFormat</c>; 0 for one of Godot's own shapes).
    /// </summary>
    public long Format { get; init; }

    /// <summary>
    /// Whether the instance has a skeleton: Godot then draws vertices it wrote itself, another format.
    /// </summary>
    public bool Skinned { get; init; }

    /// <summary>
    /// What decides the surface's pipelines: its shader, its vertex arrays, its skeleton. (The state of the frame it is drawn
    /// into, such as the anti-aliasing, decides too, and is the same for every look.)
    /// </summary>
    public (ulong Shader, long Format, bool Skinned) Key => (Material switch
    {
        ShaderMaterial { Shader: { } shader } => shader.GetInstanceId(),
        // Godot writes one shader for the standard materials of the same features
        BaseMaterial3D m => (ulong)(uint)HashCode.Combine(m.Transparency, m.ShadingMode, m.BlendMode, m.CullMode, m.DepthDrawMode, m.VertexColorUseAsAlbedo, m.NoDepthTest),
        { } other => other.GetInstanceId(),
        null => 0,
    }, Format, Skinned);

    /// <summary>
    /// The shader's place (<c>shaders/buildings/house.gdshader</c>), for a report; the material's type where it has none.
    /// </summary>
    public string Shader => Material switch
    {
        ShaderMaterial { Shader: { } shader } => shader.ResourcePath is { Length: > 0 } path ? path.Replace("res://", "") : "a shader without a file",
        { } other => other.GetClass(),
        null => "no material",
    };

    /// <summary>
    /// The surfaces of a mesh.
    /// </summary>
    /// <param name="mesh">the mesh</param>
    /// <param name="materials">the materials drawn in place of the surfaces' own, one per surface, or a single one for all of
    /// them (an instance's material override); none for the surfaces' own</param>
    /// <param name="skinned">whether the instance has a skeleton</param>
    public static LookSurface[] Of(Mesh mesh, IReadOnlyList<Material?>? materials = null, bool skinned = false)
    {
        var surfaces = new LookSurface[mesh.GetSurfaceCount()];
        for (int s = 0; s < surfaces.Length; s++)
        {
            var over = materials is { Count: 1 } ? materials[0] : materials is not null && s < materials.Count ? materials[s] : null;
            surfaces[s] = new LookSurface(over ?? mesh.SurfaceGetMaterial(s), mesh is ArrayMesh a ? (long)a.SurfaceGetFormat(s) : 0) { Skinned = skinned };
        }
        return surfaces;
    }
}
