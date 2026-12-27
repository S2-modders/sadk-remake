using System.Xml.Linq;
using Core.Game.Rendering.Hud;
using Godot;
using Sadk.Engine.Text;
using Sadk.Session;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// What a line typed in a room's chat is (<c>LobbyChat_ParseSlashCommand</c> S 004354d0).
/// </summary>
public enum RoomChatInput : byte
{
    /// <summary>Nothing but spaces: not sent.</summary>
    Blank,
    /// <summary>A line for everyone in the room, an emote's word (<c>/wave</c>) among them: it goes out as typed.</summary>
    Line,
    /// <summary><c>/help</c>, <c>/hilfe</c>: the help, in the player's own log only.</summary>
    Help,
    /// <summary>A line meant for one player or for the lobby's server (<c>/w</c>, <c>/whisper</c>, <c>/tell</c>, <c>/r</c>, <c>/ac</c>).</summary>
    NotForTheRoom,
}

/// <summary>
/// The room's chat without Godot: what the lobby's world screen (<c>LobbyMenu::WorldScreen</c>) writes into its chat while a room is
/// open, and what it does with a typed line.
/// </summary>
public static class RoomChatRules
{
    /// <summary>
    /// The room's channel (<c>WorldScreen::OnShow</c> S 004389d0: channel 4, <see cref="ChannelKey"/>; <c>Update</c> S 00435980 enables it
    /// while the session is in the state 2, a room). The screen's other channels, the village's (1), its zone's (2) and a small game's
    /// (3), belong to the lobby's village, which the remake does not have.
    /// </summary>
    public const int Channel = 4;

    /// <summary>
    /// The channel's name on its tab.
    /// </summary>
    public const string ChannelKey = "!CHATCHANNEL_SETTLERS";

    /// <summary>
    /// The remake's line of what the chat takes, in place of <c>!LOBBY_CHAT_HELP</c>, which explains the private messages.
    /// </summary>
    public const string HelpKey = "!core.game.room.chat.help";

    /// <summary>
    /// The colour of the notices and the help (S 0087af34).
    /// </summary>
    public static readonly Color System = new(1f, 0.902f, 0f, 1f);

    /// <summary>
    /// The colour of a player's line (S 0087af74).
    /// </summary>
    public static readonly Color Player = Colors.White;

    // the trim set of the lobby's chat (S 0087acf4, filled by S 007bf300)
    const string TrimChars = " \n\r\v\t";

    static readonly HashSet<string> HelpWords = new(StringComparer.Ordinal) { "help", "hilfe" };
    // the words of the original's table for one player and for the lobby's server (S 0087a088, filled by S 007be820), and the reply its
    // help names, which its table lacks: it sends "/r text" to everyone
    static readonly HashSet<string> PrivateWords = new(StringComparer.Ordinal) { "w", "whisper", "tell", "r", "ac" };

    /// <summary>
    /// A received line (<c>WorldScreen::OnChannelChatReceived</c> S 00433480): <c>[name] </c>, the translation of <c>!LOBBY_CHAT_FROM</c>
    /// (<paramref name="says"/>), <c> : </c> and the text.
    /// </summary>
    public static string Line(string name, string says, string text) => $"[{name}] {says} : {text}";

    /// <summary>
    /// What the session's message sink writes into the chat (<c>WorldScreen</c> as <c>NComm::IMessageCallbacks</c>, slots 0 and 1,
    /// <c>MessageCallbacks_AddChatText</c> S 00431ba0): a join, a leave, a checksum's notice. Null for a notice that is no line: the
    /// kick is a box (slot 2, <c>ChatSink_ShowError</c> S 004330c0), and the remake's own notices stand in the room's status line.
    /// </summary>
    public static string? NoticeLine(in SessionNotice notice) =>
        notice.Message is { Channel: not SessionMessageChannel.Kick } m ? Compose(m) : null;

