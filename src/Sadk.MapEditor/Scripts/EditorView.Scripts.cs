using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// The own mod of the open map (<see cref="MapOwnMod"/>, docs/remake/map-editor.md §6.2): its script and content, the files in a folder of
/// the map's own, checked for their author, and what follows from a map being opened, saved and test played.
/// </summary>
public sealed partial class EditorView
{
    // the map was opened: a folder whose files were made from the map's own goes on being the scripts' place
    static void OpenScripts(EditorContext c)
    {
        var s = c.Session;
        if (s.ScriptFolder is not null || s.IsNew || !s.Format.Scripts) return;
        var folder = ScriptFiles.FolderOf(s.Name);
        try
        {
            if (ScriptFiles.Read(folder) is not { } there) return;
            bool same = ScriptFiles.Same(there, s.Scripts);
            if (!same && !ScriptFiles.ComesFrom(folder, s.Scripts)) return;
            s.UseScriptFolder(folder, keep: true);
            if (!same) c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.newer"), folder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"core.mapeditor: the script folder {folder} does not read: {e.Message}"); }
    }

    // the map was saved: the folder goes with its name
    static void ScriptsSaved(EditorContext c)
    {
        if (c.Session.ScriptsSavedAs(c.Session.Name) is null || ScriptFolder(c) is not { } folder) return;
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.moved"), folder));
    }

    // a mod with errors would end a test play on a message once the mods are gone: the errors are shown here
    bool ScriptsCompile(EditorContext c)
    {
        if (!c.Session.Format.Scripts || CheckScripts(c) is not { } found || found.All(d => d.Severity != DiagnosticSeverity.Error)) return true;
        OpenDialog(ScriptsDialog.DialogId);
        c.Say("!core.mapeditor.scripts.notest");
        return false;
    }

    /// <summary>
    /// The errors and warnings of the open map's own mod (<see cref="ScriptChecks.Problems"/>), and the files of its folder that are no part
    /// of it; null when it has none.
    /// </summary>
    internal static IReadOnlyList<Diagnostic>? CheckScripts(EditorContext c)
    {
        var s = c.Session;
        var files = s.ReadScriptFolder();
        var strays = s.ScriptFolder is { } folder ? ScriptFiles.Strays(folder) : [];
        if (files.Count + strays.Count == 0) return null;
        return [.. ScriptChecks.Problems(s.Name, files, c.Mod.MatchScripts?.Code), .. strays.Select(f =>
            new Diagnostic(MapOwnMod.Id, DiagnosticSeverity.Warning, f, Locale.Fetch(f == "mod.xml" ? "!core.mapeditor.scripts.nomodxml" : "!core.mapeditor.scripts.stray")))];
    }

    /// <summary>
    /// Makes sure the scripts have their folder, with the project beside them; the folder, or null with the reason said. A
    /// folder of the map's name that holds other files than the map's is not taken: the map's files would be written over
    /// them and the rest deleted, so only <paramref name="overwrite"/> (the dialog's question, answered yes) does that.
    /// </summary>
    internal static string? ScriptFolder(EditorContext c, bool overwrite = false)
    {
        var s = c.Session;
        if (!s.Format.Scripts)
        {
            c.Say("!core.mapeditor.remakeonly");
            return null;
        }
        if (s.IsNew)
        {
            c.Say("!core.mapeditor.scripts.savefirst");
            return null;
        }
        var folder = s.ScriptFolder ?? ScriptFiles.FolderOf(s.Name);
        if (s.ScriptFolder is null && !overwrite && ScriptFiles.Read(folder) is { Count: > 0 } there && !ScriptFiles.Same(there, s.Scripts))
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.other"), folder));
            return null;
        }
        if (s.ScriptFolder is null) s.UseScriptFolder(folder, keep: false);
        Directory.CreateDirectory(folder);
        c.Mod.MatchScripts?.Code?.WriteProject(folder, s.Name);
        return folder;
    }

    /// <summary>
    /// A new file of the map's mod: C# (the first is the template, <see cref="ScriptFiles.Template"/>, a further one an empty class), or
    /// definitions when the name ends in <c>.xml</c> (<see cref="ScriptFiles.Definitions"/>). Says what it did.
    /// </summary>
    internal static void NewScript(EditorContext c, string? name)
    {
        var s = c.Session;
        bool first = !s.ReadScriptFolder().Any(f => ScriptFiles.IsCode(f.Name));
        if (ScriptFiles.PlaceOf(name is { Length: > 0 } ? name : first ? "Start" : "Helper") is not { } file
            || !file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            c.Say("!core.mapeditor.scripts.noname");
            return;
        }
        if (s.Scripts.Any(f => string.Equals(f.Name, file, StringComparison.OrdinalIgnoreCase)))
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.exists"), file));
            return;
        }
        if (ScriptFolder(c) is not { } folder) return;
        var points = s.World.System<Core.Game.Map.MapPoints>().All.Select(p => p.Name).ToList();
        var text = !ScriptFiles.IsCode(file) ? ScriptFiles.Definitions() : first ? ScriptFiles.Template(s.Name, points)
            : ScriptFiles.Empty(Path.GetFileNameWithoutExtension(file));
        s.PutScript(new MapScriptFile(file, System.Text.Encoding.UTF8.GetBytes(text)));
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.made"), ScriptFiles.PathIn(folder, file)));
    }

    /// <summary>
    /// Adds a file from anywhere under its own name, or another, where files of its kind lie (<see cref="ScriptFiles.PlaceOf"/>); one of
    /// that name is written over.
    /// </summary>
    internal static void AddScript(EditorContext c, string source, string? name)
    {
        if (ScriptFiles.PlaceOf(name is { Length: > 0 } ? name : Path.GetFileName(source)) is not { } file)
        {
            c.Say("!core.mapeditor.scripts.noname");
            return;
        }
        byte[] code;
        try { code = File.ReadAllBytes(source); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            c.Say(e.Message);
            return;
        }
        if (ScriptFolder(c) is null) return;
        c.Session.PutScript(new MapScriptFile(file, code));
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.added"), file[ScriptFiles.PackageFolder.Length..]));
    }

    internal static void RemoveScript(EditorContext c, string name)
    {
        if (c.Session.ReadScriptFolder().All(f => f.Name != name)) return;
        c.Session.RemoveScript(name);
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.removed"), name[ScriptFiles.PackageFolder.Length..]));
    }
}
