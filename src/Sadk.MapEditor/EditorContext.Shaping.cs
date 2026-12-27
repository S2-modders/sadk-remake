using Core.MapEditor.Objects;
using Core.MapEditor.Shaping;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Registry;
using Sadk.Formats.Gltf;
using Sadk.Formats.Settings;
using Sadk.Presentation.Assets;

namespace Core.MapEditor;

public sealed partial class EditorContext
{
    ShapingState? shaping;

    /// <summary>
    /// The cliffs drawn on the map, which stop the tools (map-editor.md §4.3, Cliff mode; <see cref="Reach"/>): the session's
    /// (<see cref="EditorSession.Cliffs"/>).
    /// </summary>
    public CliffMarks Cliffs => Session.Cliffs;

    /// <summary>
    /// What the shaping modes keep while the editor is open and another mode is chosen: the copy (Copy), the kept copies, the
    /// routes' waypoints (Routes).
    /// </summary>
    public ShapingState Shaping => shaping ??= new ShapingState { Paste = { Fronts = Fronts } };

    /// <summary>
    /// How the types of the map's objects stand and face (map-editor.md §3.4): their elements of <c>map_objects.xml</c> by the names
    /// their pictures have (<see cref="ObjectPictures.SubjectOf"/>), their models as the renderer loads them. Copy, Rotate and Mirror
    /// turn the objects by it.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public ModelFronts Fronts => fronts ??= new ModelFronts(
        type => ElementOf(type) is { } e ? ((int)e.Rot[0], (int)e.Rot[1]) : null, ModelOf, ObjectData);

    ModelFronts? fronts;

    LandscapeElement? ElementOf(RegistryEntry type) =>
        ObjectPictures.SubjectOf(type) is { Animal: false, Name: { Length: > 0 } name } ? Shown.Settings.Elements.GetValueOrDefault(name) : null;

    // a type's model; null (the renderer reports it) when it cannot be read
    SadkModel? ModelOf(RegistryEntry type)
    {
        if (ElementOf(type) is not { } element || Render.Find(element.Mesh, AssetKinds.Model) is not { } entry) return null;
        try { return (Render.Assets.Load<object>(entry.Path, AssetKinds.Model) as ModelAsset)?.Data; }
        catch (AssetLoadException) { return null; }
    }
}
