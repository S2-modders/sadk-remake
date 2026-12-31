using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// Password prompt when joining a password-protected game (<c>lobby/ui/layout/lobbyGetPasswordDialog.xml</c>;
/// <c>docs/sim/match-setup-room.md</c> §3.2).
/// </summary>
public sealed partial class LobbyPasswordDialog : LobbyModal
{
    public const string LayoutFile = "lobby/ui/layout/lobbyGetPasswordDialog.xml";

    readonly UiEdit? passwordEdit;

    public LobbyPasswordDialog() { }

    public LobbyPasswordDialog(UiBuilder ui, XDocument? layout, int? bodySize = null)
    {
        passwordEdit = Build("LobbyPasswordDialog", ui, layout, bodySize)?.FindChild("PasswordEdit", true, false) as UiEdit;
    }

    public event Action<string>? Submitted;
    public event Action? Cancelled;

    public void Open()
    {
        if (passwordEdit is not null) passwordEdit.Text = "";
        Raise();
    }

    public override void Confirm()
    {
        if (!Visible) return;
        Visible = false;
        Submitted?.Invoke(passwordEdit?.Text ?? "");
    }

    public override void Cancel()
    {
        if (!Visible) return;
        Visible = false;
        Cancelled?.Invoke();
    }
}
