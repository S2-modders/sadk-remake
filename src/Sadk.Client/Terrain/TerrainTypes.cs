using System.Globalization;
using System.Xml.Linq;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// How one terrain pattern type is drawn (an entry of <c>shaders/terrain/types.xml</c>).
/// </summary>
/// <param name="Id">the type's number: <c>terrain_static_data.xml &lt;Pattern type&gt;</c>'s for a numbered entry (the original's 0
/// to 6), the one the table gave it at its load for a named one (<paramref name="Named"/>)</param>
/// <param name="Name">the type's name, by which a pattern may name it (<c>type="mymod.glow"</c>), and in reports</param>
/// <param name="Solid">the shader of the opaque pass (a logical path)</param>
/// <param name="Blend">the shader of the blend pass</param>
/// <param name="Mirror">the material reads the planar mirror picture: the terrain asks for the mirror over the blocks
/// that hold such a pattern</param>
/// <param name="EnvironmentCube">the material gets the environment cube map (<c>graphics.xml &lt;Enviroment&gt;&lt;Cubemap&gt;</c>)</param>
/// <param name="Reflections">the type's shaders in other reflection modes (<c>&lt;Reflection&gt;</c> children; roles
/// <c>solid</c> and <c>blend</c>); <see cref="ReflectionVariants.None"/> when it has none</param>
/// <param name="Named">the entry has no <c>id</c>: a look of a mod or of a map, known by its name, whose number the table gave it</param>
/// <param name="Title">what a list shows for it (<c>title</c>; its name when it has none)</param>
public sealed record TerrainType(int Id, string Name, string Solid, string Blend, bool Mirror, bool EnvironmentCube,
    ReflectionVariants? Reflections = null, bool Named = false, string? Title = null)
{
    /// <summary>
    /// The mean colour (display values, 0 to 1) that replaces a layer's lit colour where its picture's alpha is set (<c>glow</c>: the
    /// lava's glow, what the ice and the swamp mirror), for the ground worked out under another type's layer
    /// (<c>terrain/display.gdshaderinc</c>); null when the type shows its lit picture alone.
    /// </summary>
    public System.Numerics.Vector3? Glow { get; init; }

    /// <summary>
    /// The type's ground fades into the under-water tint with its depth (<c>tinted</c>, type 1), for the same.
    /// </summary>
    public bool Tinted { get; init; }

    /// <summary>
    /// The shader of a pass (<c>solid</c> or <c>blend</c>) in a reflection mode; <c>fellBack</c> as
    /// <see cref="ReflectionVariants.ShaderFor"/>.
    /// </summary>
    public string? ShaderFor(string pass, ReflectionMode mode, out bool fellBack) =>
        (Reflections ?? ReflectionVariants.None).ShaderFor(pass, mode, pass == "blend" ? Blend : Solid, out fellBack);

    /// <summary>
    /// What a list shows: its title, else its name.
    /// </summary>
    public string Shown => Title ?? Name;
}

/// <summary>
/// The terrain pattern types (<c>shaders/terrain/types.xml</c>, a presentation document that mods patch): which shaders
/// draw each type and what its material needs. Nothing in the code knows a particular type; a new one (a glass that
/// mirrors, say) is an entry with its shaders.
/// <para>
/// An entry is numbered (<c>id</c>: the original's seven, 0 to 6, and a mod's that replaces one of them) or named (no <c>id</c>, only
/// <c>name</c>: a look a mod or a map adds). The named entries get their numbers here, after the highest numbered one, in the ordinal
/// order of their names, so two mods' or maps' looks never share a number however their mods are loaded, and the same table gives the
/// same numbers on every machine. A pattern names its look by number or by name (<c>type="2"</c>, <c>type="map.&lt;id&gt;.glow"</c>,
/// <see cref="Resolve"/>); the numbers are the drawing's own and are never stored. Two entries of one number or one name replace each
/// other, the later kept.
/// </para>
/// <para>
/// <c>&lt;Default type&gt;</c> names the type that draws a pattern whose type has no entry (a mod's texture whose look its mod
/// does not give, a number the table lacks), reported once per pattern by the terrain; without it such a pattern is not drawn.
/// </para>
/// </summary>
public sealed class TerrainTypes
{
    /// <summary>
    /// The logical path of the table.
    /// </summary>
    public const string Path = "shaders/terrain/types.xml";

    readonly Dictionary<int, TerrainType> byId = new();
    readonly Dictionary<string, TerrainType> byName = new(StringComparer.Ordinal);

    /// <summary>
    /// The entries by type number.
    /// </summary>
    public IReadOnlyDictionary<int, TerrainType> ById => byId;

    /// <summary>
    /// Entries that could not be read, each with the reason.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The type that draws a pattern whose type has no entry (<c>&lt;Default type&gt;</c>), or null.
    /// </summary>
    public TerrainType? Default { get; private set; }

