using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// Host room password editor built from <c>lobby/ui/layout/lobbySetPasswordDialog.xml</c>
/// (<c>docs/sim/match-setup-room.md</c> §3.4): OK sets the password, Clear removes it, Cancel leaves it unchanged.
/// </summary>
public sealed partial class LobbySetPasswordDialog : LobbyModal
{
    public const string LayoutFile = "lobby/ui/layout/lobbySetPasswordDialog.xml";

    readonly UiEdit? passwordEdit;

    public LobbySetPasswordDialog() { }

    public LobbySetPasswordDialog(UiBuilder ui, XDocument? layout, int? bodySize = null)
    {
        var dialog = Build("LobbySetPasswordDialog", ui, layout, bodySize);
        passwordEdit = dialog?.FindChild("PasswordEdit", true, false) as UiEdit;
        if (dialog?.FindChild("ClearButton", true, false) is UiButton clear) clear.Pressed += Clear;
    }

    /// <summary>Raised on OK (new text) or Clear (empty string).</summary>
    public event Action<string>? PasswordChanged;

    public void Open(string currentPassword)
    {
        if (passwordEdit is not null) passwordEdit.Text = currentPassword;
        Raise();
    }

    public override void Confirm()
    {
        if (!Visible) return;
        Visible = false;
        PasswordChanged?.Invoke(passwordEdit?.Text ?? "");
    }

    public void Clear()
    {
        if (!Visible) return;
        Visible = false;
        PasswordChanged?.Invoke("");
    }
}
