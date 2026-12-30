using System.Text;
using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

/// <summary>
/// The files of a map's own mod in the editor (<see cref="MapOwnMod"/>, docs/remake/map-editor.md §6.2): in the package under
/// <c>script/</c>, and while they are worked on in a folder of the map's own (<see cref="FolderOf"/>), laid out the same, where other
/// programs edit them. A package says with <c>scriptApi="csharp-1"</c> in <c>map.xml</c> that it has C# among them.
/// </summary>
[ModApi(Since = "0.3")]
public static class ScriptFiles
{
    /// <summary>
    /// The manifest's <c>scriptApi</c> of a map with a C# script.
    /// </summary>
    public const string Api = "csharp-1";

    /// <summary>
    /// The folder of the files in a package.
    /// </summary>
    public const string PackageFolder = MapOwnMod.Folder;

    // in the folder: the hash of the files as the map's package last had them
    const string BaseFile = ".saved";

    /// <summary>
    /// Whether a path in a package is a C# file of the map.
    /// </summary>
    public static bool IsCode(string path) => MapOwnMod.IsCode(path);

    internal static bool HasApi(XElement? manifest) => (string?)manifest?.Attribute("scriptApi") == Api;

    /// <summary>
    /// The manifest a package's is made from, with the script API its files have: <see cref="Api"/> with C# files, and no longer that
    /// without any.
    /// </summary>
    internal static XElement? NoteApi(XElement? manifest, IEnumerable<string> files)
    {
        bool code = files.Any(IsCode);
        if (code == HasApi(manifest)) return manifest;
        var noted = manifest is null ? new XElement("Map") : new XElement(manifest);
        noted.SetAttributeValue("scriptApi", code ? Api : null);
        return noted;
    }

    /// <summary>
    /// The folder in which the mod of the map of a name is worked on, <c>&lt;user data&gt;/map-scripts/&lt;name&gt;</c>.
    /// </summary>
    public static string FolderOf(string map) => Path.Combine(UserData.Root, "map-scripts", map);

