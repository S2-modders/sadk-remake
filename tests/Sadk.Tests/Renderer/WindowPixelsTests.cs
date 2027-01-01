using Godot;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace Sadk.Tests.Renderer;

/// <summary>
/// A Mac's plain monitor beside its Retina screen: Godot's window has twice the monitor's pixels along each axis
/// (<see cref="WindowPixels"/>), and the interface, the window's size and the 3D view come out at the monitor's own.
/// </summary>
public sealed class WindowPixelsTests
{
    [Theory]
    [InlineData(1f, 1f, 1f)]          // Windows, X11, a Mac with plain screens only
    [InlineData(2f, 2f, 1f)]          // a Retina screen
    [InlineData(1f, 2f, 0.5f)]        // a plain screen beside one
    [InlineData(2f, 1f, 1f)]          // a Retina screen connected after the start
    public void TheShareOfTheScreensPixels(float own, float window, float share) => Assert.Equal(share, WindowPixels.ShareOf(own, window));

    [Fact]
    public void AMonitorBesideARetinaScreenHasItsOwnSizeAndInterface()
    {
        // 2560 x 1440, which Godot calls 5120 x 2880
        var window = new Vector2I(5120, 2880);
        var screen = WindowPixels.ToScreen(window, 0.5f);
        Assert.Equal(new Vector2I(2560, 1440), screen);
        Assert.Equal(window, WindowPixels.ToWindow(screen, 0.5f));
        Assert.Equal(1.85f, UiScale.Limit(screen));
        // Auto is the monitor's own scale, 1: the content scale of Godot's window is then 2
        Assert.Equal(2f, UiScale.Of(0, 1, screen) / 0.5f);
    }

    [Fact]
    public void TheViewKeepsItsScalingWhereThePixelsAreTheScreens()
    {
        foreach (var upscaler in Enum.GetValues<Upscaler>())
        {
            var s = new RenderSettings { Upscaler = upscaler, RenderScale = 0.7f, MipmapBias = -0.5f };
            var (mode, scale, bias) = WorldRenderer.Scaling(s, 1);
            Assert.Equal((upscaler.ToString(), 0.7f, -0.5f), (mode.ToString(), scale, bias));
        }
    }

    [Theory]
    [InlineData(Upscaler.Bilinear, 1f, Viewport.Scaling3DModeEnum.Nearest, 0.5f)]
    [InlineData(Upscaler.Fsr, 1f, Viewport.Scaling3DModeEnum.Nearest, 0.5f)]
    [InlineData(Upscaler.Fsr2, 1f, Viewport.Scaling3DModeEnum.Fsr2, 0.5f)]
    [InlineData(Upscaler.Bilinear, 0.5f, Viewport.Scaling3DModeEnum.Bilinear, 0.25f)]
    [InlineData(Upscaler.Fsr, 0.7f, Viewport.Scaling3DModeEnum.Fsr, 0.35f)]
    [InlineData(Upscaler.Bilinear, 2f, Viewport.Scaling3DModeEnum.Bilinear, 1f)]
    public void TheViewIsDrawnAtTheScreensPixelsNotTheWindows(Upscaler upscaler, float renderScale, Viewport.Scaling3DModeEnum mode, float scale)
    {
        var s = new RenderSettings { Upscaler = upscaler, RenderScale = renderScale, MipmapBias = 0.25f };
        var view = WorldRenderer.Scaling(s, 0.5f);
        Assert.Equal((mode, scale), (view.Mode, view.Scale));
        // the textures as sharp as at this render scale on a screen of its own: Godot adds log2 of the scale below 1
        float drawn = view.MipmapBias + MathF.Log2(Math.Min(view.Scale, 1));
        Assert.Equal(0.25f + MathF.Log2(Math.Min(renderScale, 1)), drawn, 1e-5f);
    }
}
