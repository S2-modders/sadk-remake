using System.Globalization;
using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.Projectiles;

/// <summary>
/// How a projectile of one type is drawn and flies (<c>ProjectileEntry</c>, 0x54 bytes, S 006a4440, and the constants
/// <c>Projectile</c> takes by its type): the same for the base game's four and a mod's own.
/// </summary>
/// <param name="Name">what it is called in reports: its record's <c>name</c>, else its number</param>
public sealed record ProjectileLook(string Name)
{
    /// <summary>
    /// The model, by an original reference or a path in the file system; null: only its effects are shown.
    /// </summary>
    public string? Mesh { get; init; }

    /// <summary>
    /// Its one texture; null: the <c>DiffuseColor</c> of the model's first subset (<c>LoadDiffuseTexture</c>, S 006a4440).
    /// </summary>
    public string? Texture { get; init; }

    /// <summary>
    /// The most it tumbles about x (pitch), y (yaw) and z (roll) in radians a second, each shot by chance between minus and
    /// plus that (<see cref="ProjectileFlight.Tumble"/>); zero: it points along its flight.
    /// </summary>
    public Vector3 Rotation { get; init; }

    /// <summary>
    /// How far its arc bends, in world units a second squared (<see cref="ProjectileFlight.Gravity"/>).
    /// </summary>
    public float Gravity { get; init; } = ProjectileFlight.DefaultGravity;

    /// <summary>
    /// The particle effect that flies along (<c>flightPFX</c>), null for none.
    /// </summary>
    public string? FlightEffect { get; init; }

    /// <summary>
    /// The particle effect once where it lands (<c>impactPFX</c>), null for none.
    /// </summary>
    public string? ImpactEffect { get; init; }

    /// <summary>
    /// The sound where it lands, by its <c>sn_setName</c> name (<c>impactSound</c>, <c>FindSoundIdByName</c>), null for none.
    /// </summary>
    public string? ImpactSound { get; init; }
}

/// <summary>
/// The projectiles' looks by the simulation's projectile type: core.game's <c>visuals/projectiles.xml</c>
/// (docs/remake/renderer.md §16.3), a presentation document, over the installation's <c>game/settings/projectiles.xml</c>.
/// <code><![CDATA[
/// <ProjectileLooks>
///   <Type number="0" record="1" gravity="1.4715"/>          <!-- the arrow: the installation's second <Projectile> -->
///   <Type number="100" mesh="mymod/spear.glb" gravity="1.4715" impactPFX="MyDust"/>   <!-- a mod's own -->
///   <Default number="0"/>
/// </ProjectileLooks>
/// ]]></code>
/// <list type="bullet">
/// <item><description><c>record</c> names a <c>&lt;Projectile&gt;</c> of the installation's file by its place [known:
/// <c>ProjectileTable::LoadProjectilesXml</c> S 006a4440 appends one record per <c>Projectile</c> child of the root in file
/// order; the <c>name</c> attribute only sets an index <c>AddProjectile</c> S 006a3d90 does not use, which takes type 0 from
/// record 1, 1 from 0, 2 from 3 and 3 from 2. The shipped file lists CatapultStone, Arrow, SlingStone, Bolt, which the slot map
/// pairs with the right types]; an attribute beside it stands over the record's.</description></item>
/// <item><description>A <c>&lt;Type&gt;</c> of a number already read replaces it (a mod's patch over the base
/// game's).</description></item>
/// <item><description><c>&lt;Default number&gt;</c>: a type without an entry is drawn as that one, reported once; without it
/// such a projectile is not drawn (the original draws types 0 to 3 only).</description></item>
/// <item><description>A name nobody declares (a model, a texture, an effect, a sound) is reported and left out: the projectile
/// flies without it.</description></item>
/// </list>
/// </summary>
public sealed class ProjectileLooks
{
    /// <summary>
    /// The presentation document's logical path.
    /// </summary>
    public const string DocumentPath = "visuals/projectiles.xml";

    /// <summary>
    /// The installation's document (<c>[data]/settings/projectiles.xml</c>, S 006a4440).
    /// </summary>
    public const string RecordsPath = "game/settings/projectiles.xml";

