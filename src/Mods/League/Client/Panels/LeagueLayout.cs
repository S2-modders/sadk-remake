using Core.Game.Rendering;
using Core.Game.Rendering.Hud;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Presentation.Ui;

namespace League.Client.Panels;

/// <summary>
/// The mod's layout (<c>assets/game/ui/layout/league.xml</c>) built into the game's screen (<see cref="IMatchHud"/>), and
/// the pictures and texts of the wares.
/// </summary>
sealed class LeagueLayout
{
    /// <summary>
    /// The layout's path in the file system.
    /// </summary>
    public const string File = "game/ui/layout/league.xml";

    readonly MatchContext c;
    readonly IMatchHud hud;
    readonly UiElement root;

    LeagueLayout(MatchContext c, IMatchHud hud, UiElement root) => (this.c, this.hud, this.root) = (c, hud, root);

    /// <summary>
    /// The layout for a match's screen; null, reported, when it is missing.
    /// </summary>
    public static LeagueLayout? Of(MatchContext c, IMatchHud hud) => hud.Layout(File) is { } root ? new(c, hud, root) : null;

    public UiBuilder Ui => hud.Ui;

    /// <summary>
    /// An element of the layout's root.
    /// </summary>
    public UiElement Element(string name) => root.Child(name);

    // what a panel leaves free at the screen's upper and lower edge; the room the minimap takes in the lower corner
    const float Margin = 12f, Corner = 250f;

    /// <summary>
    /// A panel of the layout, anchored to its side of the screen.
    /// </summary>
    public Control Panel(string name)
    {
        var e = Element(name);
        var panel = hud.Add(e);
        var screen = panel.GetParent<Control>();
        bool bottom = e.DeploymentAttr("aligny") == "bottom";
        panel.PivotOffset = panel.Size * new Vector2(0.5f, bottom ? 1f : 0.5f);
        screen.Resized += Fit;
        Fit();
        return panel;

        // the interface may be larger than the window has room for (a small window, the interface size of the options): the panel is
        // drawn smaller then, one at the lower edge clear of the minimap
        void Fit()
        {
            var room = screen.Size - new Vector2(bottom ? 2 * Corner : 2 * Margin, 2 * Margin);
            if (room.X <= 0 || room.Y <= 0) return;
            panel.Scale = Vector2.One * Math.Min(1f, Math.Min(room.X / panel.Size.X, room.Y / panel.Size.Y));
        }
    }

    /// <summary>
    /// A widget of the layout made once more under a parent, moved by an offset (a list's rows).
    /// </summary>
    public Control Copy(UiElement e, Control parent, Vector2 offset, string kind)
    {
        var copy = Ui.Build(e, parent, parent.Size, kind);
        copy.Position += offset;
        return copy;
    }

    /// <summary>
    /// The picture of a good (its game's good) or of an item (<c>&lt;itemPictures&gt;</c> by its mesh), or null.
    /// </summary>
    public Texture2D? PictureOf(StatDef? ware) => ware switch
    {
        LeagueGoodDef good => Definition<GoodDef>(BaseKinds.Good, good.Good) is { } own ? hud.PictureOf(own) : null,
        LeagueItemDef item => Picture("itemPictures", item.Mesh),
        _ => null,
    };

    /// <summary>
    /// The picture of an ability's button (<c>&lt;abilityPictures&gt;</c> by the ability's key).
    /// </summary>
    public Texture2D? AbilityPicture(string ability) => Picture("abilityPictures", ability);

    AtlasTexture? Picture(string group, string name)
    {
        var e = Element(group);
        if (name.Length == 0) return null;
        var picture = e.Child(name) is { Exists: true } own ? own : e.Child("default");
        return Ui.Picture(picture.Attr("texture"), picture.Attr("mapping"));
    }

    /// <summary>
    /// A definition of the mod's by its kind and key, or null.
    /// </summary>
    public T? Definition<T>(string kind, string key) where T : class =>
        key.Length > 0 && c.Registry is { } r && r.TryGet(kind, key, out RegistryEntry? e) ? e?.Definition as T : null;

    /// <summary>
    /// The good or item of a key.
    /// </summary>
    public StatDef? Ware(string key) => Definition<StatDef>(LeagueNames.GoodKind, key) ?? Definition<StatDef>(LeagueNames.ItemKind, key);

    /// <summary>
    /// A text by its key, localised; what stands in braces is filled in.
    /// </summary>
    public static string Text(string key, params object[] values)
    {
        string text = TranslationServer.Translate(key);
        return values.Length == 0 ? text : string.Format(System.Globalization.CultureInfo.CurrentCulture, text, values);
    }

    /// <summary>
    /// What a ware gives a champ, a line each: an item its two goods' stats and its own, as the hero gets them. More reach is for the
    /// champs that shoot (<see cref="HeroSystem.StatsOf"/>): for one of close quarters the line says that it gets nothing of it.
    /// </summary>
    public IEnumerable<string> StatsOf(StatDef d, string champ)
    {
        var all = default(HeroStats).With(d);
        if (d is LeagueItemDef built)
            foreach (string good in new[] { built.First, built.Second })
                if (Ware(good) is { } part) all = all.With(part);
        (string Name, int Value)[] stats =
        [
            ("life", all.Life), ("armour", all.Armour), ("damage", all.Damage), ("range", all.Range), ("speed", all.Speed), ("haste", all.Haste),
            ("power", all.Power), ("bounty", all.Bounty),
        ];
        bool close = Definition<LeagueChampDef>(LeagueNames.ChampKind, champ) is { Range: <= 1 };
        foreach (var (name, value) in stats)
            if (value != 0) yield return Text(name == "range" && close ? "!league.stat.range.close" : $"!league.stat.{name}", value);
        if (d is LeagueGoodDef { Heal: > 0 and var heal }) yield return Text("!league.stat.heal", heal);
        if (d is LeagueItemDef { Effect.Length: > 0 and _ } item)
            yield return Text($"!{item.Effect}", Definition<LeagueEffectDef>(HeroNames.EffectKind, item.Effect)?.Amount ?? 0);
    }
}