    /// <summary>
    /// The mod's files in a folder by their paths in a package, in path order: what <see cref="MapOwnMod.IsFile"/> takes, but no hidden
    /// ones. Null when the folder is not there.
    /// </summary>
    public static List<MapScriptFile>? Read(string folder)
    {
        if (!Directory.Exists(folder)) return null;
        var files = new List<MapScriptFile>();
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var path = PackageFolder + Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (MapOwnMod.IsFile(path) && !Path.GetFileName(path).StartsWith('.')) files.Add(new MapScriptFile(path, File.ReadAllBytes(file)));
        }
        return files.OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The files of a folder that are no part of the mod, by their paths in it: what lies where the game does not look (a definition
    /// outside <c>defs/</c>, a picture in the root), and a <c>mod.xml</c>, which the map stands for. The project and hidden files are left out.
    /// </summary>
    public static IReadOnlyList<string> Strays(string folder) => !Directory.Exists(folder) ? [] :
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))
            .Where(f => !MapOwnMod.IsFile(PackageFolder + f) && !f.Split('/').Any(p => p.StartsWith('.') || p is "bin" or "obj")
                        && Path.GetExtension(f).ToLowerInvariant() is not (".csproj" or ".sln" or ".slnx" or ".user"))
            .Order(StringComparer.Ordinal).ToList();

    /// <summary>
    /// The place of a file of the mod in a folder; a path that leads out of it is refused.
    /// </summary>
    internal static string PathIn(string folder, string name)
    {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, name[PackageFolder.Length..]));
        return path.StartsWith(root, StringComparison.Ordinal) ? path : throw new InvalidDataException($"{name} leads out of the script's folder");
    }

    internal static void Write(string folder, MapScriptFile file)
    {
        var path = PathIn(folder, file.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, file.Code);
    }

    /// <summary>
    /// Makes the folder hold these files and no other of the mod's.
    /// </summary>
    internal static void WriteAll(string folder, IReadOnlyList<MapScriptFile> files)
    {
        Directory.CreateDirectory(folder);
        foreach (var old in Read(folder)!)
            if (files.All(f => f.Name != old.Name)) File.Delete(PathIn(folder, old.Name));
        foreach (var f in files) Write(folder, f);
    }

    /// <summary>
    /// Whether the folder's files were made from these, the files the map's package has: then what differs was written since, and the
    /// folder is the newer one.
    /// </summary>
    public static bool ComesFrom(string folder, IReadOnlyList<MapScriptFile> package)
    {
        var note = Path.Combine(folder, BaseFile);
        return File.Exists(note) && File.ReadAllText(note).Trim() == MatchMaps.HashOf(package);
    }

    /// <summary>
    /// Notes that the map's package has these files now (<see cref="ComesFrom"/>).
    /// </summary>
    internal static void NoteSaved(string folder, IReadOnlyList<MapScriptFile> package) => File.WriteAllText(Path.Combine(folder, BaseFile), MatchMaps.HashOf(package));

    internal static bool Same(IReadOnlyList<MapScriptFile> a, IReadOnlyList<MapScriptFile> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Name == p.Second.Name && p.First.Code.AsSpan().SequenceEqual(p.Second.Code));

    /// <summary>
    /// A file name's C# file in a package: <c>waves</c> and <c>waves.cs</c> are <c>script/waves.cs</c>; null for a name no file can have.
    /// </summary>
    public static string? NameOf(string text)
    {
        var name = EditorMaps.Sanitize(text);
        if (name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) name = name[..^3].TrimEnd('.', ' ');
        return name.Length == 0 || name.StartsWith('.') ? null : $"{PackageFolder}{name}.cs";
    }

    /// <summary>
    /// Where in a package a file from anywhere goes by its kind, under its own name: C# to the mod's root, definitions to <c>defs/</c>,
    /// pictures, sounds and texts to their folders in the game's file system, Lua to the data stage or the libraries; anything else is an
    /// asset. A name with folders in it (<c>client/Panel.cs</c>, <c>assets/game/gfx/blast.png</c>) says the place itself. Null for a name
    /// no file can have, or a place the game does not read.
    /// </summary>
    public static string? PlaceOf(string name)
    {
        name = name.Replace('\\', '/').Trim('/');
        if (name.Contains('/'))
        {
            var parts = name.Split('/');
            var place = PackageFolder + string.Join('/', parts.Select(EditorMaps.Sanitize));
            return parts.All(p => EditorMaps.Sanitize(p) is { Length: > 0 } clean && !clean.StartsWith('.')) && MapOwnMod.IsFile(place) ? place : null;
        }
        var file = EditorMaps.Sanitize(name);
        var ending = Path.GetExtension(file).ToLowerInvariant();
        if (file.Length == ending.Length || file.StartsWith('.')) return null;
        return ending is "" or ".cs" ? NameOf(file) : PackageFolder + ending switch
        {
            ".xml" when file.Equals(Sadk.Engine.Intents.IntentTable.FileName, StringComparison.OrdinalIgnoreCase) => "",
            ".xml" => "defs/",
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".tga" or ".dds" or ".bmp" or ".svg" => "assets/game/gfx/",
            ".ogg" or ".wav" or ".mp3" => "assets/game/sound/",
            ".txt" => "assets/game/language/en/",
            ".lua" when Path.GetFileNameWithoutExtension(file).ToLowerInvariant() is "data" or "data-updates" or "data-final-fixes" or "settings" => "data/",
            ".lua" => "scripts/",
            _ => "assets/",
        } + file;
    }

    /// <summary>
    /// A text as a C# name: its letters and digits, each part with a capital.
    /// </summary>
    internal static string Identifier(string text, string fallback)
    {
        var name = new StringBuilder();
        bool start = true;
        foreach (char ch in text)
        {
            if (!char.IsAsciiLetterOrDigit(ch)) { start = true; continue; }
            name.Append(start ? char.ToUpperInvariant(ch) : ch);
            start = false;
        }
        return name.Length == 0 ? fallback : char.IsAsciiDigit(name[0]) ? "Map" + name : name.ToString();
    }

    /// <summary>
    /// The first script of a map, to be changed: a quest for the first player with the map's first named point as its place, and a
    /// timer that ends it. It compiles and can be played as it is.
    /// </summary>
    /// <param name="map">the map's name, the class's</param>
    /// <param name="points">the names of the map's points</param>
    public static string Template(string map, IReadOnlyList<string> points)
    {
        string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        string place = points.Count > 0 ? $", Place({Quote(points[0])})" : "";
        string known = points.Count > 0
            ? $"// the map's named points: {string.Join(", ", points.Select(p => $"Place({Quote(p)})"))}"
            : "// points that are named in the map editor (the mode Points) are found with Place(\"name\")";
        return $$"""
            // The script of this map. The game makes one object of the class for each match and calls its On… methods; anything
            // later is asked for with After, Every, When and On. Save this file and start a test play to see a change.
            // This folder is a mod that only this map has: further files may hold whatever a mod does (sacrifices, buildings, systems,
            // changed rules), with definitions in defs/ and pictures, sounds and texts in assets/.
            // The guide: sdk/README.md in the game's folder, "A map's script" and "A map's own mod".
            {{known}}
            public sealed class {{Identifier(map, "MyMap")}} : MapScript
            {
                // [Saved]: a saved game keeps it
                [Saved] int minutes;

                protected override void OnStarted()
                {
                    AddQuest("Hold out for five minutes"{{place}});
                    Every(60, MinutePassed);
                }

                void MinutePassed()
                {
                    minutes++;
                    var quest = GetQuest("Hold out for five minutes");
                    quest.Progress = $"{minutes}/5";
                    if (minutes < 5) return;

                    Cancel(MinutePassed);
                    quest.Finish();
                    foreach (int player in HumanPlayers) Win(player);
                }
            }

            """.ReplaceLineEndings("\n");
    }

    /// <summary>
    /// A first file of definitions: a sacrifice, commented out, that the map's script carries out.
    /// </summary>
    public static string Definitions() => """
        <Defs>
          <!-- What this map adds to the game, or changes in it. The guide: sdk/README.md in the game's folder, "Content in XML".
               A new thing's key begins with "thismap.".

               A sacrifice the map's script carries out: in the script, "protected override void OnSacrifice(RunningSacrifice sacrifice)".
               The picture is the file assets/game/gfx/blast.png of this folder.

          <Sacrifice key="thismap.blast" Name="The big blast" Description="Blows up the stones around the temple."
                     IconTexture="blast.png" Duration="20" RegenerationDelay="6000">
            <Costs><Item Good="goldBav" Amount="5"/></Costs>
            <NamedEffects><Effect use="sacrifice.functionRunScript"/></NamedEffects>
          </Sacrifice>
          <Update kind="tribe" key="bavarians"><OfferedSacrifices><Add>thismap.blast</Add></OfferedSacrifices></Update>
          -->
        </Defs>

        """.ReplaceLineEndings("\n");

    /// <summary>
    /// A further file of a script: an empty class.
    /// </summary>
    public static string Empty(string name) => $$"""
        // a class the map's script uses; what a saved game keeps of it is marked [Saved]
        public sealed class {{Identifier(name, "Helper")}}
        {
        }

        """.ReplaceLineEndings("\n");
}
