using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Borders;

/// <summary>
/// What <see cref="IBorderPostKindRule"/> is asked: one territory border post, on the main thread.
/// </summary>
[ModApi(Since = "0.4.1")]
public readonly record struct BorderPostQuery
{
    /// <summary>
    /// The post's cell: owned, with the territory border bit (<see cref="TerritoryBorders"/>).
    /// </summary>
    public MapPos Cell { get; init; }

    /// <summary>
    /// The player whose border the post marks (0..7).
    /// </summary>
    public int Owner { get; init; }

    /// <summary>
    /// The cell's water bit (<see cref="GridBits.Water"/>).
    /// </summary>
    public bool Water { get; init; }

    /// <summary>
    /// The map as the main thread holds it (a match's grid mirror): the neighbours' owners, the ground, the heights. Null where
    /// a map is shown without a world (the map view).
    /// </summary>
    public IMapView? Map { get; init; }
}

/// <summary>
/// <c>borders.postKind</c>: the kind of a territory border post, by whose look it is drawn (<see cref="BorderLooks"/>,
/// <c>visuals/borders.xml</c>; a kind without a look is drawn with the document's default). The base game's (core.game,
/// <see cref="CoreGameBorderPostKind"/>): the original's two lists, <see cref="BorderLooks.Water"/> on a cell with the water bit,
/// <see cref="BorderLooks.Land"/> on every other (<c>PlayerBorderPoints::BuildFromMap</c> S 006d8f50). Asked on the main thread
/// for every post of a region when its posts are laid: when the map is shown and after a change of its territory or heights. A
/// presentation rule (<see cref="SlotAttribute.Presentation"/>): resolved per mod set, never recorded. A mod with posts of its
/// own wraps it and gives their kind a <c>&lt;Post&gt;</c>:
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class Palisades(IBorderPostKindRule below) : BorderPostKindLayer(below)
/// {
///     public override string Kind(in BorderPostQuery post) =>
///         !post.Water && post.Owner == 0 ? "mymod.palisade" : base.Kind(post);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4.1")]
[Slot("borders.postKind", Presentation = true)]
public interface IBorderPostKindRule
{
    /// <summary>
    /// The post's kind.
    /// </summary>
    string Kind(in BorderPostQuery post);
}

/// <summary>
/// The base game's <c>borders.postKind</c> (<see cref="IBorderPostKindRule"/>): <c>PlayerBorderPoints::BuildFromMap</c>
/// S 006d8f50 puts a cell with the water bit 0x4 into the buoys' list and every other into the land posts'.
/// </summary>
[ModApi(Since = "0.4.1")]
[SlotImplementation]
public class CoreGameBorderPostKind : IBorderPostKindRule
{
    /// <inheritdoc/>
    public virtual string Kind(in BorderPostQuery post) => post.Water ? BorderLooks.Water : BorderLooks.Land;
}
