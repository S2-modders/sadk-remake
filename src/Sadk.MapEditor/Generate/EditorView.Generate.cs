namespace Core.MapEditor;

/// <summary>
/// Generate, Generate map's new map (docs/remake/map-editor.md §3, Generate): opened as File, New opens one.
/// </summary>
public sealed partial class EditorView
{
    /// <summary>
    /// Leaves the map for a new one, after asking about unsaved changes: <paramref name="make"/> builds the new map's session (null:
    /// nothing happens), which the editor then opens with the mode and the overlays kept, as File, New does.
    /// </summary>
    internal void OpenNewSession(Func<EditorSession?> make) => AskUnsaved(() =>
    {
        if (Context is not { } c || make() is not { } session) return;
        OpenNew(c, session);
    });
}
