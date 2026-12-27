using Godot;

namespace Core.Game.Rendering.Lobby;

public sealed partial class LobbySetupGameDialog
{
    // the pixels between the room's chat and the dialog
    const float ChatGap = 4f;

    /// <summary>
    /// The right edge of what stands left of the dialog, the room's chat (<see cref="RoomChat.RightEdge"/>): on a screen too narrow for
    /// both the dialog moves right of its centre, as far as the screen goes. The original's dialog covers the chat there.
    /// </summary>
    public float KeepClearOf { get; set; }

    /// <summary>
    /// A dialog over the room is open (the map list, the password, the save picker): it has the keyboard.
    /// </summary>
    public bool DialogOpen => selectMapDialog is { Visible: true } || setPasswordDialog is { Visible: true } || savePicker is { Visible: true };

    /// <summary>
    /// How far right of the centre a dialog of <paramref name="width"/> stands on a screen of <paramref name="screen"/> so that it
    /// begins at <paramref name="clear"/> at the earliest, without leaving the screen.
    /// </summary>
    public static float ShiftFor(float screen, float width, float clear)
    {
        float centred = (screen - width) / 2f;
        return Math.Max(0f, Math.Min(clear - centred, centred));
    }

    public override void _Ready()
    {
        if (GetParentControl() is not { } parent) return;
        parent.Resized += Place;
        Place();
    }

    void Place()
    {
        if (!IsInstanceValid(this) || GetParentControl() is not { } parent) return;
        float half = Size.X / 2f, shift = KeepClearOf > 0f ? ShiftFor(parent.Size.X, Size.X, KeepClearOf + ChatGap) : 0f;
        OffsetLeft = shift - half;
        OffsetRight = shift + half;
    }
}
