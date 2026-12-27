using Godot;

namespace Sadk.Presentation.Settings;

/// <summary>
/// The key that switches between the window and the full screen on every screen of the game (<see cref="Action"/>, F11 and
/// Alt+Enter; <see cref="WindowSettings.SwitchFullscreen"/>). The remake's: the original changes its display mode in its options
/// alone. The game adds one, in front of everything that takes keys, so that Alt+Enter is no Enter for a chat or a dialog; a window
/// of its own (Godot's <c>Window</c>, the map editor's dialogs) is a viewport that keeps its keys, and gets one as its child.
/// </summary>
public sealed partial class FullscreenKey : Node
{
    /// <summary>
    /// The input action (settings.xml <c>&lt;Input&gt;</c>).
    /// </summary>
    public const string Action = "engine.fullscreen";

    /// <summary>
    /// The action with its default keys, for <see cref="InputActions.Declare"/>.
    /// </summary>
    public static IReadOnlyList<(string Action, InputEvent[] Events)> Defaults => new (string, InputEvent[])[]
    {
        (Action, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.F11 }, new InputEventKey { PhysicalKeycode = Key.Enter, AltPressed = true } }),
    };

    /// <summary>
    /// Whether the player bound the pressed key to another action while this one has its default keys: the player's own binding goes
    /// first (F11 was free before 0.4.1). Only an action that is <paramref name="declared"/> takes a key: the settings keep the
    /// bindings of a mod that is switched off.
    /// </summary>
    public static bool GivesWay(InputSettings settings, InputBinding pressed, Func<string, bool> declared) =>
        !settings.IsBound(Action) && settings.Actions.Any(a => a != Action && settings.IsBound(a) && declared(a)
            && settings.Of(a)!.Any(b => b with { Physical = pressed.Physical } == pressed));

    public override void _Input(InputEvent @event)
    {
        // the keys alone: Ctrl+Alt+Enter is another key
        if (InputActions.Rebinding || !@event.IsActionPressed(InputActions.Name(Action), allowEcho: true, exactMatch: true)) return;
        if (InputBinding.From(@event) is { } pressed && GivesWay(InputSettings.Current, pressed, static a => InputMap.HasAction(InputActions.Name(a)))) return;
        GetViewport().SetInputAsHandled();
        // held down, it stays this key and switches once
        if (@event.IsEcho()) return;
        WindowSettings.Current.SwitchFullscreen();
        WindowSettings.Current.NotifyChanged();
    }
}
