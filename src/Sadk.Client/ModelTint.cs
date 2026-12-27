using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering;

/// <summary>
/// A tint over a model's texture (<c>shaders/sadk/tint.gdshaderinc</c>): the texture's colour drawn toward the tint's by its alpha,
/// before the light. The shaders of the map objects, the animals and ships and the houses read it from their material, so it is set
/// on materials made for one picture (a preview, <see cref="Previews.ModelPreview"/>), never on the shared ones the map is drawn with.
/// A mod's shader that includes <c>objects/common.gdshaderinc</c> has it too.
/// </summary>
[ModApi(Since = "0.4.1")]
public static class ModelTint
{
    /// <summary>
    /// The shader parameter's name.
    /// </summary>
    public const string Parameter = "model_tint";

    /// <summary>
    /// No tint: the model as it is.
    /// </summary>
    public static Color None => new(0, 0, 0, 0);

    /// <summary>
    /// Sets the tint of some materials (those with a shader).
    /// </summary>
    public static void Set(IEnumerable<Material> materials, Color tint)
    {
        var value = new Vector4(tint.R, tint.G, tint.B, tint.A);
        foreach (var m in materials)
            if (m is ShaderMaterial shader) shader.SetShaderParameter(Parameter, value);
    }
}
