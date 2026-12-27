using Core.MapEditor.Generate;
using Core.MapEditor.Mirror;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

public sealed partial class EditorContext
{
    /// <summary>
    /// What the editor's own modes were last set to (Fill, Copy, Rotate, Cliff mode, Brushes), kept in <see cref="Memory"/>.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public ModeChoices Choices { get; } = new();

    /// <summary>
    /// What Mirror was last set to.
    /// </summary>
    internal MirrorChoices Mirror { get; } = new();

    /// <summary>
    /// The Generate menu's settings, which the editor's next map takes up again.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public GeneratorMemory Generators { get; internal init; } = new();

    /// <summary>
    /// How often the kept choices are written while the editor is open, in seconds (<see cref="ToolMemory.Flush"/>; only when one
    /// changed; also when the editor closes).
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public double ChoicesEvery { get; set; } = 2;

    /// <summary>
    /// The widest seam Mirror's slider offers, in cells (<see cref="MirrorRows.Seam"/>).
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public int MaxSeam { get; set; } = 8;

    /// <summary>
    /// The frames without a picture to draw after which the object pictures' studio lets its visuals go (their meshes are copies of
    /// the models'); they are built again for the next picture.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public int PictureIdleFrames { get; set; } = 300;

    /// <summary>
    /// The side of the previews of Generate's Settings and Apply heightmap, in pixels.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public int GeneratePreviewSide { get; set; } = 160;

    /// <summary>
    /// The heights of black and white when Apply heightmap opens for the first time: the remake's design values, about the 5th and
    /// 95th percentile of the shipped maps' vertex heights (steinfjord, ship_ahoi, icicles, oases, C01: from −7500 … −5000 to 4800 …
    /// 10200, the water level at −100), so that middle gray is low land.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public (int Black, int White) HeightmapStartHeights { get; set; } = (-5000, 10000);
}

/// <summary>
/// The choices of core.mapeditor's modes that no other mode shares (docs/remake/map-editor.md §2, "The user's choices"); what they do
/// share is in <see cref="EditorContext.Tools"/> and <see cref="EditorContext.Objects"/>. A mode reads them when it is chosen and
/// when it is used, so a set value counts from the next time its panel is built.
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class ModeChoices
{
    int players = 6, erase;

    /// <summary>
    /// Fill spreads only over the clicked cell's texture.
    /// </summary>
    public bool FillTexture { get; set; }

    /// <summary>
    /// Copy's first click copies the selected cells, put down later as they lay around the clicked cell, instead of the hexagon.
    /// </summary>
    public bool CopySelection { get; set; }

    /// <summary>
    /// The players Rotate makes a map for: six triangles or three (any other number is six).
    /// </summary>
    public int RotatePlayers { get => players; set => players = value == 3 ? 3 : 6; }

    /// <summary>
    /// Cliff mode's left button removes cliffs instead of adding them.
    /// </summary>
    public bool RemoveCliffs { get; set; }

    /// <summary>
    /// The radius of Cliff mode's eraser, 0..<see cref="ToolOptions.MaxRadius"/>: its own, not the tools' shared one. At 0 it takes
    /// the one edge nearest to the cursor.
    /// </summary>
    public int CliffEraseRadius { get => erase; set => erase = Math.Clamp(value, 0, ToolOptions.MaxRadius); }

    /// <summary>
    /// The object list's sections (their ids) Brushes leaves out of its strokes.
    /// </summary>
    public ISet<string> BrushesWithout { get; } = new HashSet<string>(StringComparer.Ordinal);
}
