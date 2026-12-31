using Godot;

namespace Sadk.Viewer;

/// <summary>
/// The viewer's shaders, loaded from <c>res://shaders/</c> (the sources and what they port are described in each file).
/// Variants of one shader are chosen by preprocessor defines in front of an include of its <c>.gdshaderinc</c>.
/// </summary>
public static class ShaderFiles
{
    public static readonly Shader Settler = GD.Load<Shader>("res://shaders/settler.gdshader");
    public static readonly Shader Building = GD.Load<Shader>("res://shaders/building.gdshader");
    public static readonly Shader BuildingCut = GD.Load<Shader>("res://shaders/building_cut.gdshader");

    /// <summary>
    /// The shader of a model's material (<c>object.gdshaderinc</c>): opaque, cut out at alpha 0.5 where its texture has
    /// alpha, or a building's ground decal, blended.
    /// </summary>
    public static readonly Shader Object = Variant(""), ObjectCutout = Variant("ALPHA_TEST"), Decal = Variant("DECAL");

    static Shader Variant(string define) => new()
    {
        Code = $"shader_type spatial;\n{(define.Length > 0 ? $"#define {define}\n" : "")}#include \"res://shaders/object.gdshaderinc\"\n",
    };
}
