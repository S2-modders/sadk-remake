using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// Builds mod folders for tests: a manifest, files, and the compiled test mods (copied by the test project's build
/// into <c>testmods/&lt;name&gt;/bin</c>). The sets it loads register into a scope of the kit's own (<see cref="TestScope"/>).
/// </summary>
sealed class ModTestKit : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "sadk-mods-" + Guid.NewGuid().ToString("N"));
    public string ModsFolder => Path.Combine(Root, "mods");
    public List<string> Log { get; } = new();
    readonly TestScope scope = new();

    public ModTestKit() => Directory.CreateDirectory(ModsFolder);

    public string Mod(string id, string version = "1.0.0", string extra = "", string? folder = null)
    {
        var dir = Path.Combine(ModsFolder, folder ?? id);
        Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(Path.Combine(dir, "mod.xml"), $"<Mod id=\"{id}\" version=\"{version}\"><Title>{id}</Title>{extra}</Mod>");
        return dir;
    }

    public void File(string modDir, string path, string text)
    {
        var p = Path.Combine(modDir, path);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, text);
    }

    /// <summary>
    /// A code mod: a test mod's compiled assembly as <c>bin/&lt;name&gt;.dll</c> of a new mod folder.
    /// </summary>
    public string CodeMod(string id, string assembly, string extra = "")
    {
        var dir = Mod(id, extra: $"<Assemblies><Simulation>bin/{assembly}.dll</Simulation></Assemblies>{extra}");
        var built = Path.Combine(AppContext.BaseDirectory, "testmods", assembly, "bin", assembly + ".dll");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        System.IO.File.Copy(built, Path.Combine(dir, "bin", assembly + ".dll"));
        return dir;
    }

    /// <summary>
    /// A test mod's whole package (<c>testmods/&lt;project&gt;</c>) as the mod folder <paramref name="folder"/>.
    /// </summary>
    public void Package(string project, string folder)
    {
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", project);
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(ModsFolder, folder, Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            System.IO.File.Copy(f, target, overwrite: true);
        }
    }

    /// <summary>
    /// The mods folder's mods, with the given built-in mods (none unless named: most tests load test mods alone).
    /// </summary>
    public ModCatalog Catalog(params ModSource[] builtIns) => ModCatalog.Scan(builtIns, ModsFolder, Array.Empty<string>());

    /// <summary>
    /// The built-in <c>core.game</c> as the headless runner loads it: its simulation (<c>Sadk.Simulation</c>) with its data
    /// from the repository's <c>src/Base/core.game</c>.
    /// </summary>
    public static ModSource CoreGame()
    {
        return ModSource.BuiltIn(Path.Combine(TestPaths.Repository, "src", "Base", "core.game"));
    }

    /// <summary>
    /// The load order of these mods, which must resolve without a message.
    /// </summary>
    public IReadOnlyList<ModSource> Order(params string[] ids) => Order(Catalog(), ids);

    public static IReadOnlyList<ModSource> Order(ModCatalog catalog, params IEnumerable<string> ids)
    {
        var (order, errors) = LoadOrder.Resolve(catalog, ids);
        Assert.Empty(errors);
        return order;
    }

    /// <summary>
    /// Loaders with the engine's own.
    /// </summary>
    public static AssetLoaders CoreAssets()
    {
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        return loaders;
    }

    /// <summary>
    /// core.game with these mods over the converted installation, loaded without an error. In a frame of its own: nothing of the
    /// mods may stay in a local when the set unloads.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public ModSet LoadOnGame(params string[] ids)
    {
        var set = OpenOnGame(null, ids);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return set;
    }

    /// <summary>
    /// <see cref="LoadOnGame"/> with setting values, the set's errors left to the test.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public ModSet OpenOnGame(IEnumerable<(string Name, string Value)>? settings, params string[] ids)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(Simulation.MatchKit.Conversion!, "data")));
        return ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = Log.Add, SettingValues = settings ?? [] }, Order(Catalog(CoreGame()), ids));
    }

    public ModHost Host(VirtualFileSystem vfs, AssetLoaders loaders) => new()
    {
        Vfs = vfs, AssetLoaders = loaders, Log = line => { lock (Log) Log.Add(line); },
    };

    public void Dispose()
    {
        scope.Dispose();
        if (Directory.Exists(Root)) Directory.Delete(Root, true);
    }
}
