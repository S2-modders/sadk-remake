using System.Reflection;
using System.Runtime.Loader;
using System.Xml.Linq;
using System.Text;
using Sadk.Engine.Simulation;

namespace Sadk.Engine.Mods;

/// <summary>
/// The C# files of a map do not compile, or their script is not what one may be: <see cref="Diagnostics"/> name each file and line, and
/// the message lists the errors.
/// </summary>
public sealed class MapScriptException : IOException
{
    /// <summary>
    /// How many errors the message lists; the rest are counted.
    /// </summary>
    const int Listed = 12;

    /// <summary>
    /// The errors and warnings, in the compiler's order.
    /// </summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>
    /// The map's name.
    /// </summary>
    public string Map { get; }

    /// <summary>
    /// The errors alone, a line for each, without the message's first one.
    /// </summary>
    public string Errors => ErrorLines(Diagnostics);

    public MapScriptException(string map, IReadOnlyList<Diagnostic> diagnostics) : base($"the C# script of the map {map} does not compile:\n{ErrorLines(diagnostics)}")
    {
        Map = map;
        Diagnostics = diagnostics;
    }

    static string ErrorLines(IReadOnlyList<Diagnostic> diagnostics)
    {
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        var text = new StringBuilder(string.Join('\n', errors.Take(Listed).Select(MapScriptBuild.Line)));
        if (errors.Count > Listed) text.Append($"\n… (+{errors.Count - Listed})");
        return text.ToString();
    }
}

/// <summary>
/// Compiles the C# files of a map's own mod outside a mod set (<see cref="MapOwnMod"/>, docs/remake/map-editor.md §6.2), for the map
/// editor: what the compiler and <see cref="MapScriptRules"/> say of files as they are now, and the project beside them for an editor
/// for C#. The compiler, the cache, the references and what the set's mods registered (<see cref="MapScriptSurface"/>) are those the
/// mod is loaded with, so what was checked here comes from the cache there.
/// </summary>
public sealed class MapScriptBuild
{
    readonly SourceCompiler compiler;
    readonly MapScriptSurface surface;
    readonly Func<bool, IReadOnlyList<SourceReference>> modCode;
    readonly Func<AssemblyName, Assembly?> resolve;

    /// <param name="compiler">the source mods' compiler</param>
    /// <param name="surface">what the loaded mods registered for map scripts</param>
    /// <param name="modCode">the code of the loaded mods to compile against: for the simulation (false) their simulation code, for the
    /// client side (true) all of it</param>
    /// <param name="resolve">the loaded mods' assembly of a name, the copy its mod loaded</param>
    public MapScriptBuild(SourceCompiler compiler, MapScriptSurface surface, Func<bool, IReadOnlyList<SourceReference>> modCode, Func<AssemblyName, Assembly?> resolve)
    {
        this.compiler = compiler;
        this.surface = surface;
        this.modCode = modCode;
        this.resolve = resolve;
    }

    /// <summary>
    /// A compiler for the engine's assemblies alone (the base game among them), without mods' code, with what
    /// <paramref name="surface"/> registers (core.game's: <c>CoreGameMod.RegisterMapScripts</c>).
    /// </summary>
    public MapScriptBuild(SourceCompiler compiler, MapScriptSurface surface)
        : this(compiler, surface, _ => Array.Empty<SourceReference>(), _ => null) { }

    /// <summary>
    /// The errors and warnings of the C# files of a map, for its author: the simulation's, then the client side's.
    /// </summary>
    /// <param name="map">the map's name, the owner of the diagnostics</param>
    /// <param name="files">the files of the map's own mod by their paths in the package</param>
    public IReadOnlyList<Diagnostic> Check(string map, IReadOnlyList<MapScriptFile> files)
    {
        var (simulation, client) = Parts(files);
        var found = new List<Diagnostic>();
        var own = new List<SourceReference>();
        if (simulation.Count > 0)
        {
            var build = Compile(map, simulation, client: false, own);
            found.AddRange(build.Diagnostics);
            if (!build.Succeeded) return found;
            // what only the loaded class shows: a [Saved] member that no save can hold
            try { MapScriptCode.Load(map, "", build.Image, build.Pdb, resolve).Dispose(); }
            catch (MapScriptException e) { found.AddRange(e.Diagnostics); }
            own.Add(SourceReference.OfImage(MapOwnMod.Assembly, build.Image));
        }
        if (client.Count > 0) found.AddRange(Compile(map, client, client: true, own).Diagnostics);
        return found;
    }

