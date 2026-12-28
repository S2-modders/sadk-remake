using Godot;
using Sadk.Engine.Settings;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The interface's size never grows past the window's room for the options (<see cref="UiScale.Limit"/>), where a player could not
/// take it back.
/// </summary>
public sealed class UiScaleTests
{
    [Theory]
    [InlineData(800, 600, 1f)]
    [InlineData(1366, 768, 1f)]
    [InlineData(1280, 960, 1.25f)]    // exactly
    [InlineData(1600, 900, 1.15f)]
    [InlineData(1920, 1080, 1.4f)]
    [InlineData(1920, 1200, 1.55f)]
    [InlineData(2560, 1440, 1.85f)]
    [InlineData(2880, 1800, 2.3f)]
    [InlineData(3840, 2160, 2.8f)]
    [InlineData(7680, 4320, 3f)]      // the setting's largest
    [InlineData(1080, 1920, 1.05f)]
    public void TheLimitIsTheLargestStepTheOptionsFitIn(int width, int height, float limit)
    {
        var window = new Vector2I(width, height);
        Assert.Equal(limit, UiScale.Limit(window));
        if (limit > 1) Assert.True(width / limit >= UiScale.Room.X && height / limit >= UiScale.Room.Y);
    }

    [Theory]
    [InlineData(175, 1f, 1.4f)]       // a size chosen beyond it
    [InlineData(110, 1f, 1.1f)]
    [InlineData(100, 1f, 1f)]
    [InlineData(75, 1f, 0.75f)]
    [InlineData(0, 1.5f, 1.4f)]       // Windows' scaling of a small screen
    [InlineData(0, 1.25f, 1.25f)]
    [InlineData(0, 1f, 1f)]
    public void AChosenSizeAndAutoAreHeldToIt(int size, float auto, float factor) =>
        Assert.Equal(factor, UiScale.Of(size, auto, new Vector2I(1920, 1080)));

    [Fact]
    public void TheSliderHasAutoAndEveryStepTheWindowHasRoomFor()
    {
        Assert.Equal(new[] { 0, 75, 80, 85, 90, 95, 100, 105, 110, 115, 120, 125, 130, 135, 140 }, UiScale.Sizes(1.4f));
        Assert.Equal(new[] { 0, 75, 80, 85, 90, 95, 100 }, UiScale.Sizes(1f));
        // every size of the list of choices stands on a position of its own in a large window
        var sizes = UiScale.Sizes(3f);
        Assert.All(SettingsSchema.Of<InterfaceSettings>().Find(nameof(InterfaceSettings.Size))!.Choices!, c => Assert.Equal(c, sizes[UiScale.PlaceOf(c, sizes)]));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(75, 75)]
    [InlineData(110, 110)]
    [InlineData(112, 110)]            // a size typed into the file
    [InlineData(10, 75)]              // never Auto, which is a size of its own
    [InlineData(200, 140)]            // chosen in a larger window
    public void AChosenSizeStandsAtItsPlaceOrTheNearest(int size, int shown)
    {
        var sizes = UiScale.Sizes(1.4f);
        Assert.Equal(shown, sizes[UiScale.PlaceOf(size, sizes)]);
    }
}
