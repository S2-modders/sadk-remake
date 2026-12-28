using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Formats.Install;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// What a world renderer reads from the loaded mod set: the file system, the asset cache, the frozen registry and the
/// presentation documents as the mods merged and patched them. Any mod's <c>ModContext</c> makes one, so another mod (a
/// map editor) draws maps through core.game's renderer the same way the map view does:
/// <code><![CDATA[
/// var rc = new RenderContext(ctx);
/// var map = MapData.Load(rc, "maps/MP_2P_steinfjord.sadkmap");
/// var renderer = new MapRenderer(rc, rc.Settings);
/// AddChild(renderer);
/// renderer.Show(map);
/// ]]></code>
/// What a world reads once per context (core.game's parsed settings XML) is kept with <see cref="Shared{T}"/>.
/// </summary>
public sealed class RenderContext
{
    readonly Dictionary<string, Texture2D?> textures = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Cubemap?> cubes = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> reported = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> logged = new(StringComparer.Ordinal);
    readonly Dictionary<Type, object> shared = new();
    BareNameIndex? names;

    public VirtualFileSystem Vfs { get; }

    /// <summary>
    /// The shared cache the game loads its textures, shaders, models and sounds through (<c>Assets.Load&lt;Shader&gt;(path,
    /// AssetKinds.Shader)</c>), a mod's own files among them: one object per file for everybody.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.5")]
    public AssetCache Assets { get; }

    public Sadk.Engine.Registry.Registry Registry { get; }
    public PresentationDocuments? Documents { get; }

    /// <summary>
    /// The run's render settings (<see cref="RenderSettings.Current"/>): what the player chose in the options screen and
    /// the game keeps in <c>settings.xml</c>.
    /// </summary>
    public RenderSettings Settings => RenderSettings.Current;

    /// <summary>
    /// Problems met while loading (a texture that is missing or does not load), each once.
    /// </summary>
    public List<string> Log { get; } = new();

    public RenderContext(ModContext ctx)
        : this(ctx.Vfs, ctx.Assets ?? throw new InvalidOperationException("rendering needs the game's asset cache"), ctx.Registry, ctx.Documents) =>
        services = ctx.Services;

    // the mod set's services, whose presentation rules the context hands on (null: a context made from its parts)
    readonly ServiceContainer? services;

    /// <summary>
    /// The presentation rules of the mod set (docs/remake/mod-api.md M2; the set's <c>PresentationRules</c> service), what a
    /// presentation part fetches its rules from once when it is made; <see cref="Sadk.Engine.Simulation.PresentationRules.Empty"/>
    /// for a context made from its parts or before the set's rules are resolved.
    /// </summary>
    public Sadk.Engine.Simulation.PresentationRules Rules =>
        services?.Get<Sadk.Engine.Simulation.PresentationRules>() ?? Sadk.Engine.Simulation.PresentationRules.Empty;

    public RenderContext(VirtualFileSystem vfs, AssetCache assets, Sadk.Engine.Registry.Registry registry, PresentationDocuments? documents)
    {
        Vfs = vfs;
        Assets = assets;
        Registry = registry;
        Documents = documents;
    }

    /// <summary>
    /// One object of a type per context, made on first use (a world's parsed settings, read once for every renderer and
    /// map that shares the context).
    /// </summary>
    public T Shared<T>(Func<T> create) where T : class
    {
        if (shared.TryGetValue(typeof(T), out var o)) return (T)o;
        var made = create();
        shared[typeof(T)] = made;
        return made;
    }

    /// <summary>
    /// A presentation document by its logical path: merged and patched when the mod set has documents, else the top layer's
    /// file; null when no layer has it.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public System.Xml.Linq.XDocument? Document(string logicalPath)
    {
        if (Documents is not null) return Documents.Get(logicalPath);
        if (Vfs.Find(logicalPath) is not { } e) return null;
        using var s = Vfs.Open(e);
        return System.Xml.Linq.XDocument.Load(s);
    }

    /// <summary>
    /// Writes to the game's log what the mods' documents and files get wrong (a name nobody declares, a number that is none), each
    /// line once: the debug panel shows the same lines, but only while it is open and only its first ones.
    /// </summary>
    public void LogProblems(params IEnumerable<string> problems)
    {
        foreach (var p in problems)
            if (logged.Add(p)) LogLine(p);
    }

    /// <summary>
    /// Where <see cref="LogProblems"/> writes: the console and the game's log file (<c>logs/godot.log</c> of the user folder).
    /// </summary>
    public Action<string> LogLine { get; init; } = static line => GD.PrintErr(line);

