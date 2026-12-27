using Godot;
using Sadk.Engine.Settings;
using Sadk.Presentation.Settings;

namespace Sadk.Presentation.Ui;

/// <summary>
/// The interface's size: the game window's content scale (Godot's <c>Window.ContentScaleFactor</c>), which draws every screen,
/// layout and text that many times larger while the 3D view keeps the window's full resolution. The original draws its
/// layouts at their real pixels (it has no virtual resolution), so on a screen with many pixels per inch, a Retina screen
/// most of all, its interface comes out small; <see cref="InterfaceSettings.Size"/> sets the scale, and its default, Auto,
/// takes the screen's own (<see cref="Auto"/>). Either is held down to what the window has room for (<see cref="Limit"/>). The
/// remake's: the original has no such setting.
/// </summary>
public static class UiScale
{
    /// <summary>
    /// The window's content scale now: 2 draws the interface twice as large.
    /// </summary>
    public static float Factor { get; private set; } = 1;

    /// <summary>
    /// The screen's backing scale: how many of the window's pixels one of the system's points has (2 on a Retina screen;
    /// 1 on Windows and X11, where a point is a pixel).
    /// </summary>
    public static float ScreenScale { get; private set; } = 1;

    /// <summary>
    /// The cursor's smallest move in the viewport's units, <see cref="ScreenScale"/> ÷ <see cref="Factor"/>: the system moves
    /// it by whole points, which the content scale divides (the match camera's edge scrolling, <c>CameraInput.CursorStep</c>).
    /// </summary>
    public static float CursorStep => ScreenScale / Factor;

    /// <summary>
    /// How large the hardware cursor's pictures are drawn, <see cref="Factor"/> ÷ <see cref="ScreenScale"/>: macOS already
    /// draws a cursor picture's pixels as points, the other systems at the screen's pixels (<see cref="UiCursor"/>).
    /// </summary>
    public static float CursorScale => Factor / ScreenScale;

    /// <summary>
    /// After a change of <see cref="Factor"/> or <see cref="ScreenScale"/>.
    /// </summary>
    public static event Action? Changed;

    /// <summary>
    /// Scales <paramref name="window"/> (the game's root window) as the settings say, and again whenever the setting, the
    /// window's screen or its DPI change.
    /// </summary>
    public static void Attach(Window window)
    {
        Apply(window);
        InterfaceSettings.Current.Changed += () => Apply(window);
        // a window moved to a screen of another scale: macOS and Wayland say so, Windows resizes the window
        window.DpiChanged += () => Apply(window);
        window.SizeChanged += () => Apply(window);
    }

    /// <summary>
    /// The interface size Auto picks on a screen: its backing scale where the system has one (macOS, Wayland: 2 on a Retina
    /// screen), on Windows its display scaling (the screen's DPI over 96, to a quarter); 1 elsewhere and without a screen.
    /// </summary>
    public static float Auto(int screen)
    {
        if (DisplayServer.GetName() == "headless") return 1;
        float scale = DisplayServer.ScreenGetScale(screen);
        if (scale > 1) return scale;
        if (OS.GetName() == "Windows") return Math.Max(1, MathF.Round(DisplayServer.ScreenGetDpi(screen) / 96f * 4) / 4);
        return 1;
    }

    /// <summary>
    /// The room the interface needs in its own units: the options' frame (<c>menuoptions.xml</c>, 1024 × 768), the largest of the
    /// original's panels and the one the size is changed in.
    /// </summary>
    public static readonly Vector2I Room = new(1024, 768);

    /// <summary>
    /// The largest scale at which a window of <paramref name="window"/> pixels still has <see cref="Room"/>: a step of the setting
    /// (1.25 at 1920 × 1080, 1.75 at 2560 × 1440, 2.5 at 3840 × 2160), at least 1. A step more cuts the options' frame at the top and
    /// the bottom, two take its tabs and its close button off the screen, and with them the way back; Windows' own scaling of a small
    /// screen is often beyond it.
    /// </summary>
    public static float Limit(Vector2I window)
    {
        float fits = Math.Min(window.X / (float)Room.X, window.Y / (float)Room.Y);
        float limit = 1;
        foreach (int step in SettingsSchema.Of<InterfaceSettings>().Find(nameof(InterfaceSettings.Size))!.Choices!)
            if (step / 100f <= fits) limit = Math.Max(limit, step / 100f);
        return limit;
    }

    /// <summary>
    /// The scale of a window: the size set in percent, or <paramref name="auto"/> for 0, no larger than its <see cref="Limit"/>.
    /// </summary>
    public static float Of(int size, float auto, Vector2I window) => Math.Min(size > 0 ? size / 100f : auto, Limit(window));

    static void Apply(Window window)
    {
        bool headless = DisplayServer.GetName() == "headless";
        int screen = headless ? 0 : DisplayServer.WindowGetCurrentScreen();
        float screenScale = headless ? 1 : Math.Max(1, DisplayServer.ScreenGetScale(screen));
        float factor = Of(InterfaceSettings.Current.Size, Auto(screen), window.Size);
        if (factor == Factor && screenScale == ScreenScale && Mathf.IsEqualApprox(window.ContentScaleFactor, factor)) return;
        Factor = factor;
        ScreenScale = screenScale;
        window.ContentScaleFactor = factor;
        Changed?.Invoke();
    }
}
