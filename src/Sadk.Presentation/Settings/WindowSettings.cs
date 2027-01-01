using Godot;
using Sadk.Engine.Settings;

namespace Sadk.Presentation.Settings;

/// <summary>
/// How the game's window is shown.
/// </summary>
public enum WindowMode
{
    /// <summary>
    /// A window of <see cref="WindowSettings.Width"/> × <see cref="WindowSettings.Height"/> (the original's "Windowed").
    /// </summary>
    Windowed,

    /// <summary>
    /// A borderless window over the whole screen (Godot's fullscreen mode; switching to other windows is instant), the default.
    /// </summary>
    Borderless,

    /// <summary>
    /// Exclusive fullscreen (the original's "Fullscreen"; on Windows it allows variable refresh rates and may run a little
    /// faster). Godot keeps the screen's resolution; <see cref="Rendering.RenderSettings.RenderScale"/> lowers the 3D view's.
    /// </summary>
    Fullscreen,
}

/// <summary>
/// Waiting for the screen's refresh (Godot's V-Sync modes).
/// </summary>
public enum VSync
{
    Off,

    /// <summary>
    /// The original's (<c>engine.xml vsync="true"</c>; the default).
    /// </summary>
    On,

    Adaptive,
    Mailbox,
}

/// <summary>
/// The game window's settings (<c>&lt;Window&gt;</c> of the game folder's <c>settings.xml</c>): the mode, the windowed size, the
/// screen, V-Sync and the frame limit. The game applies them at the start, before the first picture, and again on every
/// <see cref="SettingsSection.NotifyChanged"/>. The defaults are the whole screen without a border (the maintainer, 2026-12-27; a
/// key switches to the window and back, <see cref="FullscreenKey"/>), a window of the project's size (1600 × 900) and Godot's
/// V-Sync on, as the original; the original has no frame limiter.
/// </summary>
[SettingsSection("Window", "!engine.window")]
public sealed class WindowSettings : SettingsSection
{
    /// <summary>
    /// The run's window settings, the one object the game keeps in <c>settings.xml</c>.
    /// </summary>
    public static WindowSettings Current { get; } = new();

    [Setting("mode")]
    public WindowMode Mode { get; set; } = WindowMode.Borderless;

    /// <summary>
    /// The mode the window is shown in: <see cref="Mode"/>, but a window in a run nobody plays (<see cref="WindowByDefault"/>) unless
    /// a mode was chosen.
    /// </summary>
    public WindowMode Shown => WindowByDefault && !IsChosen(nameof(Mode)) ? WindowMode.Windowed : Mode;

    /// <summary>
    /// Set by the game for a run nobody plays (a test, a picture taken by a script): it stays in its window of the size set, and does
    /// not take the screen of whoever works at the machine.
    /// </summary>
    public bool WindowByDefault { get; set; }

    // the full screen the key goes back to: the one it last left
    WindowMode full = WindowMode.Borderless;

    /// <summary>
    /// From the window to the full screen, or back to the window, as the player's choice (the caller announces the change,
    /// <see cref="SettingsSection.NotifyChanged"/>). The full screen is the borderless one, or the exclusive one when the player
    /// left that.
    /// </summary>
    public void SwitchFullscreen()
    {
        if (Shown == WindowMode.Windowed) Mode = full;
        else
        {
            full = Mode;
            Mode = WindowMode.Windowed;
        }
        Choose(nameof(Mode));
    }

    /// <summary>
    /// Keeps the window of a player who gave it a size before 0.4.1: the default was a window then, and the file names no mode for
    /// it. A size is chosen in the window only (the options lock it on a full screen), so today's files always name the mode.
    /// </summary>
    /// <returns>whether something was set, so that the settings are to be written</returns>
    public bool Renew()
    {
        if (IsChosen(nameof(Mode)) || !IsChosen(nameof(Width)) && !IsChosen(nameof(Height))) return false;
        Mode = WindowMode.Windowed;
        Choose(nameof(Mode));
        return true;
    }

    /// <summary>
    /// The window's width in windowed mode, in the screen's own pixels (<see cref="WindowPixels"/>; the project's
    /// <c>window/size/viewport_width</c>).
    /// </summary>
    [Setting("width", Min = 320, Max = 16384)]
    public int Width { get; set; } = 1600;

    /// <summary>
    /// The window's height in windowed mode.
    /// </summary>
    [Setting("height", Min = 240, Max = 16384)]
    public int Height { get; set; } = 900;

    /// <summary>
    /// The screen the window is shown on (0 the first); -1 leaves it where the system puts it.
    /// </summary>
    [Setting("screen", Min = -1, Max = 15)]
    public int Screen { get; set; } = -1;

    [Setting("vsync")]
    public VSync VSync { get; set; } = VSync.On;

    /// <summary>
    /// The most frames per second (0 none).
    /// </summary>
    [Setting("maxFps", Min = 0, Max = 1000, Choices = new[] { 0, 30, 48, 60, 72, 75, 90, 100, 120, 144, 165, 240 })]
    public int MaxFps { get; set; }

    // the window as the player left it for a full screen, and the settings it stood under: the way back restores it
    (bool Maximized, Vector2I Size, Vector2I Position, (int, int, int) Under)? left;
    // the settings were shown once: the window before that is the engine's own
    bool applied;

