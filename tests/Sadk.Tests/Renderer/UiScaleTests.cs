using Godot;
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
    [InlineData(1600, 900, 1f)]
    [InlineData(1920, 1080, 1.25f)]
    [InlineData(1920, 1200, 1.5f)]
    [InlineData(2560, 1440, 1.75f)]
    [InlineData(2880, 1800, 2f)]
    [InlineData(3840, 2160, 2.5f)]
    [InlineData(1080, 1920, 1f)]
    public void TheLimitIsTheLargestStepTheOptionsFitIn(int width, int height, float limit)
    {
        var window = new Vector2I(width, height);
        Assert.Equal(limit, UiScale.Limit(window));
        if (limit > 1) Assert.True(width / limit >= UiScale.Room.X && height / limit >= UiScale.Room.Y);
    }

    [Theory]
    [InlineData(175, 1f, 1.25f)]      // a size chosen beyond it
    [InlineData(100, 1f, 1f)]
    [InlineData(75, 1f, 0.75f)]
    [InlineData(0, 1.5f, 1.25f)]      // Windows' scaling of a small screen
    [InlineData(0, 1f, 1f)]
    public void AChosenSizeAndAutoAreHeldToIt(int size, float auto, float factor) =>
        Assert.Equal(factor, UiScale.Of(size, auto, new Vector2I(1920, 1080)));
}
