namespace Sadk.Engine.Mods;

/// <summary>
/// What a map's C# script is compiled with (docs/remake/map-editor.md §6.2), as the mods of a set register it through
/// <see cref="ModContext.MapScripts"/>; <see cref="MapScriptRules"/> checks a script against it. The engine knows no base game
/// here: core.game registers its namespaces and its <c>MapScript</c> class as any mod registers its own.
/// <list type="bullet">
/// <item><description>the <b>usings</b>: the namespaces every file of a script sees without a <c>using</c>, besides the SDK's
/// implicit ones (the project file the map editor writes beside the files names them too);</description></item>
/// <item><description>the <b>base classes</b> a script's class derives from, each with its <b>triggers</b>: the methods that take
/// a method of the script by its name, never a lambda, since a save names it.</description></item>
/// </list>
/// Everything else a mod declares (systems, game commands, slots and their implementations, entry points) the C# files of a map
/// declare as any mod's do: they are the map's own mod (<see cref="MapOwnMod"/>).
/// A surface belongs to its mod set and goes with it; what is registered twice is kept once.
/// <code><![CDATA[
/// // OnLoad of a mod that offers maps a base class of its own
/// ctx.MapScripts.AddUsing("Vikings.Scripting");
/// ctx.MapScripts.AddBaseClass(typeof(VikingMapScript), "AfterRaid", "EveryRaid");
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class MapScriptSurface
{
    readonly List<string> usings = new();
    readonly List<(string Type, IReadOnlyList<string> Triggers)> baseClasses = new();

    /// <summary>
    /// The namespaces every file of a script sees, in the order they were added.
    /// </summary>
    public IReadOnlyList<string> Usings => usings;

    /// <summary>
    /// The classes a script derives from, by full name, each with its triggers, in the order they were added.
    /// </summary>
    public IReadOnlyList<(string Type, IReadOnlyList<string> Triggers)> BaseClasses => baseClasses;

    /// <summary>
    /// The compiler diagnostic of <see cref="ModsOwn"/> and <see cref="AddModsOwn"/>.
    /// </summary>
    public const string ModsOwnDiagnosticId = "SADK0009";

    const string ModsOwnMessage = "the C# files of a map are a mod of their own and declare whatever a mod does: nothing is kept from them";

    /// <summary>
    /// Empty: the C# files of a map declare whatever a mod does.
    /// </summary>
    [Obsolete(ModsOwnMessage, DiagnosticId = ModsOwnDiagnosticId)]
    public IReadOnlyList<(string Type, string What)> ModsOwn => Array.Empty<(string, string)>();

    /// <summary>
    /// A namespace every file of a script sees without a <c>using</c>.
    /// </summary>
    public void AddUsing(string space)
    {
        if (string.IsNullOrWhiteSpace(space)) throw new ArgumentException("a using names a namespace");
        if (!usings.Contains(space)) usings.Add(space);
    }

    /// <summary>
    /// A class a script's class may derive from: a class that implements <see cref="Simulation.IMapScript"/>, with the names of
    /// its methods that take a method of the script (a timer, a wait, a handler), which a script must pass by name.
    /// </summary>
    public void AddBaseClass(Type type, params string[] triggers)
    {
        if (!type.IsClass || !typeof(Simulation.IMapScript).IsAssignableFrom(type))
            throw new ArgumentException($"{type.FullName} is no class that implements IMapScript");
        var name = type.FullName!;
        int i = baseClasses.FindIndex(b => b.Type == name);
        var all = (i < 0 ? Array.Empty<string>() : baseClasses[i].Triggers).Concat(triggers).Distinct(StringComparer.Ordinal).ToList();
        if (i < 0) baseClasses.Add((name, all));
        else baseClasses[i] = (name, all);
    }

    /// <summary>
    /// Does nothing: the C# files of a map declare whatever a mod does, another mod's extension points among it.
    /// </summary>
    [Obsolete(ModsOwnMessage, DiagnosticId = ModsOwnDiagnosticId)]
    public void AddModsOwn(Type type, string what) { }

    /// <summary>
    /// The triggers of the base class of that full name, or null when it is none.
    /// </summary>
    public IReadOnlyList<string>? TriggersOf(string type) => baseClasses.Find(b => b.Type == type).Triggers;

    /// <summary>
    /// What the surface is, as one line: a compiled script depends on it, so the build cache keys on it.
    /// </summary>
    public string Fingerprint =>
        $"usings {string.Join(",", usings)}; bases {string.Join(",", baseClasses.Select(b => $"{b.Type}({string.Join(" ", b.Triggers)})"))}";
}