    /// <summary>
    /// A sink's text in the player's language, as the original's stringstream composes it before the call.
    /// </summary>
    public static string Compose(SessionMessage m) =>
        string.Format(global::System.Globalization.CultureInfo.CurrentCulture, m.Format,
            m.Args.Select(a => m.TranslateArgs ? Locale.Fetch(a) : a).Prepend(Locale.Fetch(m.Key)).ToArray<object>());

    /// <summary>
    /// What a typed line is (<c>WorldScreen::SendChatInput</c> S 00436860 over <c>LobbyChat_ParseSlashCommand</c> S 004354d0: the word
    /// after a leading <c>/</c>, exact and case-sensitive). An emote's word is no case of its own: the original sends the line as typed.
    /// <para>
    /// [TODO] S 0047ede0, S 00436860: a private message and a command to the lobby's server travel over the lobby's chat and village
    /// connections, which the remake does not speak. Such a line is never sent to the room instead: the original sends
    /// <c>/w name</c> without a text, and every line whose command it does not know, to everyone.
    /// </para>
    /// </summary>
    public static RoomChatInput Read(string text)
    {
        var s = ChatRules.Trim(text, TrimChars);
        if (s.Length == 0) return RoomChatInput.Blank;
        if (s[0] != '/') return RoomChatInput.Line;
        int end = 1;
        while (end < s.Length && !char.IsWhiteSpace(s[end])) end++;
        var word = s[1..end];
        return HelpWords.Contains(word) ? RoomChatInput.Help : PrivateWords.Contains(word) ? RoomChatInput.NotForTheRoom : RoomChatInput.Line;
    }
}

/// <summary>
/// The chat of an open room, for the local network's rooms and the lobby's, the host and the players who joined: the <c>Chat</c> of the
/// lobby's world screen (<c>lobbyWorldScreen.xml</c> over the template <c>LobbyChat</c>, top left), whose frame, log and field are those of
/// the match's chat (<see cref="ChatPanel"/>, the same <c>nUi::ChatSystem</c>). It shows while its room is open and does not fade.
/// <list type="bullet">
/// <item><description>Lines: what the players write (<c>NComm_Manager::SendChatToAll</c> S 00410410, <c>OnChatToAll</c> S 0040e400;
/// <see cref="NetSession.SendChat"/>) white, and the session's notices yellow (<see cref="RoomChatRules.NoticeLine"/>). A line to a team
/// (0x30007) writes nothing in a room (the world screen's listener is empty, S 004389d0).</description></item>
/// <item><description>Keys (<c>WorldScreen::HandleButtonClicks</c> S 00437760): Enter opens the field empty, <c>/</c> opens it with a slash;
/// Enter in the field sends the line and closes it, Esc empties and closes it (<see cref="Sadk.Presentation.Ui.UiEdit"/>).</description></item>
/// <item><description><c>EmoteButton</c> is hidden: its lines go to the village's channels only, on the room's channel a choice sends
/// nothing (S 00437760).</description></item>
/// </list>
/// [TODO] S 004ae670: a click on a player's line (the friend and whisper menu of the lobby's users).
/// </summary>
public sealed partial class RoomChat : Control
{
    /// <summary>
    /// The layout with the chat's element.
    /// </summary>
    public const string LayoutFile = "lobby/ui/layout/lobbyWorldScreen.xml";

    readonly Func<bool> keysTaken = () => false;
    NetSession? session;
    NetChat? chat;

    public RoomChat() { }

    /// <param name="ui">the overlay's builder</param>
    /// <param name="layout"><see cref="LayoutFile"/>; without it the room has no chat</param>
    /// <param name="keysTaken">a dialog over the room has the keyboard</param>
    public RoomChat(UiBuilder ui, XDocument? layout, Func<bool> keysTaken)
    {
        this.keysTaken = keysTaken;
        Name = "RoomChat";
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        if (layout?.Root is not { } root || ui.Templates.Element(root).Child("Chat") is not { Exists: true } element) return;
        Panel = (ChatPanel)ui.Build(element, this, ui.Screen, ChatPanel.Kind);
        Panel.AddChannel(RoomChatRules.Channel, Locale.Fetch(RoomChatRules.ChannelKey));
        if (Panel.Input?.FindChild("EmoteButton", true, false) is Control emotes) emotes.Visible = false;
    }

