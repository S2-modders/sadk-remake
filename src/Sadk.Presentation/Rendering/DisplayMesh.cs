using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// A mesh of the world made ready for the display pass (<see cref="DisplayPass"/>, <c>shaders/sadk/display_mesh.gdshaderinc</c>;
/// docs/remake/renderer.md §16.2). Godot's canvas knows neither depth nor a near plane, so every triangle becomes four
/// vertices that only say which triangle it is and which of them they are, the corners of what the near plane can leave of it, and
/// the shader takes the triangle's own corners from <see cref="Data"/>. A line is made the same way: its four vertices are the
/// corners of the band the shader draws along it.
/// </summary>
public sealed class DisplayMesh
{
    /// <summary>
    /// The floats of one corner: its position, a fourth value, and four more. In a surface of the world these are u, the normal
    /// and v; in a coloured one (<see cref="Coloured"/>) the open edges and the colour.
    /// </summary>
    public const int Stride = 8;

    // the rows of the texture; more triangles stand in further columns
    const int Rows = 4096;

    /// <summary>
    /// The mesh a <see cref="DisplayItem"/> draws.
    /// </summary>
    public Rid Mesh { get; }

    /// <summary>
    /// The shader's <c>display_mesh</c>: two texels a corner, a triangle's (or a line's) beside one another; the triangles stand
    /// under one another, and in further columns when they are many.
    /// </summary>
    public Texture2D Data { get; }

    /// <param name="arrays">a surface's arrays of triangles (<c>Mesh.ArrayType</c>): positions and indices, with normals and
    /// texture coordinates or without</param>
    /// <exception cref="ArgumentException">no triangle</exception>
    public DisplayMesh(Godot.Collections.Array arrays) : this(Corners(arrays), 3) { }

