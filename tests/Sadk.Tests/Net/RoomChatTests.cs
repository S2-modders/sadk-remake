using System.Net;
using System.Xml.Linq;
using Core.Game.Rendering.Lobby;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Net;

/// <summary>
/// The open room's chat without a scene tree (<see cref="RoomChat"/>, <c>LobbyMenu::WorldScreen</c>): what a typed line is
/// (S 00436860, S 004354d0), a received line's form (S 00433480), which of the session's notices are lines (S 00431ba0) and which a box
/// (S 004330c0), the layout, and a room of a host and two players in which each reads the others.
/// </summary>
public sealed class RoomChatTests
{
    [Theory]
    [InlineData("", RoomChatInput.Blank)]
    [InlineData(" \t ", RoomChatInput.Blank)]
    [InlineData("hello", RoomChatInput.Line)]
    [InlineData("  hello  ", RoomChatInput.Line)]
    [InlineData("half/half", RoomChatInput.Line)]
    [InlineData("/wave to all", RoomChatInput.Line)]
    [InlineData("/", RoomChatInput.Line)]
    [InlineData("/Help", RoomChatInput.Line)]
    // no words of the original's (S 007be820): the room reads them as typed
    [InlineData("/s hello", RoomChatInput.Line)]
    [InlineData("/say hello", RoomChatInput.Line)]
    [InlineData("/all hello", RoomChatInput.Line)]
    [InlineData("/help", RoomChatInput.Help)]
    [InlineData(" /hilfe ", RoomChatInput.Help)]
    // a private line never goes to the room, with or without its text
    [InlineData("/w Anna meet me at the ford", RoomChatInput.NotForTheRoom)]
    [InlineData("/whisper Anna hello", RoomChatInput.NotForTheRoom)]
    [InlineData("/tell Anna", RoomChatInput.NotForTheRoom)]
    [InlineData("/r hello", RoomChatInput.NotForTheRoom)]
    [InlineData("/ac list", RoomChatInput.NotForTheRoom)]
    public void ATypedLineIsReadAsTheWorldScreenReadsIt(string text, RoomChatInput what) => Assert.Equal(what, RoomChatRules.Read(text));

    [Fact]
    public void AReceivedLineNamesItsWriter() => Assert.Equal("[Anna] sagt : hallo", RoomChatRules.Line("Anna", "sagt", "hallo"));

    [Fact]
    public void JoinsAndLeavesAreLinesAKickAndTheRemakesNoticesAreNot()
    {
        SessionNotice Of(SessionNoticeKind kind, SessionMessage? m) => new(kind, "text") { Message = m };
        var joined = RoomChatRules.NoticeLine(Of(SessionNoticeKind.Joined, SessionMessage.PlayerNotice("Anna", SessionMessage.PlayerJoinedKey)));
        Assert.StartsWith("Anna ", joined);
        Assert.StartsWith("Anna ", RoomChatRules.NoticeLine(Of(SessionNoticeKind.Left, SessionMessage.PlayerNotice("Anna", SessionMessage.PlayerLeftKey))));
        Assert.EndsWith("(goods)", RoomChatRules.NoticeLine(Of(SessionNoticeKind.Desync, SessionMessage.SyncStatus("!DESYNC DETECTED", "goods"))));
        Assert.Null(RoomChatRules.NoticeLine(Of(SessionNoticeKind.Kicked, SessionMessage.Kicked("!PASSWORD_MISMATCH"))));
        Assert.Null(RoomChatRules.NoticeLine(Of(SessionNoticeKind.ConnectionLost, null)));
    }

