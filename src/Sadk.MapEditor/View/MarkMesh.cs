using Core.Game.Rendering;
using Godot;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor;

/// <summary>
/// The mesh of a mark (<see cref="GroundMarks"/>), given vertex by vertex as Godot's <see cref="ImmediateMesh"/> takes it, and
/// its picture in the display pass (docs/remake/renderer.md §16.2): there a mark lies over the additive sheets of the map objects
/// (the highland's and the lava's fog) and under the particles, as its render priority has it in the 3D scene.
/// </summary>
public sealed class MarkMesh
{
    readonly ImmediateMesh mesh = new();
    readonly List<DisplayMeshInstance.Part> parts = new();
    readonly List<Vector3> positions = new();
    readonly List<Color> colours = new();
    Mesh.PrimitiveType primitive;
    bool onTop;
    Color colour = Colors.White;

    /// <summary>
    /// Begins a surface of triangles, lines or a strip of lines; <paramref name="onTop"/>: drawn through the hills.
    /// </summary>
    public void SurfaceBegin(Mesh.PrimitiveType primitive, bool onTop = false)
    {
        if (primitive is not (Mesh.PrimitiveType.Triangles or Mesh.PrimitiveType.Lines or Mesh.PrimitiveType.LineStrip))
            throw new ArgumentException($"a mark is made of triangles or lines, not of {primitive}", nameof(primitive));
        (this.primitive, this.onTop) = (primitive, onTop);
        positions.Clear();
        colours.Clear();
    }

    /// <summary>
    /// The colour of the vertices that follow.
    /// </summary>
    public void SurfaceSetColor(Color colour) => this.colour = colour;

    public void SurfaceAddVertex(Vector3 at)
    {
        positions.Add(at);
        colours.Add(colour);
    }

    /// <summary>
    /// Ends the surface; one without a triangle or a line is left out.
    /// </summary>
    public void SurfaceEnd()
    {
        int each = primitive == Mesh.PrimitiveType.Triangles ? 3 : 2;
        if (positions.Count < each) return;
        mesh.SurfaceBegin(primitive, GroundMarks.Material(onTop));
        for (int i = 0; i < positions.Count; i++)
        {
            mesh.SurfaceSetColor(colours[i]);
            mesh.SurfaceAddVertex(positions[i]);
        }
        mesh.SurfaceEnd();
        if (primitive == Mesh.PrimitiveType.LineStrip)
        {
            Double(positions);
            Double(colours);
        }
        if (GroundMarks.DisplayMaterial(each == 2, onTop) is { } material)
            parts.Add(new(DisplayMesh.Coloured(positions, colours.ConvertAll(DisplayMesh.AsInTheScene), each), each, material, onTop ? DrawOrder.DisplayMarksOnTop : DrawOrder.DisplayMarks));
        colour = Colors.White;

        // the strip's lines one by one
        static void Double<T>(List<T> strip)
        {
            var points = strip.ToArray();
            strip.Clear();
            for (int i = 0; i + 1 < points.Length; i++)
            {
                strip.Add(points[i]);
                strip.Add(points[i + 1]);
            }
        }
    }

    /// <summary>
    /// The node that draws it.
    /// </summary>
    public MeshInstance3D Instance() => new DisplayMeshInstance { Mesh = mesh, Parts = parts, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
}
