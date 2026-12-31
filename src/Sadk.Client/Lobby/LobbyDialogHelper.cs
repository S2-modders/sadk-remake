using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// Shared builder helpers for the original lobby XML dialogs (<c>NormalDialog_Dialog</c> in <c>templates.xml</c>):
/// builds the <c>&lt;Dialog&gt;</c> container with its <c>&lt;background&gt;</c> nine-slice, <c>&lt;Title&gt;</c>,
/// <c>&lt;description&gt;</c> child labels. The lobby's controls (<c>editex</c>, <c>listbox2</c>, <c>comboboxnew</c>,
/// <c>dropdownmenu</c>, <c>overlaybutton</c>) are the engine's widget kinds of every layout (<see cref="UiWidgetKinds.Base"/>).
/// </summary>
internal static class LobbyDialogHelper
{
    /// <summary>
    /// Builds a <c>NormalDialog_Dialog</c>-based layout centred on screen: <c>Dialog</c> (with its <c>&lt;background&gt;</c>
    /// nine-slice), its children, and <c>Title</c>. Returns the built <c>Dialog</c> control and its <see cref="UiElement"/>.
    /// </summary>
    public static (Control? Dialog, UiElement? DialogElement) BuildNormalDialog(UiBuilder ui, Control host, XDocument? layout, int? bodySize)
    {
        if (layout?.Root is not { } rootXml) return (null, null);
        var root = ui.Templates.Element(rootXml);
        var dialogEl = root.Child("Dialog");
        var dialogRect = dialogEl.Exists ? dialogEl.Rect(ui.Screen, ui.Screen) : root.Rect(ui.Screen, ui.Screen);
        var size = dialogRect.Size;
        if (size.X <= 0 || size.Y <= 0) size = new Vector2(345, 360);

        DialogParts.Centre(host, size);

        Control? dialog = null;
        if (dialogEl.Exists)
        {
            dialog = ui.Build(dialogEl, host, size, "picture");
            dialog.Position = Vector2.Zero;
            dialog.Size = size;
            dialog.MouseFilter = Control.MouseFilterEnum.Stop;
            if (dialogEl.Child("background") is { Exists: true } bg)
                ui.Shape(dialog, bg, dialogEl);
        }

        if (root.Child("Title") is { Exists: true } titleEl)
        {
            var title = ui.Build(titleEl, host, size, "label");
            title.MouseFilter = Control.MouseFilterEnum.Ignore;
        }

        if (bodySize is { } fs) ApplyBodyFontSize(host, fs);
        return (dialog, dialogEl);
    }

    /// <summary>
    /// Attaches the <c>&lt;description&gt;</c> label above or beside a child widget (e.g. <c>Username</c>, <c>CDKey</c>,
    /// <c>Password</c>, <c>SaveUsername</c> in <c>lobbyLoginDialog.xml</c>).
    /// </summary>
    public static void AttachDescription(Control? parentControl, UiElement? parentElement, string childName)
    {
        if (parentControl is null || parentElement is null) return;
        if (parentControl.FindChild(childName, true, false) is not Control target) return;
        var desc = parentElement.Child(childName).Child("description");
        if (!desc.Exists) return;

        var offset = desc.Pair("offset") ?? Vector2.Zero;
        string align = desc.Attr("align")?.ToLowerInvariant() ?? "left";
        string font = desc.Attr("font") ?? "Subline_Garamond";
        string content = desc.Attr("content") ?? "";
        var colour = UiLayout.Colour(desc.Attr("color"));
        // NormalDialog_Edit descriptions sit above the edit box; CheckBox descriptions sit to its left.
        if (target is UiEdit && offset == Vector2.Zero) offset = new Vector2(0, -18);
        else if (target is UiButton && offset == Vector2.Zero) offset = new Vector2(-240, 2);

        var label = UiBuilder.Text(target, new UiText(content, font, colour, align, Vector2.Zero, offset, false), centred: false);
        label.Name = "Description";
    }

