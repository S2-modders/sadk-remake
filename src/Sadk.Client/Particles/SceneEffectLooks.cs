using System.Xml.Linq;
using Sadk.Engine;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// core.game's <c>visuals/scene-effects.xml</c> (docs/remake/renderer.md §16.1), a presentation document: which effect the scene
/// plays when the world tells it something (<see cref="SceneEffects"/>), by the name of the callback.
/// <code><![CDATA[
/// <SceneEffectLooks>
///   <Look callback="fight.strike" effect="HitDamage"/>
/// </SceneEffectLooks>
/// ]]></code>
/// The names of the callbacks are the constants here. The sacrifices' callbacks that follow a definition play what the
/// definition names (<c>SacrificeDef.GfxName</c>, <c>BuffGfxName</c>) unless a <c>&lt;Look&gt;</c> says otherwise for all of
/// them; an empty <c>effect</c> plays nothing. A <c>&lt;Look&gt;</c> of a callback already read replaces it (a mod's patch over
/// the base game's).
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class SceneEffectLooks
{
    /// <summary>
    /// The document's logical path.
    /// </summary>
    public const string Path = "visuals/scene-effects.xml";

    /// <summary>
    /// A sacrifice runs in a building: an effect movie on it until the sacrifice ends (the definition's <c>gfxName</c>;
    /// <c>SacrificeBuilding::StartSacrificeEffect</c> S 006acf10).
    /// </summary>
    public const string SacrificeStarted = "sacrifice.started";

    /// <summary>
    /// A sacrifice is researched: an effect movie on the building until the research ends
    /// (<c>SacrificeBuilding::StartResearchEffect</c> S 006acf70).
    /// </summary>
    public const string SacrificeResearched = "sacrifice.researched";

    /// <summary>
    /// A sacrifice was ordered and waits for its goods: an effect movie on the building until they are there
    /// (<c>SacrificeBuilding::StartWaitForGoodsEffect</c> S 006ad050).
    /// </summary>
    public const string SacrificeOrdered = "sacrifice.ordered";

    /// <summary>
    /// A sacrifice sinks a ship: an effect movie on it (the definition's <c>buffGfxName</c>; slot +0xb8, S 0067f3b0).
    /// </summary>
    public const string ShipSunk = "sacrifice.shipSunk";

    /// <summary>
    /// A sacrifice heals a soldier: an effect movie on him (the definition's <c>buffGfxName</c>; slot +0xbc, S 006819a0).
    /// </summary>
    public const string SoldierHealed = "sacrifice.soldierHealed";

    /// <summary>
    /// A sacrifice reveals a building: an effect movie on it (the definition's <c>buffGfxName</c>; slot +0xc4, S 00681960).
    /// </summary>
    public const string BuildingRevealed = "sacrifice.buildingRevealed";

    /// <summary>
    /// A sacrifice reveals a harbour: a particle effect once at its cell, when the viewer has explored it (the definition's
    /// <c>buffGfxName</c>; slot +0xc0, S 00681fd0).
    /// </summary>
    public const string HarbourRevealed = "sacrifice.harbourRevealed";

    /// <summary>
    /// A blow or a shot hits a soldier: a particle effect once at him, turned to where it came from
    /// (<c>Scene::OnFightStrike</c> S 00683530).
    /// </summary>
    public const string Strike = "fight.strike";

    /// <summary>
    /// The callbacks there are.
    /// </summary>
    public static IReadOnlyList<string> Callbacks { get; } =
        [SacrificeStarted, SacrificeResearched, SacrificeOrdered, ShipSunk, SoldierHealed, BuildingRevealed, HarbourRevealed, Strike];

    readonly Dictionary<string, string> byCallback = new(StringComparer.Ordinal);

    SceneEffectLooks() { }

    /// <summary>
    /// The original's effects, in code (the strings S 007fa8bc, S 007fa8a4 and S 007f9254). The base game's document says the
    /// same; a world without the document (a test, a tool) plays these.
    /// </summary>
    public static SceneEffectLooks Original { get; } = new()
    {
        byCallback =
        {
            [SacrificeResearched] = "sacrificeResearchGfx",
            [SacrificeOrdered] = "sacrificeWaitForGoodsGfx",
            [Strike] = "HitDamage",
        },
    };

    /// <summary>
    /// The effects by their callbacks, the callbacks without a <c>&lt;Look&gt;</c> left out.
    /// </summary>
    public IReadOnlyDictionary<string, string> ByCallback => byCallback;

    /// <summary>
    /// What the document lacks or gets wrong.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The effect a callback plays: the document's, else <paramref name="own"/>, what the definition behind the callback names.
    /// Empty: nothing.
    /// </summary>
    public string Of(string callback, string own = "") => byCallback.GetValueOrDefault(callback, own);

    /// <summary>
    /// The document of a render context, parsed once for every map it shows.
    /// </summary>
    public static SceneEffectLooks Of(Sadk.Presentation.Rendering.RenderContext rc) => rc.Shared(() => Parse(rc.Document(Path)));

    /// <summary>
    /// The looks of a document; null gives the original's (<see cref="Original"/>), with the problem named.
    /// </summary>
    public static SceneEffectLooks Parse(XDocument? doc)
    {
        var l = new SceneEffectLooks();
        if (doc?.Root is not { } root)
        {
            foreach (var (callback, effect) in Original.byCallback) l.byCallback[callback] = effect;
            l.Problems.Add($"{Path}: missing: the original's scene effects");
            return l;
        }
        foreach (var e in root.Elements("Look"))
        {
            if ((string?)e.Attribute("callback") is not { Length: > 0 } callback || !Callbacks.Contains(callback))
            {
                l.Problems.Add($"{Path}: <Look callback=\"{(string?)e.Attribute("callback")}\">: the scene has no such callback ({string.Join(", ", Callbacks)}): left out");
                continue;
            }
            if ((string?)e.Attribute("effect") is { } effect) l.byCallback[callback] = effect.Trim();
            else l.byCallback.Remove(callback);
        }
        return l;
    }
}
