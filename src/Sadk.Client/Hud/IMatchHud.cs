using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The game screen as a match part uses it (docs/remake/mod-api.md M11; offered in <see cref="MatchContext.Services"/> by the part
/// <see cref="BaseMatchParts.Hud"/>): the screen's widgets hidden for one match, and a mod's own panels put into it for one match, where a
/// widget of <see cref="HudWidgets"/> or a layout patch would be in every match. Everything it gives ends with the match; what a
/// handle undoes earlier goes when it is disposed.
/// <code><![CDATA[
/// ctx.Register(MatchParts.Registry, "mymod.screen", c =>
/// {
///     if (c.Services.Get<IMatchHud>() is not { } hud) return null;            // a match without its HUD
///     var quiet = hud.Hide("goodInfoPanel", "sacrificePanel");
///     var panel = hud.Add(hud.Layout("game/ui/layout/mymod.xml")!.Child("scorePanel"));
///     return Undo.All(quiet, new Undo(panel.QueueFree));
/// });
/// ]]></code>
/// </summary>
[ModApi(Since = "0.5")]
public interface IMatchHud
{
    /// <summary>
    /// The screen is shown: not while <see cref="MatchView.HideHud"/> or the player's key hides it.
    /// </summary>
    bool Shown { get; }

    /// <summary>
    /// Builds the layouts' widgets, with the kinds, templates and pictures of the game screen.
    /// </summary>
    UiBuilder Ui { get; }

    /// <summary>
    /// The size every layout is written for (1024 x 768).
    /// </summary>
    Vector2 Reference { get; }

    /// <summary>
    /// Hides widgets of the screen by their elements' names in <c>menuingame.xml</c> (<c>minimap</c>, <c>goodInfoPanel</c>,
    /// <c>btInfoMap1</c>, <c>chat</c>, …) until the handle is disposed. They stay hidden while a widget's own code would show them; afterwards
    /// a widget that was shown before, or that its code asked to be shown meanwhile, is shown again. Several holders of one widget: it is
    /// back when the last one lets go. A name the screen has no widget of is reported and left out.
    /// </summary>
    IDisposable Hide(params string[] elements);

    /// <summary>
    /// The built widget of an element's name, or null; what a mod does with its node lasts for the match.
    /// </summary>
    T? Built<T>(string element) where T : Control;

    /// <summary>
    /// The root element of a layout document of the mod's (<c>game/ui/layout/mymod.xml</c>), its elements merged with the game screen's
    /// templates; null, reported, when there is none.
    /// </summary>
    UiElement? Layout(string file);

    /// <summary>
    /// Builds an element of a layout as a widget of the screen: in front of the ones there, in the place its <c>deployment</c> gives it,
    /// keeping its corner of the window (<c>alignx</c>, <c>aligny</c>). A click on it is no click on the world. Free it to take it
    /// away.
    /// </summary>
    /// <param name="element">the element</param>
    /// <param name="kind">what it is built as when it names no <c>controltype</c></param>
    Control Add(UiElement element, string kind = "picture");

    /// <summary>
    /// Puts a control of the mod's own over the world and under every widget of the screen: names and bars at things of the world. It
    /// takes no clicks unless its <see cref="Control.MouseFilter"/> says so, and is hidden with the screen.
    /// </summary>
    void AddOverWorld(Control control);

    /// <summary>
    /// The picture the interface shows for a good (its icon in the goods lists, <c>iconconfig.xml</c>), or null for one without.
    /// </summary>
    Texture2D? PictureOf(GoodDef good);
}

/// <summary>
/// <see cref="IMatchHud"/> over the game screen's frame.
/// </summary>
sealed class MatchHudService(MatchContext c, HudFrame frame) : IMatchHud
{
    // a hidden widget: how many hold it, whether its own code wants it shown, and the listener that keeps it hidden
    sealed class Held
    {
        public int Holders;
        public bool Wanted;
        public required Action Listener;
    }

    readonly Dictionary<Control, Held> held = new();

    public bool Shown => c.Match.HudShown;

    public UiBuilder Ui => frame.Ui;

    public Vector2 Reference => HudFrame.Reference;

    public T? Built<T>(string element) where T : Control => frame.Built<T>(element);

    public IDisposable Hide(params string[] elements)
    {
        var mine = new List<Control>();
        foreach (string name in elements)
        {
            if (frame.Built<Control>(name) is not { } widget)
            {
                GD.PrintErr($"core.game.hud: no widget {name} to hide");
                continue;
            }
            Hold(widget);
            mine.Add(widget);
        }
        return new Undo(() =>
        {
            foreach (var widget in mine) Release(widget);
        });
    }

    void Hold(Control widget)
    {
        if (held.TryGetValue(widget, out var known))
        {
            known.Holders++;
            return;
        }
        var h = new Held { Holders = 1, Wanted = widget.Visible, Listener = () => KeepHidden(widget) };
        held[widget] = h;
        widget.Visible = false;
        widget.VisibilityChanged += h.Listener;
    }

    // the widget's own code showed it: kept hidden, and shown when nobody holds it any more
    void KeepHidden(Control widget)
    {
        if (!widget.Visible || !held.TryGetValue(widget, out var h)) return;
        h.Wanted = true;
        widget.Visible = false;
    }

    void Release(Control widget)
    {
        if (!held.TryGetValue(widget, out var h) || --h.Holders > 0) return;
        held.Remove(widget);
        if (!GodotObject.IsInstanceValid(widget)) return;
        widget.VisibilityChanged -= h.Listener;
        widget.Visible = h.Wanted;
    }

    /// <summary>
    /// The match closes: the widgets' nodes go, whoever still holds one.
    /// </summary>
    public void Close()
    {
        foreach (var (widget, h) in held)
            if (GodotObject.IsInstanceValid(widget)) widget.VisibilityChanged -= h.Listener;
        held.Clear();
    }

    public UiElement? Layout(string file)
    {
        if (c.Render.Document(file)?.Root is { } root) return Ui.Templates.Element(root);
        GD.PrintErr($"core.game.hud: {file} missing: no panels of it");
        return null;
    }

    public Control Add(UiElement element, string kind = "picture")
    {
        var panel = Ui.Build(element, frame, HudFrame.Reference, kind);
        frame.AnchorAt(panel, element);
        panel.MouseFilter = Control.MouseFilterEnum.Stop;
        return panel;
    }

    public void AddOverWorld(Control control)
    {
        c.Ui.AddChild(control);
        c.Ui.MoveChild(control, 0);
    }

    public Texture2D? PictureOf(GoodDef good) => c.Icons.Goods.Of(good.Name) is { } icon ? Ui.Picture(icon) : null;
}
