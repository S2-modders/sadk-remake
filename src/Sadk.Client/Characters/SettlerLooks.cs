using System.Globalization;
using System.Xml.Linq;
using Sadk.Engine;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// How the settlers of one good are drawn where it is not the original's way (<c>visuals/settlers.xml &lt;Settler&gt;</c>, whose head
/// explains each attribute).
/// </summary>
/// <param name="Good">the settler good's key</param>
[ModApi(Since = "0.5")]
public sealed record SettlerLook(string Good)
{
    /// <summary>
    /// The named figure of <c>game/npc</c> it is drawn as; empty for none.
    /// </summary>
    public string Npc { get; init; } = "";

    /// <summary>
    /// The animal of <c>animals.xml</c> it is drawn as; empty for none.
    /// </summary>
    public string Animal { get; init; } = "";

    /// <summary>
    /// How much larger than a settler, or than the animal.
    /// </summary>
    public float Scale { get; init; } = 1f;

    /// <summary>
    /// The soldier's weapon it holds and swings the good in its hand as, when no soldier strikes with that one; empty for the good's own way.
    /// </summary>
    public string Strike { get; init; } = "";

    /// <summary>
    /// It turns to its opponent while it stands, as a soldier does.
    /// </summary>
    public bool Fights { get; init; }

    /// <summary>
    /// In a look it takes the look's item, clips and whether it fights, not the model and colours alone.
    /// </summary>
    public bool WholeLook { get; init; }

    /// <summary>
    /// It has a model of its own here (<see cref="CharacterFamily.Figure"/>).
    /// </summary>
    public bool HasModel => Npc.Length > 0 || Animal.Length > 0;
}

/// <summary>
/// The document <c>visuals/settlers.xml</c> by settler good (docs/remake/mod-api.md M12): the settlers' feed reads from it what a figure
/// is drawn as and how it behaves (<see cref="SettlerFeed"/>), the family <see cref="CharacterFamily.Figure"/> its models.
/// </summary>
[ModApi(Since = "0.5")]
public sealed class SettlerLooks
{
    /// <summary>
    /// The document's logical path.
    /// </summary>
    public const string Path = "visuals/settlers.xml";

    /// <summary>
    /// No entry: every settler is drawn the original's way.
    /// </summary>
    public static SettlerLooks None { get; } = new();

    readonly Dictionary<string, SettlerLook> byGood = new(StringComparer.Ordinal);

    /// <summary>
    /// What the document gets wrong.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The entry of a settler good's key, or null.
    /// </summary>
    public SettlerLook? Of(string? good) => good is not null && byGood.TryGetValue(good, out var look) ? look : null;

    /// <summary>
    /// The entries, by their goods' keys.
    /// </summary>
    public IEnumerable<SettlerLook> All => byGood.Values.OrderBy(l => l.Good, StringComparer.Ordinal);

    /// <summary>
    /// The document of a render context, parsed once for every map it shows.
    /// </summary>
    public static SettlerLooks Of(Sadk.Presentation.Rendering.RenderContext rc) => rc.Shared(() => Parse(rc.Document(Path)));

    /// <summary>
    /// The entries of a document; null gives none. A later entry of a good takes the earlier one's place.
    /// </summary>
    public static SettlerLooks Parse(XDocument? doc)
    {
        var looks = new SettlerLooks();
        foreach (var e in doc?.Root?.Elements("Settler") ?? Enumerable.Empty<XElement>())
        {
            string Text(string name) => (string?)e.Attribute(name) ?? "";
            bool Flag(string name) => string.Equals(Text(name), "true", StringComparison.OrdinalIgnoreCase);
            var good = Text("good");
            if (good.Length == 0)
            {
                looks.Problems.Add($"{Path}: a <Settler> without a good: left out");
                continue;
            }
            float scale = 1f;
            if (Text("scale") is { Length: > 0 } text && !(float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out scale) && scale > 0))
            {
                looks.Problems.Add($"{Path}: <Settler good=\"{good}\"> scale=\"{text}\" is no size: 1");
                scale = 1f;
            }
            var look = new SettlerLook(good)
            {
                Npc = Text("npc"), Animal = Text("animal"), Scale = scale, Strike = Text("strike"), Fights = Flag("fights"), WholeLook = Flag("wholeLook"),
            };
            if (look.Npc.Length > 0 && look.Animal.Length > 0)
            {
                looks.Problems.Add($"{Path}: <Settler good=\"{good}\"> has both npc and animal: the npc");
                look = look with { Animal = "" };
            }
            looks.byGood[good] = look;
        }
        return looks;
    }
}