    /// <param name="corners">the corners, <see cref="Stride"/> floats each</param>
    /// <param name="each">how many of them make one shape: 3 a triangle, 2 a line</param>
    /// <exception cref="ArgumentException">no triangle, no line</exception>
    public DisplayMesh(ReadOnlySpan<float> corners, int each)
    {
        int floats = each * Stride, shapes = corners.Length / floats;
        if (shapes == 0) throw new ArgumentException("nothing to draw", nameof(corners));
        var (rows, columns) = Layout(shapes);
        var bytes = new byte[rows * columns * floats * sizeof(float)];
        var into = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
        for (int i = 0; i < shapes; i++) corners.Slice(i * floats, floats).CopyTo(into[((i % rows * columns + i / rows) * floats)..]);
        Data = ImageTexture.CreateFromImage(Image.CreateFromData(2 * each * columns, rows, false, Image.Format.Rgbaf, bytes));
        var vertices = new Vector2[shapes * 4];
        for (int i = 0; i < vertices.Length; i++) vertices[i] = new Vector2(i / 4, i % 4);
        var indices = new int[shapes * 6];
        ReadOnlySpan<int> fan = [0, 1, 2, 0, 2, 3];
        for (int i = 0; i < indices.Length; i++) indices[i] = i / 6 * 4 + fan[i % 6];
        Mesh = RenderingServer.MeshCreate();
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Godot.Mesh.ArrayType.Index] = indices;
        MeshSurfaces.Add(Mesh, RenderingServer.PrimitiveType.Triangles, arrays, RenderingServer.ArrayFormat.FlagUse2DVertices);
    }

    /// <summary>
    /// The rows and columns of the texture that holds so many triangles or lines.
    /// </summary>
    public static (int Rows, int Columns) Layout(int shapes)
    {
        int rows = Math.Min(shapes, Rows);
        return (rows, (shapes + rows - 1) / rows);
    }

    static float[] Corners(Godot.Collections.Array arrays)
    {
        var positions = arrays[(int)Godot.Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Godot.Mesh.ArrayType.Normal].AsVector3Array();
        var uvs = arrays[(int)Godot.Mesh.ArrayType.TexUV].AsVector2Array();
        var indices = arrays[(int)Godot.Mesh.ArrayType.Index].AsInt32Array();
        var floats = new float[indices.Length / 3 * 3 * Stride];
        for (int i = 0; i < floats.Length / Stride; i++)
        {
            int v = indices[i];
            Put(floats.AsSpan(i * Stride), positions[v], uvs.Length > 0 ? uvs[v].X : 0, normals.Length > 0 ? normals[v] : Vector3.Up, uvs.Length > 0 ? uvs[v].Y : 0);
        }
        return floats;
    }

    static void Put(Span<float> into, Vector3 p, float w, Vector3 q, float u)
    {
        (into[0], into[1], into[2], into[3]) = (p.X, p.Y, p.Z, w);
        (into[4], into[5], into[6], into[7]) = (q.X, q.Y, q.Z, u);
    }

    /// <summary>
    /// The corners of a coloured surface: positions, three a triangle (<paramref name="each"/> 3) or two a line (2), and a
    /// colour each. The fourth value of a triangle's corners tells which of its edges are open, of no other triangle: bit i for
    /// the one across from corner i. A shader softens them, as the 3D scene's anti-aliasing does the edges there.
    /// </summary>
    public static float[] Coloured(IReadOnlyList<Vector3> positions, IReadOnlyList<Color> colours, int each)
    {
        var floats = new float[positions.Count / each * each * Stride];
        var edges = new Dictionary<(Vector3, Vector3), int>();
        int count = floats.Length / Stride;
        if (each == 3)
            for (int i = 0; i < count; i++) edges[Across(i)] = edges.GetValueOrDefault(Across(i)) + 1;
        for (int i = 0; i < count; i++)
        {
            int open = 0;
            if (each == 3)
                for (int k = 0; k < 3; k++)
                    if (edges[Across(i / 3 * 3 + k)] == 1) open |= 1 << k;
            var c = colours[i];
            Put(floats.AsSpan(i * Stride), positions[i], open, new Vector3(c.R, c.G, c.B), c.A);
        }
        return floats;

        (Vector3, Vector3) Across(int corner)
        {
            int first = corner / 3 * 3;
            var (a, b) = (positions[first + (corner + 1 - first) % 3], positions[first + (corner + 2 - first) % 3]);
            return a < b ? (a, b) : (b, a);
        }
    }

    /// <summary>
    /// The colour to give the display pass for a surface that is to look as an unshaded one does in the 3D scene. A shader there
    /// takes a vertex's colour for linear light and mixes it with the ground's light, which comes out much lighter than the
    /// colour's numbers say, and the map editor's marks have their colours from that picture. The display pass mixes display
    /// values: this is the colour and the alpha whose mix comes nearest to the scene's over grounds of display values 0.1 to 0.7
    /// (least squares; exact for an opaque colour).
    /// </summary>
    public static Color AsInTheScene(Color c)
    {
        const int grounds = 7;
        const float middle = 0.4f, step = 0.1f;
        float a = Math.Clamp(c.A, 0, 1);
        // the scene's picture of each channel as a line over the ground's value: one slope for all three, as the blend has it
        float along = 0, square = 0;
        var mean = Vector3.Zero;
        for (int i = 0; i < grounds; i++)
        {
            float off = (i - grounds / 2) * step;
            float ground = new Color(middle + off, 0, 0).SrgbToLinear().R * (1 - a);
            var seen = new Color(ground + a * c.R, ground + a * c.G, ground + a * c.B).LinearToSrgb();
            mean += new Vector3(seen.R, seen.G, seen.B) / grounds;
            along += (seen.R + seen.G + seen.B) / 3 * off;
            square += off * off;
        }
        float slope = along / square, alpha = 1 - slope;
        if (alpha < 1e-4f) return c with { A = 0 };
        var own = ((mean - Vector3.One * (slope * middle)) / alpha).Clamp(Vector3.Zero, Vector3.One);
        return new Color(own.X, own.Y, own.Z, alpha);
    }

    /// <summary>
    /// Gives the mesh back; nothing draws it any more.
    /// </summary>
    public void Free() => RenderingServer.FreeRid(Mesh);
}
