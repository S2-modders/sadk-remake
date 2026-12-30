using System.Xml.Linq;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

/// <summary>
/// The editor's session as it lasts over a switch of the mod set (docs/remake/map-editor.md §6.2, §8). A test play of a map whose own mod was
/// changed loads the mods again, and with them goes everything made of them: the world, its edits, the undo steps. What stays is the map
/// as it stood, written as a package (served as <see cref="Map"/>), and here what no package holds; the editor makes the session again
/// from both (<see cref="Into"/>). It holds nothing of a mod. While the set stays the same, the session itself is taken up again
/// (<see cref="EditorStash"/>), undo steps and all.
/// </summary>
/// <param name="Map">the logical path the package is served as (<see cref="TestPlayMaps.PathOf"/>)</param>
/// <param name="Package">its bytes</param>
internal sealed record KeptSession(string Map, byte[] Package)
{
    public required string Name { get; init; }
    public required bool IsNew { get; init; }
    public required bool Unsaved { get; init; }
    public required string? PackagePath { get; init; }
    public required byte[]? Identity { get; init; }
    public required string Format { get; init; }
    public required MapMods Mods { get; init; }
    public required MapCodeTrust CodeTrust { get; init; }
    public required IReadOnlyDictionary<string, byte[]> LeftOut { get; init; }

    /// <summary>
    /// The files of the map's own mod when the package does not hold them as the session had them; null: it does.
    /// </summary>
    public IReadOnlyList<MapScriptFile>? Scripts { get; init; }

    public string? ScriptFolder { get; init; }
    public string? Mode { get; init; }
    public IReadOnlyList<string>? Overlays { get; init; }
    public XElement? Sidecar { get; init; }
    public string? Back { get; init; }
    public (Vector3 Focus, float Yaw, float Pitch, float Distance)? Camera { get; init; }

    /// <summary>
    /// What the status bar says once the session is open again; null for a map that was not open before.
    /// </summary>
    public string? Says { get; init; }

    /// <summary>
    /// A text to show with it, with its title: a new map's import report.
    /// </summary>
    public (string Title, string Text)? Report { get; init; }

    /// <summary>
    /// What a session keeps, with the view's part of it (<paramref name="view"/>).
    /// </summary>
    public static KeptSession Of(EditorStash view, string map, byte[] package)
    {
        var s = view.Session;
        return new KeptSession(map, package)
        {
            Name = s.Name, IsNew = s.IsNew, Unsaved = s.History.Unsaved, PackagePath = s.PackagePath, Identity = s.Identity, Format = s.Format.Id,
            Mods = s.Mods, CodeTrust = s.CodeTrust, LeftOut = new Dictionary<string, byte[]>(s.LeftOut), Scripts = s.UnwrittenScripts,
            ScriptFolder = s.ScriptFolder, Mode = view.Mode, Overlays = view.Overlays, Sidecar = view.Sidecar, Back = view.Back, Camera = view.Camera,
        };
    }

    /// <summary>
    /// Gives a session read from the package what is kept beside it, and the view's part of it back.
    /// </summary>
    public EditorStash Into(EditorSession session)
    {
        session.PackagePath = PackagePath;
        session.Name = Name;
        session.IsNew = IsNew;
        session.Identity = Identity;
        session.Unwritten = Package;
        session.Format = MapFormats.Find(Format) ?? session.Format;
        foreach (var (path, bytes) in LeftOut) session.LeftOut[path] = bytes;
        session.ReadMods(Mods);
        session.TakeKept(CodeTrust, Scripts, ScriptFolder);
        if (Unsaved) session.History.Touch();
        return new EditorStash(session, Mode, Overlays, Sidecar, Back, Camera);
    }
}
