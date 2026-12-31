using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// What the dialogs built from a layout share: the place in the middle of the screen, the frame, a label at its point, a button
/// that is greyed out.
/// </summary>
internal static class DialogParts
{
    /// <summary>
    /// Places a control of <paramref name="size"/> in the middle of its parent (<c>Overlapped::CenterDialog</c>).
    /// </summary>
    public static void Centre(Control c, Vector2 size)
    {
        c.Size = size;
        c.SetAnchorsPreset(Control.LayoutPreset.Center);
        c.OffsetLeft = -size.X / 2;
        c.OffsetRight = size.X / 2;
        c.OffsetTop = -size.Y / 2;
        c.OffsetBottom = size.Y / 2;
    }

    /// <summary>
    /// The layout's <c>dialog</c> element as <paramref name="host"/>'s frame, the host centred on the screen at its size: the
    /// frame takes the clicks and has the element's background; its members are built into it by the caller.
    /// </summary>
    public static UiNode Frame(UiBuilder ui, Control host, UiElement dialog)
    {
        var size = dialog.Rect(ui.Screen, ui.Screen).Size;
        Centre(host, size);
        var frame = new UiNode { Name = "dialog", Size = size, MouseFilter = Control.MouseFilterEnum.Stop };
        host.AddChild(frame);
        ui.Shape(frame, dialog.Child("background"), dialog);
        return frame;
    }

    /// <summary>
    /// A label at the element's point in the frame, in its layout's font or the code's (<paramref name="font"/>); null for an
    /// element the layout does not have. <paramref name="align"/> is the alignment of an element without a text of its own. With
    /// <paramref name="translate"/> the text is a key, translated when it is shown; otherwise it is written localised.
    /// </summary>
    public static Label? Point(UiBuilder ui, UiElement e, Control frame, string content, string? font, string align, bool translate = true)
    {
        if (!e.Exists) return null;
        var at = new Control { Name = e.Name, Position = e.Rect(frame.Size, ui.Screen).Position, MouseFilter = Control.MouseFilterEnum.Ignore };
        frame.AddChild(at);
        var t = e.Text() ?? new UiText("", null, null, align, Vector2.Zero, Vector2.Zero, false);
        var label = UiBuilder.Text(at, t with { Content = content, Font = t.Font ?? font }, centred: false);
        label.AutoTranslateMode = translate ? Node.AutoTranslateModeEnum.Always : Node.AutoTranslateModeEnum.Disabled;
        return label;
    }

    /// <summary>
    /// Enables a button, or disables it and greys it out.
    /// </summary>
    public static void SetEnabled(UiButton? button, bool enabled)
    {
        if (button is null) return;
        button.Disabled = !enabled;
        button.Modulate = enabled ? Colors.White : new Color(0.5f, 0.5f, 0.5f, 1f);
    }
}
