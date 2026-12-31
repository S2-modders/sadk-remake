using System.Xml.Linq;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor;

/// <summary>
/// A session the editor put aside, to take it up again with <c>core.mapeditor.open?resume=true</c>: File, New's empty map (the
/// editor opens on it as on a map read from a package) and the map left for a test play (map-editor.md §8). It keeps what a new
/// view of the session needs to look as the editor was left: the mode, the overlays shown, the sidecar parts' state (their
/// <see cref="MapPackages.EditorXml"/>, read back as a package's would be), the way back out of the editor and the camera. It
/// lasts as long as the mod set; what lasts longer is <see cref="KeptSession"/>.
/// </summary>
internal sealed record EditorStash(EditorSession Session, string? Mode, IReadOnlyList<string>? Overlays, XElement? Sidecar, string? Back,
    (Vector3 Focus, float Yaw, float Pitch, float Distance)? Camera)
{
    /// <summary>
    /// Puts the camera where it was; false when the stash keeps no camera (a new map: the camera frames it as at an open).
    /// </summary>
    public bool Pose(OrbitCamera camera)
    {
        if (Camera is not { } c) return false;
        camera.Focus = c.Focus;
        camera.Yaw = c.Yaw;
        camera.Pitch = c.Pitch;
        camera.Distance = c.Distance;
        camera.Apply();
        return true;
    }
}

/// <summary>
/// Test play (docs/remake/map-editor.md §8): the edited map started as a free game without saving it, at once or after the free
/// game's setup, and back into the editor where it was left. The map is written as a package in memory (as Save writes it, without the preview) and served by a layer of
/// the file system of its own (<see cref="LayerName"/>, under <c>maps/</c>, above the saved maps so the edited state wins over a
/// saved one of the same name); the match is <c>core.game.match</c> on it with <see cref="Slots"/> and the way back
/// <c>core.mapeditor.resume</c>, which takes the session up again (<see cref="EditorStash"/>) with its history, mode, overlays and
/// camera. The world the editor edits is not touched by the match: the match builds its own from the package.
/// </summary>
internal static class TestPlayMaps
{
    /// <summary>
    /// The name of the test play's layer of the file system.
    /// </summary>
    public const string LayerName = "core.mapeditor:testplay";

    /// <summary>
    /// The logical path of the map a test play runs: a name of its own, so a saved map's caches never answer for it.
    /// </summary>
    public static string PathOf(string name) => $"maps/{TestName(name)}{AssetKinds.Map.Extensions[0]}";

    static string TestName(string name) => "~test_" + name;

    /// <summary>
    /// Serves a package in memory as <see cref="PathOf"/> its name, replacing the test play's earlier map. Returns the logical path. The
    /// layer stays when the mod set is switched for the map.
    /// </summary>
    public static string Mount(VirtualFileSystem vfs, string name, byte[] package)
    {
        Unmount(vfs);
        var path = PathOf(name);
        vfs.Mount(new MemoryLayer(LayerName, path, package));
        return path;
    }

    /// <summary>
    /// Takes the test play's map out of the file system.
    /// </summary>
    public static void Unmount(VirtualFileSystem vfs)
    {
        if (LayerOf(vfs) is { } old) vfs.Unmount(old);
    }

    static MemoryLayer? LayerOf(VirtualFileSystem vfs) => vfs.Layers.OfType<MemoryLayer>().FirstOrDefault();

    /// <summary>
    /// Keeps a session with the package it was written into, for the case that the mod set is switched before the editor is back.
    /// </summary>
    public static void Keep(VirtualFileSystem vfs, EditorStash session, string? says = null, (string Title, string Text)? report = null)
    {
        if (LayerOf(vfs) is { } layer) layer.Kept = KeptSession.Of(session, layer.Path, layer.Bytes) with { Says = says, Report = report };
    }

    /// <summary>
    /// The session kept with the package served; null without one.
    /// </summary>
    public static KeptSession? Kept(VirtualFileSystem vfs) => LayerOf(vfs)?.Kept;

    /// <summary>
    /// The session is open again: it is no longer kept, while its package stays, which it was read from.
    /// </summary>
    public static void Took(VirtualFileSystem vfs)
    {
        if (LayerOf(vfs) is { } layer) layer.Kept = null;
    }

    /// <summary>
    /// The players of a test play (the remake's choice, map-editor.md §8): a slot for each start position of the map, the first the
    /// local human, the others computer players; the slots without a start position closed. A slot keeps the map's tribe when it
    /// names one the registry has; otherwise the registry's tribes are dealt in the order of their ids. Written as
    /// <c>core.game.match</c>'s <c>slots</c> (<see cref="MatchSetups.ParseSlots"/>); empty when the map has no start position.
    /// </summary>
    /// <param name="starts">the map's start positions</param>
    /// <param name="mapSlots">the slots the map stores (<see cref="Core.Game.Map.MapInfoState.Slots"/>)</param>
    /// <param name="registry">the mod set's registry</param>
    public static string Slots(int starts, IReadOnlyList<MatchSlot> mapSlots, Registry registry)
    {
        var tribes = registry.EntriesById(BaseKinds.Tribe).Where(e => e.Definition is TribeDef).ToList();
        starts = Math.Min(starts, MatchSetup.SlotCount);
        if (starts == 0 || tribes.Count == 0) return "";
        var slots = new List<string>();
        for (int i = 0; i < MatchSetup.SlotCount; i++)
        {
            if (i >= starts)
            {
                slots.Add("closed");
                continue;
            }
            int own = i < mapSlots.Count ? mapSlots[i].Tribe : -1;
            var tribe = tribes.FirstOrDefault(t => t.Id == own) ?? tribes[i % tribes.Count];
            slots.Add($"{(i == 0 ? "human" : "computer")}:{tribe.Key}");
        }
        return string.Join(",", slots);
    }

    /// <summary>
    /// The intent that starts the test play's match on a mounted package: with the local player a god (his buildings complete, his
    /// stores full) and without the fog of war, so that the author sees at once how the map plays out; a match as players have it is
    /// the test play with setup.
    /// </summary>
    public static string MatchIntent(string path, string slots) =>
        $"core.game.match?map={Uri.EscapeDataString(path)}&slots={Uri.EscapeDataString(slots)}&god=true&reveal=true&back={Back}&loading=true";

    /// <summary>
    /// The way back from a test play's match into the editor.
    /// </summary>
    public const string Back = "core.mapeditor.resume";

    /// <summary>
    /// What the free game's setup emits in place of <c>core.game.match</c> for a test play with setup (map-editor.md §8): the
    /// editor's handler puts the session aside and starts the match.
    /// </summary>
    public const string StartIntent = "core.mapeditor.testplay.start";

    /// <summary>
    /// The package held in memory, at its logical path, with the session it was written from.
    /// </summary>
    sealed class MemoryLayer : VfsLayer
    {
        public MemoryLayer(string name, string path, byte[] bytes) : base(name)
        {
            Path = path;
            Bytes = bytes;
            Add(path, bytes.Length, DateTime.UtcNow);
        }

        public string Path { get; }
        public byte[] Bytes { get; }
        public KeptSession? Kept { get; set; }

        public override Stream Open(VfsEntry entry) => new MemoryStream(Bytes, writable: false);

        public override byte[] ReadAllBytes(VfsEntry entry) => Bytes;
    }
}