    /// <summary>
    /// The file an original reference names (<c>[data]\map\textures\x.dds</c>): <c>[data]</c> is the original's
    /// <c>data\game</c>, so the logical path <c>game/map/textures/x.dds</c> (<see cref="OriginalReference.ToLogical"/>; a
    /// reference without the prefix as written) comes first, by stem, so a converted or replaced format is found; then the
    /// original's bare-name rule over every layer (docs/remake/assets.md §5.4), which the shipped data relies on in a few
    /// places; then a reference written <c>data\...</c> without the prefix, read below <c>[data]</c>
    /// (<see cref="OriginalReference.WithDataPrefix"/>). The file found gives way to the player's language's variant when a
    /// layer has one (<see cref="Sadk.Engine.Text.TextService.LocalizedPath"/>).
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.5")]
    public VfsEntry? Find(string reference, AssetKind kind)
    {
        var e = FindAsWritten(reference, kind);
        return e is not null && Sadk.Engine.Text.Locale.Current?.LocalizedPath(e.Path) is { } own && Vfs.Resolve(own, kind) is { } variant ? variant : e;
    }

    VfsEntry? FindAsWritten(string reference, AssetKind kind)
    {
        if (Vfs.Resolve(reference, kind) is { } e) return e;
        names ??= new BareNameIndex(Vfs.EnumerateFiles().Select(f => f.Path));
        if (names.Resolve(OriginalReference.BelowData(reference)) is { } found) return Vfs.Resolve(found, kind);
        return OriginalReference.WithDataPrefix(reference) is { } below ? Vfs.Resolve(OriginalReference.ToLogical(below), kind) : null;
    }

    /// <summary>
    /// A texture by an original reference, loaded through the asset cache; null (reported once) when it is missing or
    /// does not load.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.5")]
    public Texture2D? Texture(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        if (textures.TryGetValue(reference, out var t)) return t;
        textures[reference] = t = Load<Texture2D>(reference);
        return t;
    }

    /// <summary>
    /// The logical path of a material map beside a texture, or null when the file system has none (a generated one from
    /// the conversion, or a mod's): the picture <c>&lt;name&gt;&lt;suffix&gt;.&lt;ext&gt;</c> in the texture's folder, the suffix one
    /// of <see cref="Sadk.Formats.Images.Materials.MaterialMaps"/> (<c>.normal</c>: the normal's x and y in red and green;
    /// <c>.surface</c>: the roughness in red, the occlusion in green; <c>.height</c>: a tiling texture's height, white the
    /// top). Read with the light model <see cref="LightModel.Godot"/> (docs/remake/renderer.md §25 item 5;
    /// <c>shaders/sadk/material.gdshaderinc</c>).
    /// </summary>
    public string? MaterialMapPath(string? reference, string suffix)
    {
        if (string.IsNullOrWhiteSpace(reference) || Find(reference, AssetKinds.Texture) is not { } entry) return null;
        string path = entry.Path;
        int dot = path.LastIndexOf('.');
        string stem = (dot > path.LastIndexOf('/') ? path[..dot] : path) + suffix;
        foreach (string ext in MaterialExtensions)
            if (Vfs.Resolve(stem + ext, AssetKinds.Texture) is { } map) return map.Path;
        return null;
    }

    static readonly string[] MaterialExtensions = [".dds", ".ktx2", ".png", ".webp", ".jpg"];

    /// <summary>
    /// A material map beside a texture as a texture (<see cref="MaterialMapPath"/>), or null.
    /// </summary>
    public Texture2D? MaterialMap(string? reference, string suffix) =>
        MaterialMapPath(reference, suffix) is { } path ? Texture(path) : null;

    /// <summary>
    /// A cube map by an original reference (the swamp's environment map).
    /// </summary>
    public Cubemap? Cubemap(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        if (cubes.TryGetValue(reference, out var c)) return c;
        cubes[reference] = c = Load<Cubemap>(reference);
        return c;
    }

    T? Load<T>(string reference) where T : class
    {
        if (Find(reference, AssetKinds.Texture) is not { } entry) { Report($"{reference}: not found"); return null; }
        try
        {
            if (Assets.Load<object>(entry.Path, AssetKinds.Texture) is T asset) return asset;
            Report($"{reference}: not a {typeof(T).Name}");
        }
        catch (AssetLoadException e) { Report($"{reference}: {e.Message}"); }
        return null;
    }

    void Report(string line)
    {
        if (reported.Add(line)) Log.Add(line);
    }
}
