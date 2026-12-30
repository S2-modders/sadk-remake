namespace Core.MapEditor;

/// <summary>
/// What the File menu keeps of a session (docs/remake/map-editor.md §3, File): the name the map is saved under and whether it
/// has a file yet.
/// </summary>
public sealed partial class EditorSession
{
    // where the map lies as a file: one object for the sessions of one map (a resize makes a new session for the world of the
    // new size, and its Undo shows the old one again: both save to the same place)
    sealed class FilePlace
    {
        public string? Name;
        public bool IsNew;
        public string? PackagePath;
        public byte[]? Identity;
        public Dictionary<string, byte[]> LeftOut = new(StringComparer.Ordinal);
        public byte[]? Unwritten;
    }

    /// <summary>
    /// The package the session was made again from after a switch of the mod set (<see cref="KeptSession"/>), until the map is saved: it
    /// holds the edited state of the files a save carries over, which the package on disk does not. Null when the one on disk does.
    /// </summary>
    internal byte[]? Unwritten { get => file.Unwritten; set => file.Unwritten = value; }

    /// <summary>
    /// The package's own <c>assets/</c> files that a save in a format without them left out of the package on disk
    /// (<see cref="MapFormats.Kept"/>): kept here, so a change back to a format that holds them (the format change's Undo
    /// after a save) writes them again.
    /// </summary>
    internal Dictionary<string, byte[]> LeftOut => file.LeftOut;

    FilePlace file = new();

    /// <summary>
    /// The map's name: the package's and the map file's base name (<c>maps/&lt;name&gt;.sadkmap</c>,
    /// <c>world/&lt;name&gt;.s2m</c>), which the map info carries too (map-format.md §7 X2). The opened map's name until the map is
    /// saved under another: its package's file name, since Save writes to the file of that name (a copy of a package made in
    /// the maps folder keeps the inner name of the map it was copied from, and must not be saved over that map); for a map
    /// without a package the map info's name. Files and folders are named after it, so what no file name has is taken out of
    /// the one a map brings.
    /// </summary>
    public string Name
    {
        get => file.Name ?? (PackagePath is { } package && EditorMaps.Sanitize(Path.GetFileNameWithoutExtension(package)) is { Length: > 0 } read ? read
            : EditorMaps.Sanitize(Opened.Info.Name) is { Length: > 0 } own ? own : Path.GetFileNameWithoutExtension(Loaded.Ref.Path));
        set => file.Name = value;
    }

    /// <summary>
    /// Whether the map has no package of its own yet (File, New): Save asks for a name first.
    /// </summary>
    public bool IsNew { get => file.IsNew; set => file.IsNew = value; }

    /// <summary>
    /// The logical path of the package the map was last read from or written to (<c>maps/&lt;name&gt;.sadkmap</c>), null for a new
    /// map.
    /// </summary>
    public string? PackagePath { get => file.PackagePath; set => file.PackagePath = value; }

    /// <summary>
    /// The map's identity (the map info's UUID, map-format.md §7 X18) given when it was saved under another name than the one
    /// it was read under: every later save writes it instead of the read map's. Null while the map keeps its identity.
    /// </summary>
    internal byte[]? Identity { get => file.Identity; set => file.Identity = value; }

    // a resize's new session saves where the old one does, also after a save under another name and the resize's Undo
    void ShareFile(EditorSession before) => file = before.file;

    /// <summary>
    /// The editor's file read with the map (<c>editor.xml</c> of the package; null when it had none), whose parts are handed to
    /// the registered sidecar parts when the editor opens (<see cref="MapEditorParts.Sidecar"/>).
    /// </summary>
    public System.Xml.Linq.XElement? SidecarRead { get; set; }

    /// <summary>
    /// Every event the world announced since it was built, in order: what a new view of the session (the editor taken up again
    /// after a test play) hands its feeds, since the world runs no tick and re-announces nothing by itself.
    /// </summary>
    internal List<Sadk.Engine.Simulation.SimEvent> Journal { get; } = new();

    // the journal's length after it was last brought down to what a replay takes
    int journalKept;

    /// <summary>
    /// Keeps the world's events of a frame in the <see cref="Journal"/>: without the map's changes, which no replay takes, and
    /// brought down to what <see cref="Replay"/> gives whenever it has doubled, so a long session's fills and undos do not
    /// stay in memory as events of entities that are gone.
    /// </summary>
    internal void Record(IReadOnlyList<Sadk.Engine.Simulation.SimEvent> events)
    {
        foreach (var e in events)
            if (e is not Sadk.Engine.Simulation.MapChanged) Journal.Add(e);
        if (Journal.Count < 2 * journalKept + 4096) return;
        var kept = Replay();
        Journal.Clear();
        Journal.AddRange(kept);
        journalKept = Journal.Count;
    }

    /// <summary>
    /// The journal as a new view's feeds take it: without the map's changes (the view reads the grids as they are) and without
    /// the entities that are gone, so the feeds see the world's entities as they stand now, each announced as it was.
    /// </summary>
    internal Sadk.Engine.Simulation.SimEvent[] Replay()
    {
        var last = new Dictionary<Sadk.Engine.Simulation.EntityId, bool>();
        foreach (var e in Journal)
            switch (e)
            {
                case Sadk.Engine.Simulation.EntityAdded a: last[a.Id] = true; break;
                case Sadk.Engine.Simulation.EntityRemoved r: last[r.Id] = false; break;
            }
        return Journal.Where(e => e switch
        {
            Sadk.Engine.Simulation.MapChanged => false,
            Sadk.Engine.Simulation.EntityAdded a => last[a.Id],
            Sadk.Engine.Simulation.EntityRemoved r => last[r.Id],
            _ => true,
        }).ToArray();
    }
}
