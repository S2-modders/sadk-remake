using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine;

namespace Core.MapEditor;

public sealed partial class EditorContext
{
    ObjectChoice? objects;
    ObjectData? objectData;
    BrushStore? brushes;
    ObjectPictures? pictures;

    /// <summary>
    /// What the object list has chosen (docs/remake/map-editor.md §4.2): the section, the entry, the player, the biome.
    /// </summary>
    public ObjectChoice Objects => objects ??= new ObjectChoice(Pick);

    /// <summary>
    /// The object list's data (<c>mapeditor/objects.xml</c>): the biomes and the ground resources.
    /// </summary>
    public ObjectData ObjectData => objectData ??= ObjectData.Read(Render.Vfs);

    /// <summary>
    /// The brush list (map-editor.md §4.2): the mods' brushes and the user's
    /// (<c>&lt;user data&gt;/mapeditor/brushes/</c>). The chosen brush follows a brush of the user's that moves to the id of its
    /// new name (<see cref="BrushStore.Moved"/>).
    /// </summary>
    public BrushStore Brushes
    {
        get
        {
            if (brushes is not null) return brushes;
            brushes = BrushStore.Load(Render.Vfs, Registry,
                System.IO.Path.Combine(Sadk.Engine.UserData.Root, "mapeditor", "brushes"), m => GD.PushWarning(m));
            Pick.Brush = brushes.Follow(Pick.Brush);
            brushes.Moved += (old, now) =>
            {
                if (Pick.Brush == old) Pick.Brush = now;
            };
            return brushes;
        }
    }

    /// <summary>
    /// The object list's pictures (map-editor.md §4.2), made once and kept while the editor is open.
    /// </summary>
    public ObjectPictures Pictures => pictures ??= new ObjectPictures(this);

    /// <summary>
    /// The tint of Add's ghost object where it may stand (a light grey over its texture, <see cref="Core.Game.Rendering.ModelTint"/>).
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public Color GhostTint { get; set; } = new(0.88f, 0.92f, 0.98f, 0.35f);

    /// <summary>
    /// The tint of Add's ghost object where it may not stand.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public Color GhostRefusedTint { get; set; } = new(1f, 0.12f, 0.08f, 0.55f);

    /// <summary>
    /// The editor's own random numbers (probability, brushes, scatter): never the simulation's generator, as the original
    /// editor draws from the C runtime's <c>rand()</c> (map-editor-devtools.md §3.5), since nothing of the editor is lockstep.
    /// </summary>
    public Random ToolRandom { get; } = new();
}