    [Fact]
    public void TheRoomsDialogKeepsClearOfTheChatWhereTheScreenIsNarrow()
    {
        // 1600 wide: centred. 1024: moved right to begin behind the chat. Narrower than both together: as far as the screen goes
        Assert.Equal(0f, LobbySetupGameDialog.ShiftFor(1600, 588, 328));
        Assert.Equal(110f, LobbySetupGameDialog.ShiftFor(1024, 588, 328));
        Assert.Equal(106f, LobbySetupGameDialog.ShiftFor(800, 588, 328));
        Assert.Equal(0f, LobbySetupGameDialog.ShiftFor(500, 588, 328));
    }

    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    [Fact]
    public void TheLayoutIsTheWorldScreensChatOverLobbyChat()
    {
        if (Converted(RoomChat.LayoutFile) is not { } doc) return;
        var chat = new UiTemplates(Converted(UiLayout.TemplatesFile)).Element(doc.Root!).Child("Chat");
        Assert.True(chat.Exists);
        var screen = new Vector2(1024, 768);
        Assert.Equal(new Rect2(4, 0, 320, 384), chat.Rect(screen, screen));
        Assert.Equal("top", chat.DeploymentAttr("aligny"));
        Assert.Equal(112f, chat.Float("MinHeight", 0));
        var output = chat.Child("ChatOutput");
        Assert.Equal((34, 17, 270), (output.Int("x", 0), output.Int("y", 0), output.Int("width", 0)));
        Assert.Equal("255", chat.Child("ChatInput").Attr("maxLength"));
        Assert.True(chat.Child("ChatInput").Child("EmoteButton").Exists);
    }

    [Fact]
    public void EveryoneInTheRoomReadsALineAndTheJoins()
    {
        using var hostLink = UdpLink.Listen(IPAddress.Loopback, 0);
        using var host = NetSession.HostRoom(hostLink, new CommandRegistry(), new NetSessionOptions { Name = "Host", Guid = NetGuid.New() },
            "MP_4P_icicles", NetGuid.New(), maxPlayers: 4);
        var sessions = new List<NetSession> { host };
        var read = new Dictionary<NetSession, List<ChatMessage>>();
        var lines = new Dictionary<NetSession, List<string>>();
        void Listen(NetSession s)
        {
            read[s] = new();
            lines[s] = new();
            s.ChatReceived += read[s].Add;
        }
        void Pump()
        {
            foreach (var s in sessions)
            {
                s.Pump();
                while (s.TryTakeNotice(out var n))
                    if (RoomChatRules.NoticeLine(n) is { } line) lines[s].Add(line);
            }
        }
        Listen(host);
        NetSession Join(string name)
        {
            var s = NetSession.Join(UdpLink.Connect(new IPEndPoint(IPAddress.Loopback, hostLink.Port)), new CommandRegistry(),
                new NetSessionOptions { Name = name, Guid = NetGuid.New() });
            sessions.Add(s);
            Listen(s);
            // a line typed before the player is in the room goes nowhere
            s.SendChat(ChatScope.All, "too early");
            Until(() => s.State == NetSessionState.SessionStarted && s.LocalSlot > 0, Pump);
            return s;
        }
        var anna = Join("Anna");
        var ben = Join("Ben");
        try
        {
            anna.SendChat(ChatScope.All, "hello");
            host.SendChat(ChatScope.All, "welcome");
            Until(() => read.Values.All(l => l.Count == 2), Pump);
            foreach (var l in read.Values)
            {
                Assert.Contains(l, m => m is { SenderName: "Anna", Text: "hello", Scope: ChatScope.All });
                Assert.Contains(l, m => m is { SenderName: "Host", Text: "welcome" });
            }
            Until(() => lines[anna].Any(l => l.StartsWith("Ben ", StringComparison.Ordinal)), Pump);
            Assert.Contains(lines[host], l => l.StartsWith("Anna ", StringComparison.Ordinal));

            // the host's kick: its reason for the player's box, a leave for the others' chat
            string? box = null;
            Assert.True(host.Kick(ben.LocalSlot, "!KICK_BY_HOST"));
            Until(() =>
            {
                while (ben.TryTakeNotice(out var n))
                    if (n.Message is { Channel: SessionMessageChannel.Kick } m) box = RoomChatRules.Compose(m);
                return box is not null;
            }, () => { host.Pump(); anna.Pump(); ben.Pump(); });
            Assert.EndsWith("KICK_BY_HOST", box);
        }
        finally
        {
            anna.Dispose();
            ben.Dispose();
        }
    }

    static void Until(Func<bool> condition, Action pump)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            pump();
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("the room did not get there");
            Thread.Sleep(5);
        }
    }
}
