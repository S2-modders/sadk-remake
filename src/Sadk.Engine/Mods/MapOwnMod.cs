using System.Security.Cryptography;
using System.Xml.Linq;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;

namespace Sadk.Engine.Mods;

/// <summary>
/// The mod a map has of its own (docs/remake/map-editor.md §6.2): the files under <c>script/</c> of its package, loaded for this map
/// alone and gone with it. It is a mod like any other (C# of both sides, definitions, data-stage Lua, assets, patches, intents,
/// Harmony), without a <c>mod.xml</c>: the map is what says its name, and it comes after every other mod of the set and may use them
/// all without naming them.
/// <code><![CDATA[
/// script/Start.cs                                C# of the simulation: the map's MapScript, systems, commands, slots, a mod's entry
///                                                point; in as many files and folders as one likes
/// script/client/Panel.cs                         C# of the client side: it may use Godot, and the simulation's classes of the map
/// script/defs/sacrifices.xml                     definitions
/// script/data/data.lua                           data-stage Lua
/// script/assets/game/gfx/blast.png               assets, by their paths in the game's file system
/// script/assets/game/language/en/thismap.txt     texts
/// script/patches/…, script/scripts/…, script/intents.xml
/// ]]></code>
/// Its id is <see cref="Id"/> in every map, so what a mod names after itself (a system, a setting, an intent:
/// <c>thismap.quarry</c>) stays the same when the map gets another name or its files go into another map. The map script in Lua
/// (<c>script/&lt;map&gt;.lua</c> and the files beside it) is no part of it.
/// </summary>
[ModApi(Since = "0.5")]
public static class MapOwnMod
{
    /// <summary>
    /// The id of every map's own mod.
    /// </summary>
    public const string Id = "thismap";

    /// <summary>
    /// The folder of a map package its files lie in.
    /// </summary>
    public const string Folder = "script/";

    /// <summary>
    /// The folder of its C# files that belong to the client side.
    /// </summary>
    public const string ClientFolder = Folder + "client/";

    /// <summary>
    /// The names of its assemblies, the same for every map: only one map's mod is loaded at a time.
    /// </summary>
    internal const string Assembly = "MapScript", ClientAssembly = "MapScript.Client";

    // what a mod's folder holds beside its code (mods.md §2)
    static readonly string[] Folders = ["defs/", "data/", "assets/", "patches/", "scripts/"];

    /// <summary>
    /// Whether a path in a map package is a file of the map's own mod.
    /// </summary>
    public static bool IsFile(string path)
    {
        if (!path.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)) return false;
        var rest = path[Folder.Length..];
        // what an editor's build leaves beside the sources is no file of the mod, as in a source mod's folder
        if (rest.Split('/').SkipLast(1).Any(part => part.StartsWith('.') || part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase)))
            return false;
        return rest.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || rest.Equals(Intents.IntentTable.FileName, StringComparison.OrdinalIgnoreCase)
            || Folders.Any(f => rest.StartsWith(f, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether a path in a map package is a C# file of the map's own mod, which runs only once the player allowed it.
    /// </summary>
    public static bool IsCode(string path) => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && IsFile(path);

    /// <summary>
    /// Whether a path in a map package is a C# file of its client side.
    /// </summary>
    public static bool IsClientCode(string path) => IsCode(path) && path.StartsWith(ClientFolder, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The mod of a map's files, or null when it has none.
    /// </summary>
    /// <param name="package">the package's logical path, for messages</param>
    /// <param name="map">the map's name, the mod's title</param>
    /// <param name="files">the package's files (<see cref="IsFile"/>)</param>
    internal static ModSource? Of(string package, string map, IReadOnlyList<MapScriptFile> files)
    {
        if (files.Count == 0) return null;
        // laid out as a mod's folder: the code keeps its path in the package, by which the compiler's lines name it
        var laid = files.ToDictionary(f => IsCode(f.Name) ? f.Name : f.Name[Folder.Length..], f => f.Code, StringComparer.Ordinal);
        var manifest = Manifest(files);
        laid["mod.xml"] = System.Text.Encoding.UTF8.GetBytes(manifest.ToString());
        var place = $"{package}/{Folder.TrimEnd('/')}";
        // the title is no part of the mod.xml the hash is over: a map saved under another name has the same mod
        manifest.AddFirst(new XElement("Title", map.Length > 0 ? map : Id));
        return new ModSource
        {
            Manifest = ModManifest.Parse(manifest.ToString(), place), Origin = ModOrigin.Map, Location = place, OfMap = true,
            CodeHash = MatchMaps.HashOf(files.Where(f => IsCode(f.Name))),
            Files = () => new MemoryLayer($"map:{Id}", laid),
        };
    }

    static XElement Manifest(IReadOnlyList<MapScriptFile> files)
    {
        var code = new XElement("Assemblies");
        if (files.Any(f => IsCode(f.Name) && !IsClientCode(f.Name)))
            code.Add(new XElement("SimulationSources", new XAttribute("name", Assembly), Folder));
        if (files.Any(f => IsClientCode(f.Name)))
            code.Add(new XElement("ClientSources", new XAttribute("name", ClientAssembly), ClientFolder));
        // a mod's content hash leaves out its assets and its client code (mods.md §9.1); here a changed picture gives another
        // mod too, so that the set is loaded again for it
        return new XElement("Mod", new XAttribute("id", Id), new XAttribute("version", "1.0.0"),
            code, new XElement("Content", new XAttribute("sha256", MatchMaps.HashOf(files))));
    }
}
