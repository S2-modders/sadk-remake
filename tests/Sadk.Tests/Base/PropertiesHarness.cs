using System.Reflection;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;
using Sadk.Engine.Content;

namespace Sadk.Tests.Base;

/// <summary>
/// Calls the <c>properties</c> bindings the way a Lua host would, without Lua: by their Lua names, with Lua values
/// (numbers as doubles), and with the global-assignment hook fed for <c>x = properties.X_create(...)</c>.
/// </summary>
public sealed class PropertiesHarness
{
    readonly Dictionary<string, Func<LuaArgs, LuaResult>> functions;
    readonly Dictionary<string, object?> globals = new(StringComparer.Ordinal);

    public PropertiesHarness()
    {
        BaseKinds.Register(Registry, "base");
        Db = new PropertyDatabase(Registry, "base");
        Library.Attach(Db);
        functions = Functions(Library);
    }

    public Sadk.Engine.Registry.Registry Registry { get; } = new();
    public PropertiesLibrary Library { get; } = new();
    public PropertyDatabase Db { get; }

    public static Dictionary<string, Func<LuaArgs, LuaResult>> Functions(LuaLibrary library) =>
        library.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.GetCustomAttribute<LuaFunctionAttribute>() is not null)
            .ToDictionary(m => m.GetCustomAttribute<LuaFunctionAttribute>()!.Name,
                m => m.ReturnType == typeof(void)
                    ? Returning(m.CreateDelegate<Action<LuaArgs>>(library))
                    : m.CreateDelegate<Func<LuaArgs, LuaResult>>(library));

    static Func<LuaArgs, LuaResult> Returning(Action<LuaArgs> call) => a =>
    {
        call(a);
        return LuaResult.None;
    };

    /// <summary>
    /// A Lua value: ints and floats become doubles, <c>Global</c> names are looked up.
    /// </summary>
    object? Lua(object? v) => v switch
    {
        int i => (double)i,
        float f => (double)f,
        Global g => globals.TryGetValue(g.Name, out var x) ? x : null,
        _ => v,
    };

    public sealed record Global(string Name);

    public static Global G(string name) => new(name);

    public object?[] Call(string function, params object?[] args) =>
        functions[function](new LuaArgs(args.Select(Lua).ToArray())).Values;

    /// <summary>
    /// <c>name = value</c> in the script.
    /// </summary>
    public void Assign(string name, object? value)
    {
        value = Lua(value);
        globals[name] = value;
        Db.OnGlobalAssigned(name, value);
    }

    /// <summary>
    /// <c>name = properties.&lt;function&gt;("&lt;hex&gt;")</c>; returns the id.
    /// </summary>
    public int Create(string name, string function, string hex)
    {
        var r = Call(function, hex);
        Assign(name, r[0]);
        return (int)(double)r[0]!;
    }

    /// <summary>
    /// The global <c>castle</c>, building type 0x201: a large depot and casern that stands at once and holds the ground around it.
    /// </summary>
    public void CreateCastle()
    {
        Create("castle", "bp_create", "00000201");
        foreach (var (set, value) in new (string, object)[]
                 {
                     ("bp_setSize", 4), ("bp_setDepot", 1), ("bp_setCasern", true), ("bp_setTerritoryBuilding", true), ("bp_setTerritoryRange", 9),
                     ("bp_setExploreRadius", 12), ("bp_setWorkerLimit", 0), ("bp_setConstructionTime", -1),
                 })
            Call(set, G("castle"), value);
    }

    public T Get<T>(string kind, string key) where T : Def => Registry.Get<T>(kind, key);
}
