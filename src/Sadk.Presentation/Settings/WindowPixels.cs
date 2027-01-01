using Godot;

namespace Sadk.Presentation.Settings;

/// <summary>
/// The window's pixels against the screen's own. They are the same everywhere but on a Mac with a Retina screen and a plain one:
/// Godot gives every window the pixels of the sharpest screen that was connected at the start (<c>DisplayServer.ScreenGetMaxScale</c>),
/// also on the plain screen, where macOS draws the finished picture at half the size. A 2560 × 1440 monitor beside a MacBook's screen
/// is 5120 × 2880 to Godot. The settings count in the screen's own pixels (the window's size, the interface's, the render scale), and
/// what they set is divided by <see cref="Share"/>.
/// </summary>
public static class WindowPixels
{
    /// <summary>
    /// How many of the window's pixels one of the system's points has on a screen: 2 on a Retina screen and on every screen beside
    /// one; 1 on Windows and X11, where a point is a pixel.
    /// </summary>
    public static float PerPoint(int screen)
    {
        if (DisplayServer.GetName() == "headless") return 1;
        return Math.Max(1, OS.GetName() == "macOS" ? DisplayServer.ScreenGetMaxScale() : DisplayServer.ScreenGetScale(screen));
    }

    /// <summary>
    /// How many of the screen's own pixels one of the window's pixels has along each axis: 1, or 0.5 on a Mac's plain screen beside a
    /// Retina one.
    /// </summary>
    public static float Share(int screen) =>
        DisplayServer.GetName() == "headless" ? 1 : ShareOf(DisplayServer.ScreenGetScale(screen), PerPoint(screen));

    /// <summary>
    /// <see cref="Share"/> of a screen with <paramref name="own"/> pixels a point in a window with <paramref name="window"/>; never
    /// above 1: a Retina screen connected after the start shows each of the window's pixels on several of its own, and there is
    /// nothing finer to draw.
    /// </summary>
    public static float ShareOf(float own, float window) => Math.Min(1, Math.Max(1, own) / Math.Max(1, window));

    /// <summary>
    /// A size in the window's pixels, in the screen's own.
    /// </summary>
    public static Vector2I ToScreen(Vector2I window, float share) => (Vector2I)((Vector2)window * share).Round();

    /// <summary>
    /// A size in the screen's own pixels, in the window's.
    /// </summary>
    public static Vector2I ToWindow(Vector2I screen, float share) => (Vector2I)((Vector2)screen / share).Round();
}
