using Godot;
using Sadk.Engine.Settings;
using Sadk.Engine.Text;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Options;

/// <summary>
/// The slider of the interface's size (<see cref="InterfaceSettings.Size"/>, <see cref="OptionsLayout.SizeSlider"/>): Auto at its left
/// end, then the sizes the window has room for (<see cref="UiScale.Sizes"/>). A new size moves the slider itself, away from under the
/// cursor, so it is applied when the player lets the throttle go, and after the arrows and the wheel once they rest
/// (<see cref="SizeRest"/>).
/// </summary>
public sealed partial class OptionsPanel
{
    /// <summary>
    /// The seconds after the last step of an arrow or the wheel until the size is applied.
    /// </summary>
    public const double SizeRest = 0.5;

    UiSlider? sizeSlider;
    Godot.Timer? sizeRest;

    // the size the slider was moved to and not applied yet
    int? movedSize;

    void BindInterfaceSize()
    {
        sizeSlider = Find("ifcSize") as UiSlider;
        if (sizeSlider is not { } slider) return;
        sizeRest = new Godot.Timer { Name = "SizeRest", OneShot = true, WaitTime = SizeRest };
        sizeRest.Timeout += ApplyInterfaceSize;
        AddChild(sizeRest);
        slider.ValueChanged += v =>
        {
            movedSize = SizeAt(v);
            if (slider.Dragging) sizeRest.Stop();
            else sizeRest.Start();
        };
        slider.Released += ApplyInterfaceSize;
        refreshers.Add(ShowInterfaceSize);
    }

    static int SizeAt(float value)
    {
        var sizes = UiScale.Sizes(UiScale.Largest);
        return sizes[(int)MathF.Round(value * (sizes.Count - 1))];
    }

    void ApplyInterfaceSize()
    {
        sizeRest?.Stop();
        if (movedSize is not { } size) return;
        movedSize = null;
        Set(targets.Interface, SettingsSchema.Of<InterfaceSettings>().Find(nameof(InterfaceSettings.Size))!, size);
    }

    // the positions, the right end and the size set, also when the window changed its size
    void ShowInterfaceSize()
    {
        if (sizeSlider is not { } slider) return;
        var sizes = UiScale.Sizes(UiScale.Largest);
        slider.SnapCount = sizes.Count;
        slider.SetValue(UiScale.PlaceOf(movedSize ?? targets.Interface.Size, sizes) / (float)(sizes.Count - 1), notify: false);
        slider.TextOf = v => SizeAt(v) is > 0 and var size ? $"{size}%" : Locale.Localize("!engine.interface.size.0");
        if ((slider.FindChild("max", false, false) as UiNode)?.Label is { } end) end.Text = $"{sizes[^1]}%";
    }
}
