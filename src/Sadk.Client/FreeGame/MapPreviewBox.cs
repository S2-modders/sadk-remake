using Core.Game.Rendering;
using Godot;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.FreeGame;

/// <summary>
/// The map preview of the free game and of a room: the map's picture in the layout's <c>MapPreview</c> and the start markers
/// <c>start0..7</c> on it.
/// </summary>
internal sealed class MapPreviewBox
{
    readonly Control? box;
    readonly Vector2 size;
    readonly Rect2? mapping;
    readonly Label?[] markers = new Label?[8];

    /// <param name="box">the built <c>MapPreview</c>; null: a layout without one shows nothing</param>
    /// <param name="settings">the element that holds <c>MapPreviewFrame</c>, for the shape's mapping</param>
    public MapPreviewBox(Control? box, UiElement? settings)
    {
        this.box = box;
        if (UiLayout.Numbers(settings?.Child("MapPreviewFrame").Child("MapPreview").Child("shape").Attr("mapping")) is [var x, var y, var w, var h])
            mapping = new Rect2(x, y, w, h);
        if (box is null) return;
        size = box.Size;
        for (int i = 0; i < markers.Length; i++)
            if (box.FindChild($"start{i}", false, false) is UiNode m) markers[i] = m.Label;
    }

    /// <summary>
    /// <c>UpdateMapPreviewImage</c> S 005e7220: the package's picture in the preview's shape (its mapping, the inner 120 × 120
    /// of 128), in place of the template's frame picture; a map without a picture keeps what is shown.
    /// </summary>
    public void Show(byte[]? png)
    {
        var image = new Image();
        if (box is null || png is null || image.LoadPngFromBuffer(png) != Error.Ok) return;
        var texture = ImageTexture.CreateFromImage(image);
        if (box.GetNodeOrNull<Control>("Shape") is { } shape)
        {
            box.RemoveChild(shape);
            shape.QueueFree();
        }
        var picture = new TextureRect
        {
            Name = "Shape",
            Texture = new AtlasTexture { Atlas = texture, Region = mapping ?? new Rect2(Vector2.Zero, texture.GetSize()), FilterClip = true },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        picture.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        box.AddChild(picture);
        box.MoveChild(picture, 0);
        box.Visible = true;
    }

    /// <summary>
    /// <c>MapPreview_PlaceStartMarkers</c> S 005e7cc0: marker i at the start position scaled into the preview (y from the
    /// bottom) with its number i + 1, in <paramref name="colour"/>'s of i where it is given.
    /// </summary>
    public void Place(IReadOnlyList<MapPos> starts, int width, int height, Func<int, Color>? colour = null)
    {
        for (int i = 0; i < markers.Length; i++)
        {
            if (markers[i] is not { } label || label.GetParent() is not Control marker) continue;
            marker.Visible = i < starts.Count && width > 0 && height > 0;
            if (!marker.Visible) continue;
            var (x, y) = FreeGameSetup.MarkerAt(starts[i], width, height, size.X, size.Y);
            marker.Position = new Vector2(x, y);
            label.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
            label.Text = $"{i + 1}";
            if (colour is not null) label.SelfModulate = colour(i);
        }
    }
}
