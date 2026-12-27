using System.Xml.Linq;

namespace Core.Game.Rendering.Borders;

/// <summary>
/// How the posts of one kind draw: the model, the shader, whether they stand at the sea level.
/// </summary>
/// <param name="Kind">the post kind (<see cref="BorderLooks.Land"/>, <see cref="BorderLooks.Water"/>, a mod's own; empty for the
/// default look)</param>
/// <param name="Model">the model's file (a <c>.GR2</c> name is loaded as the <c>.KEX</c> of the same base name)</param>
/// <param name="Shader">the shader (a logical path)</param>
/// <param name="AtSeaLevel">the posts stand at the water level (<c>TerrainGrid::GetSeaLevelHeight</c> S 00687050), else at
/// their cell's height</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record BorderPostLook(string Kind, string Model, string Shader, bool AtSeaLevel);

/// <summary>
/// core.game's <c>visuals/borders.xml</c> (docs/remake/renderer.md §15.2), a presentation document read over the original's
/// code constants: the look of each kind of territory border post.
/// <code><![CDATA[
/// <BorderLooks>
///   <Post kind="land" model="[data]\map\objects\limes.GR2" shader="shaders/objects/border.gdshader"/>
///   <Post kind="water" model="[data]\map\objects\buoy.GR2" shader="shaders/objects/border_water.gdshader" atSeaLevel="true"/>
///   <Default model="[data]\map\objects\limes.GR2" shader="shaders/objects/border.gdshader"/>
/// </BorderLooks>
/// ]]></code>
/// A post's kind is what the rule <c>borders.postKind</c> answers (<see cref="IBorderPostKindRule"/>); the base game's are the
/// original's two lists (<c>BorderMgr::ctor</c> S 006b3290): a post on a cell with the water bit is a <c>water</c> post, every
/// other a <c>land</c> post (<see cref="TerritoryBorders"/>). A <c>&lt;Post&gt;</c> of these two replaces their look and keeps the
/// original's where it leaves an attribute out; a <c>&lt;Post&gt;</c> of another kind takes what it leaves out from
/// <c>&lt;Default&gt;</c>, which also draws a kind without a <c>&lt;Post&gt;</c>. Without a <c>&lt;Default&gt;</c> the default is the
/// original's land post.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class BorderLooks
{
    /// <summary>
    /// The document's logical path.
    /// </summary>
    public const string Path = "visuals/borders.xml";

    /// <summary>
    /// The base game's post kinds: on land, in water.
    /// </summary>
    public const string Land = "land", Water = "water";

    /// <summary>
    /// The original's looks: the <c>limes</c> post and the <c>buoy</c> (S 006b3290), drawn with the remake's two border shaders,
    /// the buoys at the water level.
    /// </summary>
    public static IReadOnlyList<BorderPostLook> Original { get; } =
    [
        new(Land, @"[data]\map\objects\limes.GR2", "shaders/objects/border.gdshader", false),
        new(Water, @"[data]\map\objects\buoy.GR2", "shaders/objects/border_water.gdshader", true),
    ];

    readonly Dictionary<string, BorderPostLook> byKind = new(StringComparer.Ordinal);

    BorderLooks() { }

    /// <summary>
    /// The look of a kind; every kind of <see cref="Original"/> has one, a kind the document has none for gets
    /// <see cref="Default"/>.
    /// </summary>
    public BorderPostLook Of(string kind) => byKind.TryGetValue(kind, out var look) ? look : Default;

    /// <summary>
    /// The looks by kind.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4.1")]
    public IReadOnlyDictionary<string, BorderPostLook> ByKind => byKind;

    /// <summary>
    /// The look of a kind the document has no <c>&lt;Post&gt;</c> for: its <c>&lt;Default&gt;</c>, else the original's land post.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4.1")]
    public BorderPostLook Default { get; private set; } = Original[0] with { Kind = "" };

    /// <summary>
    /// What the document gets wrong.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The document of a render context, parsed once for every map it shows.
    /// </summary>
    public static BorderLooks Of(Sadk.Presentation.Rendering.RenderContext rc) => rc.Shared(() => Parse(rc.Document(Path)));

    /// <summary>
    /// The looks of a document over the original's; null gives the original's.
    /// </summary>
    public static BorderLooks Parse(XDocument? doc)
    {
        var l = new BorderLooks();
        foreach (var o in Original) l.byKind[o.Kind] = o;
        if (doc?.Root is not { } root) return l;
        if (root.Elements("Default").LastOrDefault() is { } d) l.Default = Read(d, l.Default);
        foreach (var e in root.Elements("Post"))
        {
            if ((string?)e.Attribute("kind") is not { Length: > 0 } kind)
            {
                l.Problems.Add($"{Path}: a <Post> without a kind: left out");
                continue;
            }
            l.byKind[kind] = Read(e, l.byKind.TryGetValue(kind, out var was) ? was : l.Default with { Kind = kind });
        }
        return l;
    }

    // an element's look over the one it stands on
    static BorderPostLook Read(XElement e, BorderPostLook was) => was with
    {
        Model = (string?)e.Attribute("model") is { Length: > 0 } m ? m : was.Model,
        Shader = (string?)e.Attribute("shader") is { Length: > 0 } s ? s : was.Shader,
        AtSeaLevel = (string?)e.Attribute("atSeaLevel") is { } a ? string.Equals(a, "true", StringComparison.OrdinalIgnoreCase) : was.AtSeaLevel,
    };
}