    /// <summary>
    /// Adds a wrapped plain text label inside a <c>textblock</c> container (e.g. <c>GameSettings</c>, <c>PlayerList</c>).
    /// </summary>
    public static Label? AttachTextBlock(Control? root, string name, int? bodySize)
    {
        if (root?.FindChild(name, true, false) is not Control host) return null;
        var label = new Label
        {
            Name = "Content",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ClipText = false,
        };
        // the block's own rectangle: anchors and offsets both (anchors alone would keep a size as offsets on top of the
        // anchored rectangle, so a block wrapped and centred on twice its width)
        label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        UiFonts.StyleLayout(label, "Body_Arial");
        if (bodySize is { } fs) label.AddThemeFontSizeOverride("font_size", fs);
        host.AddChild(label);
        return label;
    }

    /// <summary>
    /// A session notice as the status line shows it: every key written into the text as <c>&lt;!key&gt;</c> (<c>name &lt;!Player
    /// joined game&gt;</c>, the join and leave notices) replaced by its translation, and a key that ends the text, alone or after
    /// <c>- </c> or <c>: </c> (the kick's reason, <c>&lt;!You were kicked!&gt; - !PASSWORD_MISMATCH</c>), translated. A notice whose text
    /// is the log's alone names the player's text by its key (<see cref="Sadk.Session.Net.SessionNotice.Key"/>).
    /// </summary>
    public static string NoticeText(in Sadk.Session.Net.SessionNotice notice) => notice.Key is { } key ? Sadk.Engine.Text.Locale.Localize(key) : NoticeText(notice.Text);

    /// <inheritdoc cref="NoticeText(in Sadk.Session.Net.SessionNotice)"/>
    public static string NoticeText(string text)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(text, "<(![^<>]+)>", m => Sadk.Engine.Text.Locale.Localize(m.Groups[1].Value));
        return System.Text.RegularExpressions.Regex.Replace(s, "(^|- |: )(![^<>]+)$", m => m.Groups[1].Value + Sadk.Engine.Text.Locale.Localize(m.Groups[2].Value));
    }

    /// <summary>
    /// The dialog's status line at <paramref name="at"/>, as wide as the dialog between equal margins: one line, cut with dots
    /// and whole in its tip, or <paramref name="wrapped"/>.
    /// </summary>
    public static Label StatusLine(Control dialog, Vector2 at, float height, int? bodySize, bool wrapped = false)
    {
        var label = new Label
        {
            Name = "Status",
            Position = at,
            Size = new Vector2(Math.Max(100, dialog.Size.X - 2 * at.X), height),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = wrapped ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Pass,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        };
        if (wrapped) label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        else label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        UiFonts.StyleLayout(label, "Body_Arial");
        if (bodySize is { } fs) label.AddThemeFontSizeOverride("font_size", fs);
        dialog.AddChild(label);
        return label;
    }

    /// <summary>
    /// Writes a status line, an error in red.
    /// </summary>
    public static void SetStatus(Label? label, string text, bool isError)
    {
        if (label is null) return;
        label.Text = label.TooltipText = text;
        label.SelfModulate = isError ? new Color(1f, 0.35f, 0.35f, 1f) : new Color(0.95f, 0.92f, 0.78f, 1f);
    }

    /// <summary>
    /// The text of a game list's cell. The cell stays in its column (its rectangle is the column's, from the layout): a long text is
    /// cut at its edge, where the original's runs into the next column.
    /// </summary>
    public static void SetRowLabel(Control row, string childName, string value, bool localize)
    {
        if (row.FindChild(childName, true, false) is not Control cell) return;
        if ((cell as Label ?? cell.FindChild("Text", false, false) as Label) is not { } label) return;
        label.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
        label.Text = localize ? Sadk.Engine.Text.Locale.Localize(value) : value;
        if (cell != label) cell.ClipContents = true;
    }

    static void ApplyBodyFontSize(Node node, int size)
    {
        if (node is Label l && !l.HasThemeFontSizeOverride("font_size") && l.ThemeTypeVariation.IsEmpty)
            l.AddThemeFontSizeOverride("font_size", size);
        foreach (var child in node.GetChildren())
            ApplyBodyFontSize(child, size);
    }
}
