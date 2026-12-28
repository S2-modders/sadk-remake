using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// A ring on the ground, for what a mod marks in the world: under a figure, around a target, the reach of something
/// (<c>shaders/overlay/ground_ring.gdshader</c>; the base game's own markers are the selection's, <see cref="SelectionRing"/>). It finds the
/// ground under each pixel in the depth picture, so it lies on slopes, streets and walls alike, and it shows through half where a figure stands on
/// it. A node like any other: add it under the match's renderer, call <see cref="Draw"/> in the frames it moves or changes, hide it with
/// <see cref="Node3D.Visible"/>, free it when it is done.
/// <code><![CDATA[
/// c.Renderer.AddChild(ring = new GroundRing(c.Render, "Target", gaps: 4) { Ground = c.Geometry });
/// ring.Draw(places.Position(target)!.Value, radius: 1.2f, width: 0.12f, c.Colours.Of(player), turn: seconds * 0.1f);
/// ]]></code>
/// </summary>
[ModApi(Since = "0.5")]
public sealed partial class GroundRing : MeshInstance3D
{
    /// <summary>
    /// The shader; a mod changes the look of every ring by shipping the file.
    /// </summary>
    public const string ShaderPath = "shaders/overlay/ground_ring.gdshader";

    // how far above and below its middle the ground may lie in the ring
    const float Depth = 8f;

    readonly ShaderMaterial? material;

    /// <summary>
    /// The map's ground (<c>MatchContext.Geometry</c>), by which a small ring tells a slope from a figure that stands on it; without it
    /// the ring takes its uphill part for hidden and draws it weaker.
    /// </summary>
    public MapGeometry? Ground { get; init; }

    /// <summary>
    /// A ring that draws nothing (Godot makes one so).
    /// </summary>
    public GroundRing() { }

    /// <param name="render">where the shader comes from (<c>MatchContext.Render</c>)</param>
    /// <param name="name">the node's name</param>
    /// <param name="gaps">the gaps in the ring, 0 for a whole one</param>
    /// <param name="fill">how much of the ground inside is tinted, 0 to 1</param>
    public GroundRing(RenderContext render, string name, int gaps = 0, float fill = 0f)
    {
        Name = name;
        CastShadow = ShadowCastingSetting.Off;
        Mesh = new BoxMesh { Size = Vector3.One };
        Visible = false;
        TopLevel = true;
        try
        {
            material = new ShaderMaterial { Shader = render.Assets.Load<Shader>(ShaderPath, AssetKinds.Shader), RenderPriority = 10 };
        }
        catch (AssetLoadException e)
        {
            GD.PrintErr($"core.game: {ShaderPath}: {e.Message}: no ground rings");
            return;
        }
        MaterialOverride = material;
        material.SetShaderParameter("gaps", (float)gaps);
        material.SetShaderParameter("fill", fill);
    }

    /// <summary>
    /// Shows the ring there from now on.
    /// </summary>
    /// <param name="at">its middle, a point of the ground in the world</param>
    /// <param name="radius">its radius in the world's units (<c>MapGeometry.StepX</c> is a quarter of a cell's width)</param>
    /// <param name="width">the width of the line</param>
    /// <param name="colour">its colour, the alpha how strong it is</param>
    /// <param name="turn">how far a ring with gaps is turned, in whole turns</param>
    /// <param name="fill">how much of the ground inside is tinted from now on; below 0 as it was</param>
    public void Draw(Vector3 at, float radius, float width, Color colour, float turn = 0f, float fill = -1f)
    {
        if (material is null) return;
        Visible = true;
        float side = 2f * (radius + width);
        Transform = new Transform3D(Basis.FromScale(new Vector3(side, 2f * Depth, side)), at);
        material.SetShaderParameter("middle", at);
        material.SetShaderParameter("slope", new Vector2(Rise(at, new Vector3(radius, 0, 0)), Rise(at, new Vector3(0, 0, radius))));
        material.SetShaderParameter("radius", radius);
        material.SetShaderParameter("width", width);
        material.SetShaderParameter("colour", colour);
        material.SetShaderParameter("turn", turn);
        if (fill >= 0f) material.SetShaderParameter("fill", fill);
    }

    // how the ground under the ring rises along an axis
    float Rise(Vector3 at, Vector3 along)
    {
        if (Ground is not { } ground) return 0f;
        Vector3 a = at - along, b = at + along;
        return (ground.HeightAt(b.X, b.Z) - ground.HeightAt(a.X, a.Z)) / Math.Max(0.01f, 2f * along.Length());
    }
}
