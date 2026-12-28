using Godot;
using Sadk.Engine;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// The player's hands on the match, as a match part takes them over (offered in <see cref="MatchContext.Services"/> by the part
/// <see cref="BaseMatchParts.Build"/>): a mod whose map is another game answers the mouse and the keys itself and leaves the base game's
/// building out, for its match alone. Every handle gives back what it took when it is disposed; all go with the match.
/// <code><![CDATA[
/// ctx.Register(MatchParts.Registry, "mymod.orders", c =>
/// {
///     if (c.Services.Get<IMatchControls>() is not { } hands || c.Services.Get<IWorldPointer>() is not { } pointer) return null;
///     return Undo.All(
///         hands.WithoutBuilding(),
///         hands.OnMouse(b => b is { Pressed: true, ButtonIndex: MouseButton.Left } && pointer.CellAt(b.Position) is { } cell && Send(cell)),
///         hands.OnKey("mymod.recall", () => c.Submit(new Recall())));      // B is the build menu's key too: here it is this one's
/// });
/// ]]></code>
/// </summary>
[ModApi(Since = "0.5")]
public interface IMatchControls
{
    /// <summary>
    /// Nothing is offered for building in this match: no mark of a building place under the pointer, no build menu or flag box at a
    /// click, no menu at its key, an empty map of the building places. What a player may command is the simulation's and stays as it is
    /// (<c>PlayerTable.Locks</c> refuses it there). The base game offers again when the last handle is disposed.
    /// </summary>
    IDisposable WithoutBuilding();

    /// <summary>
    /// Asks <paramref name="handler"/> for every mouse button over the world before the base game's selection and build mode: true and the
    /// event is the handler's alone, false and it goes on. Not asked over a widget, while the screen is hidden or while the match waits for the
    /// other players. The handler registered last is asked first; one that throws is reported and taken out.
    /// </summary>
    IDisposable OnMouse(Func<InputEventMouseButton, bool> handler);

    /// <summary>
    /// Runs <paramref name="pressed"/> when the key of an input action is pressed (<see cref="InputActions.Declare"/>, so the player may
    /// change it on the keys tab), before the base game's keys: where both have one key it is the mod's in this match, and the base
    /// game's action does not run. Not while a text field has the key, the screen is hidden or the match waits for the other players.
    /// </summary>
    IDisposable OnKey(string action, Action pressed);
}

/// <summary>
/// <see cref="IMatchControls"/> over the build mode and a node for the keys.
/// </summary>
sealed class MatchControls(CurrentMatch match, BuildMode.BuildController build) : IMatchControls, IDisposable
{
    readonly List<Func<InputEventMouseButton, bool>> mouse = new();
    readonly List<(string Action, Action Pressed)> keys = new();

    /// <summary>
    /// The node that hears the keys, a child of the match's view.
    /// </summary>
    public required MatchKeys Keys { get; init; }

    public IDisposable WithoutBuilding()
    {
        build.Withheld++;
        return new Undo(() => build.Withheld--);
    }

    public IDisposable OnMouse(Func<InputEventMouseButton, bool> handler)
    {
        mouse.Add(handler);
        return new Undo(() => mouse.Remove(handler));
    }

    public IDisposable OnKey(string action, Action pressed)
    {
        var key = (action, pressed);
        keys.Add(key);
        return new Undo(() => keys.Remove(key));
    }

    /// <summary>
    /// A mouse button over the world, before the base game's: whether a handler took it.
    /// </summary>
    public bool Mouse(InputEventMouseButton e)
    {
        if (mouse.Count == 0 || match.Hanging || !match.HudShown) return false;
        for (int i = mouse.Count - 1; i >= 0 && i < mouse.Count; i--)
        {
            var handler = mouse[i];
            try
            {
                if (handler(e)) return true;
            }
            catch (Exception x)
            {
                GD.PushError($"core.game.controls: a mouse handler threw and is taken out: {x}");
                mouse.Remove(handler);
            }
        }
        return false;
    }

    /// <summary>
    /// A key event after the text fields and before the base game's keys: whether a mod's action took it.
    /// </summary>
    public bool Key(InputEvent e)
    {
        if (keys.Count == 0 || e is not InputEventKey { Pressed: true, Echo: false }) return false;
        for (int i = keys.Count - 1; i >= 0; i--)
        {
            var (action, pressed) = keys[i];
            if (!e.IsActionPressed(InputActions.Name(action)) || !match.TakesKey(action)) continue;
            try
            {
                pressed();
            }
            catch (Exception x)
            {
                GD.PushError($"core.game.controls: {action} threw and is taken out: {x}");
                keys.RemoveAll(k => k.Pressed == pressed);
            }
            return true;
        }
        return false;
    }

    public void Dispose()
    {
        mouse.Clear();
        keys.Clear();
        if (GodotObject.IsInstanceValid(Keys)) Keys.QueueFree();
    }
}

/// <summary>
/// The node of <see cref="IMatchControls.OnKey"/>: Godot hands a key to <c>_ShortcutInput</c> after the text fields and before every
/// <c>_UnhandledInput</c>, where the base game's keys are.
/// </summary>
sealed partial class MatchKeys : Node
{
    public MatchKeys()
    {
        Name = "ModKeys";
        ProcessMode = ProcessModeEnum.Always;
    }

    /// <summary>
    /// Whether an event was taken.
    /// </summary>
    public Func<InputEvent, bool>? Take { get; set; }

    public override void _ShortcutInput(InputEvent e)
    {
        if (Take?.Invoke(e) == true) GetViewport().SetInputAsHandled();
    }
}
