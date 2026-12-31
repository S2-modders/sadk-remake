using System.Text.RegularExpressions;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The cutouts' smoothed edge (docs/remake/renderer.md §12) in the shaders each renderer compiles.
/// </summary>
public sealed class CutoutShaderTests
{
    // either of them switches Godot's edge code on
    static bool SmoothsItsEdge(string text) => Regex.IsMatch(text, @"\bALPHA_(ANTIALIASING_EDGE|TEXTURE_COORDINATE)\b");

    static List<string> Smoothed(string renderer) =>
        ShaderSources.SpatialShaders().Where(s => SmoothsItsEdge(ShaderSources.For(s, renderer))).ToList();

    /// <summary>
    /// Godot's Mobile renderer smooths the edge with a 16-bit <c>fwidth</c>, which is no valid SPIR-V and crashed Intel's Linux
    /// driver: no shader may ask for it there.
    /// </summary>
    [Fact]
    public void NoShaderSmoothsACutoutEdgeOnMobile() => Assert.Empty(Smoothed("mobile"));

    /// <summary>
    /// The other renderers keep the smoothed edge: the houses, the map objects, the characters.
    /// </summary>
    [Theory]
    [InlineData("forward_plus")]
    [InlineData("compatibility")]
    public void TheCutoutsKeepTheirSmoothedEdgeElsewhere(string renderer)
    {
        var smoothed = Smoothed(renderer);
        foreach (var shader in new[] { "buildings/house", "objects/tree_cutout", "objects/impostor", "characters/animal", "characters/ship", "characters/ship_frame" })
            Assert.Contains($"shaders/{shader}.gdshader", smoothed);
    }
}
