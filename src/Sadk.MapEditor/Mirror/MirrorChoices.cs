using Core.MapEditor.Shaping;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Mirror;

/// <summary>
/// What Mirror was last set to (<see cref="EditorContext.Mirror"/>): the choices <see cref="MirrorMode.Keep"/> names are kept between
/// sessions and runs, the centre and the rectangle belong to the open map.
/// </summary>
internal sealed class MirrorChoices
{
    /// <summary>
    /// "Turn a part over" instead of "Make the map fair".
    /// </summary>
    public bool Turning { get; set; }

    /// <summary>
    /// The symmetry chosen; null before the first look at the panel.
    /// </summary>
    public MirrorSymmetry? Symmetry { get; set; }

    /// <summary>
    /// The cell the lines go through; null: the map's middle.
    /// </summary>
    public MapPos? Centre { get; set; }

    /// <summary>
    /// What the mirror applies to besides the layers.
    /// </summary>
    public MirrorRows Rows { get; } = new();

    /// <summary>
    /// The part turned over, once <see cref="HasPart"/>.
    /// </summary>
    public PartTurn Part { get; } = new() { From = new MapPos(-1, -1), To = new MapPos(-1, -1) };

    /// <summary>
    /// A rectangle was drawn or typed.
    /// </summary>
    public bool HasPart { get; set; }
}
