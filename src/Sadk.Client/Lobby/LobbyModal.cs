using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// A small dialog over the lobby's lists and rooms, hidden until it is opened: <c>OkayButton</c> and Enter confirm,
/// <c>AbortButton</c> and Esc cancel.
/// </summary>
public abstract partial class LobbyModal : Control
{
    /// <summary>
    /// The layout's <c>OkayButton</c>.
    /// </summary>
    protected UiButton? OkayButton { get; private set; }

    /// <summary>
    /// Builds the layout's dialog into this control; null without a layout.
    /// </summary>
    protected Control? Build(string name, UiBuilder ui, XDocument? layout, int? bodySize)
    {
        Name = name;
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        var (dialog, _) = LobbyDialogHelper.BuildNormalDialog(ui, this, layout, bodySize);
        OkayButton = dialog?.FindChild("OkayButton", true, false) as UiButton;
        if (OkayButton is not null) OkayButton.Pressed += Confirm;
        if (dialog?.FindChild("AbortButton", true, false) is UiButton abort) abort.Pressed += Cancel;
        return dialog;
    }

    /// <summary>
    /// Shows the dialog above its siblings.
    /// </summary>
    protected void Raise()
    {
        Visible = true;
        GetParent()?.MoveChild(this, -1);
    }

    /// <summary>
    /// Okay's press.
    /// </summary>
    public abstract void Confirm();

    /// <summary>
    /// Cancel's press: the dialog closes.
    /// </summary>
    public virtual void Cancel() => Visible = false;

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        bool confirm = k.Keycode is Key.Enter or Key.KpEnter;
        if (!confirm && k.Keycode != Key.Escape) return;
        GetViewport().SetInputAsHandled();
        if (confirm) Confirm();
        else Cancel();
    }
}