    /// <summary>
    /// Compiles the simulation's files of a map (or takes them from the cache) and loads them by themselves, for a tool that runs a map's
    /// script without a mod set; a <see cref="MapScriptException"/> when they have errors.
    /// </summary>
    public MapScriptCode Load(string map, IReadOnlyList<MapScriptFile> files)
    {
        var build = Compile(map, Parts(files).Simulation, client: false, []);
        if (!build.Succeeded) throw new MapScriptException(map, build.Diagnostics);
        return MapScriptCode.Load(map, MatchMaps.HashOf(files.Where(f => MapOwnMod.IsCode(f.Name))), build.Image, build.Pdb, resolve);
    }

    static (List<MapScriptFile> Simulation, List<MapScriptFile> Client) Parts(IReadOnlyList<MapScriptFile> files)
    {
        var code = files.Where(f => MapOwnMod.IsCode(f.Name)).ToList();
        return (code.Where(f => !MapOwnMod.IsClientCode(f.Name)).ToList(), code.Where(f => MapOwnMod.IsClientCode(f.Name)).ToList());
    }

    // the base game's code is among the engine's assemblies and a mod's code
    IEnumerable<SourceReference> References(bool client) => compiler.EngineReferences(client).Concat(modCode(client)).DistinctBy(r => r.Name);

    SourceBuild Compile(string map, IReadOnlyList<MapScriptFile> files, bool client, IReadOnlyList<SourceReference> own) =>
        compiler.Build(map, client ? new SourcePart(MapOwnMod.ClientAssembly, MapOwnMod.ClientFolder) : new SourcePart(MapOwnMod.Assembly, MapOwnMod.Folder),
            files.Select(f => (f.Name, f.Code)).ToList(), References(client).Concat(own).ToList(), client, MapScriptRules.ForCompiler(map, map, surface, client));

    /// <summary>
    /// Writes a C# project beside the files of a map's own mod, so that an editor for C# completes and explains what they can call: the
    /// references and usings the game compiles them with, Godot and the client side's among them once there is a <c>client/</c> folder.
    /// What this game calls from memory (a mod's code) is written beside it, into <c>.game/</c>. The game does not read the project.
    /// </summary>
    /// <param name="folder">the folder; it is laid out as the package's <c>script/</c></param>
    /// <param name="name">the project's file name without its extension</param>
    /// <returns>the project's file</returns>
    public string WriteProject(string folder, string name)
    {
        var references = new List<XElement>();
        foreach (var r in References(client: Directory.Exists(Path.Combine(folder, MapOwnMod.ClientFolder[MapOwnMod.Folder.Length..]))))
        {
            // the running .NET is what the project's own SDK has
            if (r.Identity.StartsWith("runtime ", StringComparison.Ordinal)) continue;
            string? file = r.File;
            if (file is null && r.Image is { } image)
            {
                file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, ".game")).FullName, r.Name + ".dll");
                File.WriteAllBytes(file, image);
            }
            if (file is not null)
                references.Add(new XElement("Reference", new XAttribute("Include", r.Name), new XAttribute("HintPath", file), new XAttribute("Private", "false")));
        }
        var project = new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
            new XComment(" written by the map editor each time the scripts are opened from it: the game compiles the .cs files itself "),
            new XElement("PropertyGroup", new XElement("TargetFramework", $"net{Environment.Version.Major}.0"), new XElement("Nullable", "enable"),
                new XElement("ImplicitUsings", "enable"), new XElement("AssemblyName", MapOwnMod.Assembly), new XElement("EnableDefaultCompileItems", "true")),
            new XElement("ItemGroup", surface.Usings.Select(u => new XElement("Using", new XAttribute("Include", u)))),
            new XElement("ItemGroup", references));
        string path = Path.Combine(folder, name + ".csproj");
        File.WriteAllText(path, project + "\n");
        return path;
    }

    /// <summary>
    /// A diagnostic as its author reads it, without the owner: <c>script/Start.cs(12,9): error CS0103: …</c>.
    /// </summary>
    public static string Line(Diagnostic d) => d.Source is { } at ? $"{at}: {d.Message}" : d.Message;
}