    /// <summary>
    /// The table of a document; null gives an empty table with the problem named.
    /// </summary>
    public static TerrainTypes Read(XDocument? doc)
    {
        var t = new TerrainTypes();
        if (doc?.Root is null)
        {
            t.Problems.Add($"{Path}: not found; no terrain is drawn");
            return t;
        }
        var named = new SortedDictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var e in doc.Root.Elements("Type"))
        {
            var id = (string?)e.Attribute("id");
            var name = (string?)e.Attribute("name");
            if ((string?)e.Attribute("solid") is null || (string?)e.Attribute("blend") is null)
            {
                t.Problems.Add($"{Path}: <Type {(id is null ? $"name=\"{name}\"" : $"id=\"{id}\"")}> needs both solid and blend");
                continue;
            }
            if (id is null)
            {
                if (name is null || IsNumber(name))
                {
                    t.Problems.Add($"{Path}: a <Type> without an id needs a name that is not a number");
                    continue;
                }
                named[name] = e;
                continue;
            }
            if (!int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < 0)
            {
                t.Problems.Add($"{Path}: <Type id=\"{id}\"> needs a number of 0 or more for its id");
                continue;
            }
            t.Add(Entry(e, n, name ?? $"type {n}", named: false, t.Problems));
        }
        int next = t.byId.Count == 0 ? 0 : t.byId.Keys.Max() + 1;
        foreach (var (name, e) in named)
        {
            if (t.byName.ContainsKey(name))
            {
                t.Problems.Add($"{Path}: <Type name=\"{name}\"> has the name of a numbered type; left out");
                continue;
            }
            t.Add(Entry(e, next++, name, named: true, t.Problems));
        }
        if (doc.Root.Elements("Default").LastOrDefault() is { } d)
        {
            var type = (string?)d.Attribute("type") ?? "";
            t.Default = t.NumberOf(type) is { } n ? t.byId.GetValueOrDefault(n) : null;
            if (t.Default is null) t.Problems.Add($"{Path}: <Default type=\"{type}\"> names no type: a pattern without its type is not drawn");
        }
        return t;
    }

    void Add(TerrainType type)
    {
        if (byId.TryGetValue(type.Id, out var old)) byName.Remove(old.Name);
        byId[type.Id] = type;
        byName[type.Name] = type;
    }

    static TerrainType Entry(XElement e, int id, string name, bool named, List<string> problems) =>
        new(id, name, (string)e.Attribute("solid")!, (string)e.Attribute("blend")!, Flag(e, "mirror"), Flag(e, "environmentCube"),
            ReflectionVariants.Read(e, $"{Path}: <Type {(named ? "name" : "id")}=\"{(named ? name : id)}\">", problems), named,
            (string?)e.Attribute("title"))
        { Glow = Colour(e, "glow", problems), Tinted = Flag(e, "tinted") };

    /// <summary>
    /// The entry that draws a type number: its own, else the default (<see cref="Default"/>), else null.
    /// </summary>
    public TerrainType? Get(int type) => byId.TryGetValue(type, out var t) ? t : Default;

    /// <summary>
    /// The table has an entry of the type number itself.
    /// </summary>
    public bool Has(int type) => byId.ContainsKey(type);

    /// <summary>
    /// The entry of a type's name, or null.
    /// </summary>
    public TerrainType? Named(string name) => byName.TryGetValue(name, out var t) ? t : null;

    /// <summary>
    /// The number a pattern's <c>type</c> gives: the number it is, or the number of the type it names; null when it names none.
    /// </summary>
    public int? NumberOf(string type) =>
        int.TryParse(type, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : Named(type)?.Id;

    /// <summary>
    /// Gives every pattern that names its type (<see cref="TerrainPattern.TypeName"/>) that type's number in
    /// <see cref="TerrainPattern.Type"/>, -1 (drawn with the default, <see cref="Get"/>) when the table has no type of the name;
    /// returns the patterns' names whose type is missing. The same table gives the same numbers, so a second call changes nothing.
    /// </summary>
    public List<string> Resolve(IEnumerable<TerrainPattern> patterns)
    {
        var missing = new List<string>();
        foreach (var p in patterns)
        {
            if (p.TypeName is not { } name) continue;
            p.Type = Named(name)?.Id ?? -1;
            if (p.Type < 0) missing.Add(p.Name);
        }
        return missing;
    }

    static bool IsNumber(string s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);

    // three numbers in an attribute; null without it, and (reported) when it does not hold three
    static System.Numerics.Vector3? Colour(XElement e, string name, List<string> problems)
    {
        if ((string?)e.Attribute(name) is not { } text) return null;
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Span<float> v = stackalloc float[3];
        bool read = parts.Length == 3;
        for (int i = 0; read && i < 3; i++) read = float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) && v[i] >= 0;
        if (read) return new(v[0], v[1], v[2]);
        problems.Add($"{Path}: {name}=\"{text}\" is not three numbers of 0 or more; left out");
        return null;
    }

    static bool Flag(XElement e, string name) => string.Equals((string?)e.Attribute(name), "true", StringComparison.OrdinalIgnoreCase);
}