    readonly Dictionary<int, ProjectileLook> types = new();
    int fallback = -1;

    /// <summary>
    /// The types with a look.
    /// </summary>
    public IReadOnlyDictionary<int, ProjectileLook> Types => types;

    /// <summary>
    /// What could not be read, in the game's log too.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The looks of a render context, parsed once for every map it shows.
    /// </summary>
    public static ProjectileLooks Of(Sadk.Presentation.Rendering.RenderContext rc) =>
        rc.Shared(() =>
        {
            var looks = Parse(rc.Document(DocumentPath), rc.Document(RecordsPath), LookNames.Of(rc));
            rc.LogProblems(looks.Problems);
            return looks;
        });

    /// <param name="document">the presentation document</param>
    /// <param name="records">the installation's document</param>
    /// <param name="names">what the documents may name; null: anything</param>
    public static ProjectileLooks Parse(XDocument? document, XDocument? records, LookNames? names = null)
    {
        var looks = new ProjectileLooks();
        var read = new LookReader(DocumentPath, looks.Problems, names);
        if (document?.Root is not { } root)
        {
            looks.Problems.Add($"{DocumentPath}: missing: no projectile is drawn");
            return looks;
        }
        var shipped = records?.Root?.Elements("Projectile").ToList() ?? new List<XElement>();
        foreach (var e in root.Elements("Type"))
        {
            if (read.Whole(e.Attribute("number"), "a <Type> is left out") is not { } number)
            {
                if (LookReader.Text(e.Attribute("number")) is null) read.Report(e, "a <Type> without a number: left out");
                continue;
            }
            string entry = $"type {number}";
            XElement? record = null;
            if (read.Whole(e.Attribute("record"), entry) is { } place)
            {
                record = shipped.ElementAtOrDefault(place);
                if (record is null) read.Report(e.Attribute("record")!, $"{entry}: {RecordsPath} has no <Projectile> {place}");
            }
            XAttribute? Of(string name) => e.Attribute(name) ?? record?.Attribute(name);
            looks.types[number] = new ProjectileLook(LookReader.Text(Of("name")) ?? entry)
            {
                Mesh = read.Model(Of("mesh"), entry), Texture = read.Texture(Of("texture"), entry), Rotation = Rotation(read, Of("rotation"), entry),
                Gravity = read.Number(Of("gravity"), entry, ProjectileFlight.DefaultGravity), FlightEffect = read.Effect(Of("flightPFX"), entry),
                ImpactEffect = read.Effect(Of("impactPFX"), entry), ImpactSound = read.Sound(Of("impactSound"), entry),
            };
        }
        if (root.Elements("Default").LastOrDefault() is { } d && read.Whole(d.Attribute("number"), "<Default>") is { } stand)
        {
            looks.fallback = stand;
            if (!looks.types.ContainsKey(stand)) read.Report(d.Attribute("number")!, $"<Default>: there is no type {stand}: a type without a look is not drawn");
        }
        return looks;
    }

    /// <summary>
    /// The look of a projectile type: its own, else the default type's (<paramref name="own"/> false); null when neither has one.
    /// </summary>
    public ProjectileLook? Of(int type, out bool own)
    {
        own = types.TryGetValue(type, out var look);
        return own ? look : types.GetValueOrDefault(fallback);
    }

    /// <inheritdoc cref="Of(int, out bool)"/>
    public ProjectileLook? Of(int type) => Of(type, out _);

    // GetAttrFloats("rotation", 3): three numbers; none is no tumbling
    static Vector3 Rotation(LookReader read, XAttribute? a, string entry)
    {
        if (LookReader.Text(a) is not { } text) return Vector3.Zero;
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var v = new float[3];
        for (int i = 0; i < 3; i++)
            if (parts.Length != 3 || !float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]))
            {
                read.Report(a!, $"{entry}: the rotation '{text}' is not three numbers: it does not tumble");
                return Vector3.Zero;
            }
        return new Vector3(v[0], v[1], v[2]);
    }
}
