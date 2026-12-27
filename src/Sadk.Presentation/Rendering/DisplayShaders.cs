using System.Text.RegularExpressions;
using System.Xml.Linq;
using Sadk.Engine.Assets;
using Sadk.Formats.Resources;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// Which of an element's two shaders is drawn where the renderer has a display pass (<see cref="DisplayPass"/>;
/// docs/remake/renderer.md §16.2). A layer that can be drawn there has a <c>canvas_item</c> shader for it beside its
/// <c>spatial</c> one, and a mod may change the look of either. What a mod changed last is what is seen: when it changed the 3D
/// shader alone, the element stays in the 3D scene, where that shader draws it, and the log says so.
/// </summary>
public static partial class DisplayShaders
{
    // shared by both kinds of shader, and the engine's: no look of an element
    const string Shared = "shaders/sadk/";

    [GeneratedRegex("""^\s*#include\s+"vfs://([^"]+)"[ \t]*$""", RegexOptions.Multiline)]
    private static partial Regex Include();

    /// <summary>
    /// Why an element is not drawn by its display shader: one of <paramref name="scene"/>, the shaders of the 3D scene that draw
    /// it otherwise, or a file one of them includes, comes from a mod above everything that <paramref name="display"/> is made of.
    /// Null when the display shader stands.
    /// </summary>
    public static string? Overruled(VirtualFileSystem vfs, string display, params ReadOnlySpan<string> scene)
    {
        var shown = Newest(vfs, display);
        foreach (var path in scene)
            if (Newest(vfs, path) is { } changed && (shown is null || changed.Layer > shown.Value.Layer))
                return $"{changed.File} comes from {vfs.Layers[changed.Layer].Name}, which has no {display}";
        return null;
    }

    /// <summary>
    /// A presentation document as the lowest layer has it, before any mod: what it names there beside the merged one tells
    /// what a mod changed.
    /// </summary>
    public static XDocument? Shipped(VirtualFileSystem vfs, string document)
    {
        foreach (var entry in vfs.FindAll(document))
        {
            using var s = vfs.Open(entry);
            return XDocument.Load(s);
        }
        return null;
    }

    // the highest layer a shader or one of its includes comes from
    static (int Layer, string File)? Newest(VirtualFileSystem vfs, string shader)
    {
        if (vfs.Resolve(shader, AssetKinds.Shader) is not { } first) return null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var open = new Queue<VfsEntry>();
        open.Enqueue(first);
        (int Layer, string File)? newest = null;
        while (open.TryDequeue(out var file))
        {
            if (!seen.Add(file.Path)) continue;
            int layer = IndexOf(vfs.Layers, file.Layer);
            if (newest is null || layer > newest.Value.Layer) newest = (layer, file.Path);
            string folder = LogicalPath.Directory(file.Path);
            string code = ShaderIncludeLines.MakeAbsolute(System.Text.Encoding.UTF8.GetString(vfs.ReadAllBytes(file)), "vfs://" + folder, out _);
            foreach (Match m in Include().Matches(code))
                if (!m.Groups[1].Value.StartsWith(Shared, StringComparison.OrdinalIgnoreCase) && vfs.Find(m.Groups[1].Value) is { } included)
                    open.Enqueue(included);
        }
        return newest;
    }

    static int IndexOf(IReadOnlyList<VfsLayer> layers, VfsLayer layer)
    {
        for (int i = 0; i < layers.Count; i++)
            if (layers[i] == layer) return i;
        return -1;
    }
}