/// <summary>
/// The C# code of a map's own mod as a match runs it (<see cref="MapOwnMod"/>): its script's class when it has one, and the hash by which
/// saves and logs know the code. The mod set loaded the code and unloads it.
/// </summary>
public sealed class MapScriptCode : IDisposable
{
    readonly IReadOnlyList<Assembly> code;
    readonly Type? type;
    AssemblyLoadContext? alone;

    /// <summary>
    /// The map's name.
    /// </summary>
    public string Map { get; }

    /// <summary>
    /// The hash of the map's C# files (<see cref="MatchMaps.HashOf(IEnumerable{MapScriptFile})"/>).
    /// </summary>
    public string Hash { get; }

    /// <summary>
    /// The code has a map script, a class that implements <see cref="IMapScript"/>.
    /// </summary>
    public bool HasScript => type is not null;

    internal MapScriptCode(string map, string hash, IReadOnlyList<Assembly> code)
    {
        Map = map;
        Hash = hash;
        this.code = code.ToList();
        type = code.SelectMany(a => AssemblyTypes.LoadableTypes(a)).SingleOrDefault(t => t is { IsClass: true, IsAbstract: false } && typeof(IMapScript).IsAssignableFrom(t));
        if (type is null) return;
        // a [Saved] member of a type no save can hold is the author's mistake and said like one
        try { SavedFields.Has(type); }
        catch (InvalidOperationException e) { throw new MapScriptException(map, new[] { new Diagnostic(map, DiagnosticSeverity.Error, null, $"error: {e.Message}") }); }
    }

    /// <summary>
    /// A build loaded by itself, beside every mod set (<see cref="MapScriptBuild"/>).
    /// </summary>
    internal static MapScriptCode Load(string map, string hash, byte[] image, byte[]? pdb, Func<AssemblyName, Assembly?> resolve)
    {
        var context = new Context(map, resolve);
        try
        {
            var asm = pdb is null ? context.LoadFromStream(new MemoryStream(image)) : context.LoadFromStream(new MemoryStream(image), new MemoryStream(pdb));
            return new MapScriptCode(map, hash, [asm]) { alone = context };
        }
        catch
        {
            context.Unload();
            throw;
        }
    }

    /// <summary>
    /// Whether an assembly is this map's (where an error happened).
    /// </summary>
    public bool Owns(Assembly? asm) => asm is not null && code.Contains(asm);

    /// <summary>
    /// A new object of the script's class. What its constructor throws comes out as it was thrown.
    /// </summary>
    public IMapScript Create() =>
        (IMapScript)Activator.CreateInstance(type ?? throw new InvalidOperationException($"the map {Map} has no script class"),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DoNotWrapExceptions, null, null, null)!;

    /// <summary>
    /// Unloads code that was loaded by itself; a mod set's goes with the set.
    /// </summary>
    public void Dispose()
    {
        alone?.Unload();
        alone = null;
    }

    /// <summary>
    /// The load context of code loaded by itself: the engine's and the base game's assemblies are the engine's own, another mod's the copy
    /// that mod loaded.
    /// </summary>
    sealed class Context(string map, Func<AssemblyName, Assembly?> resolve) : AssemblyLoadContext($"map:{map}", isCollectible: true)
    {
        readonly AssemblyLoadContext host = GetLoadContext(typeof(MapScriptCode).Assembly) ?? Default;

        protected override Assembly? Load(AssemblyName name) =>
            ModAssemblyContext.IsShared(name) ? host.LoadFromAssemblyName(name) : resolve(name);
    }
}
