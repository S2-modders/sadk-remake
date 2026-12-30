using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// Check map's rule of the map's own mod (docs/remake/map-editor.md §6.2): its C# compiles, what the compiler warns of, its XML reads, and
/// that a Lua script beside a C# one does not run.
/// </summary>
[ModApi(Since = "0.3")]
public static class ScriptChecks
{
    /// <summary>
    /// The check's id in <see cref="MapChecks.Registry"/>.
    /// </summary>
    public const string CheckId = "core.mapeditor.check.scripts";

    internal static void Register(Sadk.Engine.Mods.Registrar to) => to.Register(MapChecks.Registry, new MapCheck(CheckId, 495, Run) { RunsIn = f => f.Scripts });

    public static IEnumerable<MapProblem> Run(MapCheckInput input)
    {
        if (input.Scripts.Count == 0) yield break;
        foreach (var d in Problems(input.Name ?? "", input.Scripts, input.ScriptBuild))
            yield return new MapProblem(d.Severity == DiagnosticSeverity.Error ? ProblemLevel.Error : ProblemLevel.Warning, MapScriptBuild.Line(d), null);
        if (input.Scripts.Any(f => ScriptFiles.IsCode(f.Name)) && HasLua(input.Package)) yield return new MapProblem(ProblemLevel.Warning, Locale.Fetch("!core.mapeditor.scripts.luatoo"), null);
    }

    /// <summary>
    /// What is wrong with the files of a map's own mod: what the compiler says, and the XML files that do not read. What a definition says is
    /// checked when the mod is loaded.
    /// </summary>
    /// <param name="map">the map's name</param>
    /// <param name="files">the files by their paths in the package</param>
    /// <param name="build">the compiler of the loaded set; null: the code is not checked</param>
    [ModApi(Since = "0.5")]
    public static IReadOnlyList<Diagnostic> Problems(string map, IReadOnlyList<Sadk.Engine.Simulation.MapScriptFile> files, MapScriptBuild? build)
    {
        var found = files.Any(f => ScriptFiles.IsCode(f.Name)) && build is not null ? build.Check(map, files).ToList() : [];
        foreach (var f in files.Where(f => f.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            try { System.Xml.Linq.XDocument.Load(new MemoryStream(f.Code)); }
            catch (System.Xml.XmlException e) { found.Add(new Diagnostic(MapOwnMod.Id, DiagnosticSeverity.Error, $"{f.Name}({e.LineNumber},{e.LinePosition})", e.Message)); }
        return found;
    }

    // the map's main Lua script, as the game finds it (MatchMaps): script/<name>.lua
    static bool HasLua(byte[]? package)
    {
        if (package is null) return false;
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(package), System.IO.Compression.ZipArchiveMode.Read);
        string name = (string?)MapFormats.Manifest(package)?.Attribute("name") ?? "";
        return zip.Entries.Any(e => string.Equals(e.FullName.Replace('\\', '/'), $"script/{name}.lua", StringComparison.OrdinalIgnoreCase));
    }
}
