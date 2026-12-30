using Sadk.Engine.Mods;
using Sadk.Engine.Intents;

namespace Core.MapEditor;

/// <summary>
/// The own mod of a map (docs/remake/map-editor.md §6.2): Edit, Script mod (<see cref="ScriptsDialog"/>), Check map's rule of it
/// (<see cref="ScriptChecks"/>) and the dialog's changes as intents, for script flows and mods.
/// </summary>
public sealed partial class MapEditorMod
{
    partial void LoadScripts(Registrar to, List<IDisposable> registrations)
    {
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(ScriptsDialog.DialogId, "!core.mapeditor.scripts.title", 120, c => new ScriptsDialog(c)) { RemakeOnly = true });
        ScriptChecks.Register(to);
    }

    /// <summary>
    /// <c>core.mapeditor.scripts.new {name?}</c>: a new C# file in the folder of the map's mod, the first from the template, or with a name
    /// that ends in <c>.xml</c> a new file of definitions.
    /// </summary>
    [Handler("core.mapeditor.scripts.new")]
    void NewScript(ScriptParams p)
    {
        if (View?.Context is { } c) EditorView.NewScript(c, p.Name);
    }

    /// <summary>
    /// <c>core.mapeditor.scripts.add {file, name?}</c>: a file from this computer into the map's mod, where files of its kind lie
    /// (<see cref="ScriptFiles.PlaceOf"/>), over one of the same name.
    /// </summary>
    [Handler("core.mapeditor.scripts.add")]
    void AddScript(ScriptFileParams p)
    {
        if (View?.Context is { } c) EditorView.AddScript(c, p.File, p.Name);
    }

    /// <summary>
    /// <c>core.mapeditor.scripts.remove {name}</c>: takes a file out of the map's mod.
    /// </summary>
    [Handler("core.mapeditor.scripts.remove")]
    void RemoveScript(ScriptParams p)
    {
        if (View?.Context is { } c && ScriptFiles.PlaceOf(p.Name ?? "") is { } file) EditorView.RemoveScript(c, file);
    }

    /// <summary>
    /// <c>core.mapeditor.scripts.load</c>: loads the map's mod as its files are now (<see cref="EditorView.LoadOwnMod"/>).
    /// </summary>
    [Handler("core.mapeditor.scripts.load")]
    void LoadOwnMod() => View?.LoadOwnMod();
}

/// <summary>
/// The parameters of <c>core.mapeditor.scripts.new</c> and <c>core.mapeditor.scripts.remove</c>: the file's name, a C# file's with or without
/// <c>.cs</c>, or its path in the mod (<c>client/Panel.cs</c>).
/// </summary>
public sealed record ScriptParams(string? Name = null);

/// <summary>
/// The parameters of <c>core.mapeditor.scripts.add</c>: the file on this computer, and its name in the map when it is to be another.
/// </summary>
public sealed record ScriptFileParams(string File, string? Name = null);