    /// <summary>
    /// Shows the window as the settings say (nothing on a display server without windows, such as <c>--headless</c>). Back from a full
    /// screen it is the window the player left, moved, resized or maximized by hand, unless its settings changed meanwhile.
    /// </summary>
    public void Apply()
    {
        Godot.Engine.MaxFps = MaxFps;
        if (DisplayServer.GetName() == "headless") return;
        bool first = !applied;
        applied = true;
        var vsync = VSync switch
        {
            VSync.Off => DisplayServer.VSyncMode.Disabled,
            VSync.Adaptive => DisplayServer.VSyncMode.Adaptive,
            VSync.Mailbox => DisplayServer.VSyncMode.Mailbox,
            _ => DisplayServer.VSyncMode.Enabled,
        };
        // only a change (a driver that cannot change it warns at every call)
        if (DisplayServer.WindowGetVsyncMode() != vsync) DisplayServer.WindowSetVsyncMode(vsync);
        int screen = Screen >= 0 && Screen < DisplayServer.GetScreenCount() ? Screen : DisplayServer.WindowGetCurrentScreen();
        var mode = Shown switch
        {
            WindowMode.Borderless => DisplayServer.WindowMode.Fullscreen,
            WindowMode.Fullscreen => DisplayServer.WindowMode.ExclusiveFullscreen,
            _ => DisplayServer.WindowMode.Windowed,
        };
        var under = (Width, Height, Screen);
        // a full screen goes to the screen first; a window leaves the full screen first, then gets its size there
        if (mode != DisplayServer.WindowMode.Windowed)
        {
            if (!first && DisplayServer.WindowGetMode() is DisplayServer.WindowMode.Windowed or DisplayServer.WindowMode.Maximized)
                left = (DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Maximized, DisplayServer.WindowGetSize(), DisplayServer.WindowGetPosition(), under);
            if (DisplayServer.WindowGetCurrentScreen() != screen)
            {
                // a maximized window goes there as the plain one it was: moved maximized it gets the screen's own size as its
                // plain one, which Godot takes for a full screen on the way back (Windows)
                if (DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Maximized) DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                DisplayServer.WindowSetCurrentScreen(screen);
            }
            if (DisplayServer.WindowGetMode() != mode) DisplayServer.WindowSetMode(mode);
            return;
        }
        if (left is { } window)
        {
            left = null;
            // its own screen, which the full screen may have left (-1: a screen that is gone)
            int own = DisplayServer.GetScreenFromRect(new Rect2(window.Position, window.Size));
            if (window.Under == under && own >= 0)
            {
                if (window.Maximized)
                {
                    if (DisplayServer.WindowGetCurrentScreen() != own)
                    {
                        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                        DisplayServer.WindowSetCurrentScreen(own);
                    }
                    Maximize();
                    return;
                }
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
                DisplayServer.WindowSetSize(window.Size);
                DisplayServer.WindowSetPosition(window.Position);
                return;
            }
        }
        var area = DisplayServer.ScreenGetUsableRect(screen);
        var size = WindowPixels.ToWindow(new Vector2I(Width, Height), WindowPixels.Share(screen));
        // a window that does not fit between the taskbar and the screen's edges (the screen's own size, say) is shown
        // maximized: as large as the screen allows, with its title bar
        bool fits = area.Size.X <= 0 || area.Size.Y <= 0 || (size.X <= area.Size.X && size.Y <= area.Size.Y);
        if (!fits)
        {
            if (DisplayServer.WindowGetCurrentScreen() != screen) DisplayServer.WindowSetCurrentScreen(screen);
            Maximize();
            return;
        }
        if (DisplayServer.WindowGetMode() != DisplayServer.WindowMode.Windowed)
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
        bool moved = DisplayServer.WindowGetCurrentScreen() != screen;
        if (DisplayServer.WindowGetSize() == size && !moved) return;
        DisplayServer.WindowSetSize(size);
        DisplayServer.WindowSetPosition(area.Position + (area.Size - size) / 2);
    }

    // Wayland still leaves the full screen when it is asked for the maximized window, and answers with a plain one: it is asked again
    void Maximize()
    {
        if (DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Maximized) return;
        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Maximized);
        if (DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Maximized || Godot.Engine.GetMainLoop() is not SceneTree tree) return;
        tree.CreateTimer(0.1, processAlways: true, processInPhysics: false, ignoreTimeScale: true).Timeout += () =>
        {
            if (Shown == WindowMode.Windowed && DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Windowed)
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Maximized);
        };
    }

    /// <summary>
    /// The screen's own resolution (the size a full screen always has: Godot does not change the screen's mode).
    /// </summary>
    public static Vector2I ScreenSize(int screen = -1)
    {
        if (DisplayServer.GetName() == "headless") return new Vector2I(3840, 2160);
        if (screen < 0) screen = DisplayServer.WindowGetCurrentScreen();
        return WindowPixels.ToScreen(DisplayServer.ScreenGetSize(screen), WindowPixels.Share(screen));
    }

    /// <summary>
    /// The window sizes the options screen offers on a screen, largest first: the screen's own resolution, the common
    /// sizes below it, and the size set. Godot cannot list a screen's display modes, and a window may have any size,
    /// so these are suggestions; one that does not fit beside the taskbar opens maximized (<see cref="Apply"/>).
    /// </summary>
    public IReadOnlyList<Vector2I> Sizes(int screen = -1)
    {
        var native = ScreenSize(screen);
        var common = new Vector2I[]
        {
            new(3840, 2160), new(3440, 1440), new(2560, 1600), new(2560, 1440), new(2560, 1080), new(1920, 1200),
            new(1920, 1080), new(1680, 1050), new(1600, 900), new(1440, 900), new(1366, 768), new(1280, 1024),
            new(1280, 800), new(1280, 720), new(1024, 768), new(800, 600),
        };
        return common.Where(s => s.X <= native.X && s.Y <= native.Y).Prepend(native).Append(new Vector2I(Width, Height))
                     .Distinct().OrderByDescending(s => s.X).ThenByDescending(s => s.Y).ToList();
    }
}
