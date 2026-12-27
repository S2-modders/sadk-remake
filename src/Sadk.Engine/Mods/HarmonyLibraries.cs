using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Sadk.Engine.Mods;

/// <summary>
/// Finds Harmony and the libraries under it (MonoMod, Mono.Cecil) beside the engine where the program's list of assemblies does not
/// name them: in an exported game (docs/remake/mods.md §7.1).
/// <para>
/// Godot loads an exported game into a load context of its own, while .NET's default context can load every assembly of the list
/// too. MonoMod writes an assembly at run time (the proxy of <c>ILGenerator</c>) whose reference to <c>MonoMod.Utils</c> the default
/// context resolves; with the library on the list that was a second copy with types of its own, and the first Harmony patch threw.
/// The export leaves these libraries off the list (<c>UnlistHarmonyLibraries</c> in <c>Sadk.Game.csproj</c>), so there is one copy.
/// </para>
/// </summary>
public static class HarmonyLibraries
{
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255", Justification = "has to stand before any method of the engine that names Harmony is compiled")]
    internal static void Find()
    {
        var engine = typeof(HarmonyLibraries).Assembly;
        if (AssemblyLoadContext.GetLoadContext(engine) is not { } context || Path.GetDirectoryName(engine.Location) is not { Length: > 0 } folder) return;
        context.Resolving += (asking, name) => Library(folder, name) is { } path ? asking.LoadFromAssemblyPath(path) : null;
    }

    /// <summary>
    /// The file of a library of Harmony's in the engine's folder; null for any other assembly and where there is none.
    /// </summary>
    public static string? Library(string folder, AssemblyName name)
    {
        if (name.Name is not { } n || !(n == "0Harmony" || n.StartsWith("MonoMod.", StringComparison.Ordinal) || n.StartsWith("Mono.Cecil", StringComparison.Ordinal)))
            return null;
        var path = Path.Combine(folder, n + ".dll");
        return File.Exists(path) ? path : null;
    }
}