    /// <summary>
    /// The panel, null when the layout is missing.
    /// </summary>
    public ChatPanel? Panel { get; }

    /// <summary>
    /// The right edge of the chat, which the room's dialog keeps clear of; 0 without a chat.
    /// </summary>
    public float RightEdge => Panel is { } p ? p.Position.X + p.Size.X : 0f;

    /// <summary>
    /// The chat of <paramref name="room"/>, empty but for the help; null closes it with its room.
    /// </summary>
    public void Bind(NetSession? room)
    {
        if (chat is not null) chat.Received -= OnReceived;
        chat?.Dispose();
        chat = null;
        session = room;
        CloseField();
        Visible = room is not null;
        if (room is null || Panel is null) return;
        chat = new NetChat(room);
        chat.Received += OnReceived;
        Panel.Clear();
        Write(Locale.Fetch(RoomChatRules.HelpKey));
    }

    /// <summary>
    /// Writes the notice as a line when it is one (<see cref="RoomChatRules.NoticeLine"/>); false for a notice of the room's status line.
    /// </summary>
    public bool Take(in SessionNotice notice)
    {
        if (Panel is null || RoomChatRules.NoticeLine(notice) is not { } line) return false;
        Write(line);
        return true;
    }

    /// <summary>
    /// A typed line (<c>SendChatInput</c> S 00436860).
    /// </summary>
    public void Submit(string text)
    {
        switch (RoomChatRules.Read(text))
        {
            case RoomChatInput.Line: chat?.Send(ChatScope.All, text); break;
            case RoomChatInput.Help or RoomChatInput.NotForTheRoom: Write(Locale.Fetch(RoomChatRules.HelpKey)); break;
        }
    }

    void Write(string line) => Panel?.AddText(ChatRules.AllChannels, 0, line, RoomChatRules.System);

    void OnReceived(ChatMessage m)
    {
        if (m.Scope != ChatScope.All) return;
        Panel?.AddText(RoomChatRules.Channel, m.Sender, RoomChatRules.Line(m.SenderName, Locale.Fetch("!LOBBY_CHAT_FROM"), m.Text), RoomChatRules.Player);
    }

    void OpenField(string start)
    {
        // SetInputText(text, true) S 004abf20: the caret behind it, the field focused
        Panel!.Input!.SetText(start);
        Panel.Input.CaretToEnd();
        Panel.Input.GrabFocus();
    }

    // ClearInput(true): emptied, the focus released
    void CloseField()
    {
        if (Panel?.Input is not { } field) return;
        field.SetText("");
        if (field.IsInsideTree() && field.HasFocus()) field.ReleaseFocus();
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        // the room's channel is there once the player is in the room (S 00435980: the session's state 2)
        if (e is not InputEventKey { Pressed: true, Echo: false } key || Panel?.Input is not { } field
            || session is not { State: NetSessionState.SessionStarted } || keysTaken()) return;
        // a field of the room's dialog keeps its keys
        if (GetViewport().GuiGetFocusOwner() is Sadk.Presentation.Ui.UiEdit other && other != field) return;
        bool enter = key.Keycode is Key.Enter or Key.KpEnter;
        if (field.HasFocus())
        {
            if (!enter) return;
            var text = field.Text;
            CloseField();
            Submit(text);
        }
        else if (enter) OpenField("");
        else if (key.Unicode == '/') OpenField("/");
        else return;
        GetViewport().SetInputAsHandled();
    }

    public override void _ExitTree()
    {
        if (chat is not null) chat.Received -= OnReceived;
        chat?.Dispose();
        chat = null;
        session = null;
    }
}
