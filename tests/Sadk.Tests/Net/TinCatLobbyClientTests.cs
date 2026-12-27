using System.Net;
using System.Security.Cryptography;
using Sadk.Net.CommLayer;
using Sadk.Net.Lobby;
using Sadk.Net.TinCat;
using Sadk.Net.Transport;
using Sadk.Session.Net;
using Xunit;

namespace Sadk.Tests.Net;

/// <summary>
/// Tests for <see cref="NetMsgSchema.CreateBuiltinLobbySchema"/>, <see cref="LobbyServerConfig"/>,
/// <see cref="LobbyGameInfo"/>, <see cref="TinCatLobbyClient"/> and <see cref="TinCatRefereeClient"/>
/// against an in-process mock TinCat lobby &amp; referee server.
/// </summary>
public sealed class TinCatLobbyClientTests
{
    [Fact]
    public void BuiltinLobbySchema_HasEveryTemplate_AndMatchesRealMsgDefsIfPresent()
    {
        var builtin = NetMsgSchema.CreateBuiltinLobbySchema();
        ushort[] expectedIds = { 42, 72, 73, 74, 75, 86, 153, 161, 162, 166, 168, 169, 170, 171, 177, 188, 189, 192, 201, 202, 203, 204, 207, 211, 212, 213, 221, 222 };
        Assert.Equal(expectedIds.Length, builtin.Count);
        foreach (ushort id in expectedIds)
            Assert.True(builtin.TryGet(id, out _), $"Missing NETMSG {id}");

        // Validate against original installation msgdefs.ini if available on the machine
        string? home = Environment.GetEnvironmentVariable("HOME");
        string? candidate = home is not null ? Path.Combine(home, "sadk_game", "bin", "msgdefs.ini") : null;
        if (candidate is not null && File.Exists(candidate))
        {
            var real = NetMsgSchema.LoadFile(candidate);
            foreach (ushort id in expectedIds)
            {
                var bDef = builtin.Get(id);
                var rDef = real.Get(id);
                Assert.Equal(rDef.BodyFields.Count, bDef.BodyFields.Count);
                for (int i = 0; i < rDef.BodyFields.Count; i++)
                {
                    Assert.Equal(rDef.BodyFields[i].Name, bDef.BodyFields[i].Name);
                    Assert.Equal(rDef.BodyFields[i].Type, bDef.BodyFields[i].Type);
                }
            }
        }
    }

    [Fact]
    public void LobbyServerConfig_ParsesIniSection()
    {
        const string ini = """
            [LobbyServer]
            Host = 127.0.0.1
            Port = 3456

            [LobbyClient]
            Host = ignored
            Port = 9999
            """;
        var cfg = LobbyServerConfig.Parse(ini);
        Assert.Equal("127.0.0.1", cfg.Host);
        Assert.Equal(3456, cfg.Port);
        Assert.Equal("127.0.0.1:3456", cfg.FormatEndpoint());
        Assert.Equal(7070, LobbyServerConfig.DefaultPort);

        Assert.True(LobbyServerConfig.TryParseEndpoint("127.0.0.1:7070", out var h1, out var p1));
        Assert.Equal(("127.0.0.1", 7070), (h1, p1));
        Assert.True(LobbyServerConfig.TryParseEndpoint("lobby.example", out var h2, out var p2));
        Assert.Equal(("lobby.example", 7070), (h2, p2));
        Assert.True(LobbyServerConfig.TryParseEndpoint("[::1]:7075", out var h3, out var p3));
        Assert.Equal(("::1", 7075), (h3, p3));
        Assert.True(LobbyServerConfig.TryParseEndpoint("\"lobby.example\":7070", out var h4, out var p4));
        Assert.Equal(("lobby.example", 7070), (h4, p4));
        Assert.Equal("127.0.0.1", LobbyServerConfig.Parse("[LobbyServer]\nHost = \"127.0.0.1\"\nPort = 7070\n").Host);
        Assert.False(LobbyServerConfig.TryParseEndpoint("127.0.0.1:99999", out _, out _));
        Assert.False(LobbyServerConfig.TryParseEndpoint("", out _, out _));
    }

    [Fact]
    public void LobbyGameInfo_DescriptionRoundTrip_AndAtolParsing()
    {
        string desc = LobbyGameInfo.BuildDescription(34688, startResources: 2, winCondition: 1, fogOfWar: 0, wager: 250, new[] { "Alice", "Bob" });
        Assert.Equal("34688|2|1|0|250|Alice|Bob", desc);

        var info = new LobbyGameInfo();
        Assert.True(info.TryParseDescription(desc));
        Assert.Equal(34688, info.BuildVersion);
        Assert.Equal(2, info.StartResources);
        Assert.Equal(1, info.WinCondition);
        Assert.Equal(0, info.FogOfWar);
        Assert.Equal(250, info.Wager);
        Assert.Equal(new[] { "Alice", "Bob" }, info.PlayerNames);

        // Fewer than 6 tokens returns false (S 0048d810)
        Assert.False(info.TryParseDescription("34688|2|1|0|250"));
    }

    /// <summary>
    /// A listed game of eight players with the longest names an account has, and what the room needs: whole after the lobby's
    /// messages, which the original cuts at 128 bytes.
    /// </summary>
    [Fact]
    public void AGameOfEightLongNamesIsListedWhole()
    {
        var names = Enumerable.Range(1, 8).Select(i => $"Player_with_name_{i:000}").ToArray();
        Assert.All(names, n => Assert.Equal(20, n.Length));
        var needs = string.Concat(Enumerable.Repeat("0123456789abcdef", 40));
        string text = LobbyGameInfo.BuildDescription(NetSession.RemakeProtocolVersion, 2, 1, 1, 0, names, needs);

        var codec = new NetMsgCodec(NetMsgSchema.CreateBuiltinLobbySchema());
        foreach (ushort id in new ushort[] { 168, 177, 170 })
        {
            var fields = codec.DecodeBody(id, codec.EncodeBody(id, new Dictionary<string, object?> { ["description"] = text }));
            var listed = new LobbyGameInfo();
            Assert.True(listed.TryParseDescription((string)fields["description"]!));
            Assert.Equal(names, listed.PlayerNames);
            Assert.Equal(needs, listed.Needs);
        }
    }

    [Fact]
    public void AuthPlaintext_Encode204And203_MatchesOriginalLayout()
    {
        Assert.Equal("ABCD1234EFGH5678", LobbyAuthCrypto.NormalizeCdKey("abcd-1234-efgh-5678"));
        var hash = LobbyAuthCrypto.HashCdKey("abcd-1234");
        Assert.Equal(64, hash.Length);

        var auth = LobbyAuthCrypto.EncodeAuthUserPlaintext("alice", "pw123", "abcd-1234");
        Assert.Equal(5, auth[0]); // len("alice")
        Assert.Equal(5, auth[6]); // len("pw123")
        Assert.Equal(64, auth[12]); // SHA-512 len
        Assert.Equal(1 + 5 + 1 + 5 + 1 + 64 + 128, auth.Length);

        var reg = LobbyAuthCrypto.EncodeCreateUserPlaintext("alice", "pw123", "abcd-1234");
        var decoded = LobbyAuthCrypto.DecodeLoginBlob(reg);
        Assert.Equal("alice", decoded.Username);
        Assert.Equal("pw123", System.Text.Encoding.ASCII.GetString(decoded.PasswordRaw));
        Assert.Equal("ABCD1234", decoded.CdKey);
    }

    /// <summary>
    /// The player is told why there is no login in his language: every reason names a text, core.game's own stand in both languages.
    /// </summary>
    [Fact]
    public void AServerThatDoesNotAnswerIsToldAsATextOfTheGame()
    {
        var closed = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        int port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        using var client = new TinCatLobbyClient();
        string? told = null;
        client.LoginFailed += _ => told = client.LastErrorKey;
        client.ConnectAndLogin("127.0.0.1", port, "player1", "x");
        for (var until = DateTime.UtcNow + TimeSpan.FromSeconds(15); told is null && DateTime.UtcNow < until; Thread.Sleep(5)) client.Pump();
        Assert.Equal(LobbyEndKeys.Unreachable, told);

        client.ConnectAndLogin("", 0, "player1", "x");
        Assert.Equal(LobbyEndKeys.NoServer, told);
        client.ConnectAndLogin("127.0.0.1", port, " ", "x");
        Assert.Equal(LobbyEndKeys.NoName, told);

        foreach (var language in new[] { "de", "en" })
        {
            var texts = File.ReadLines(Path.Combine(TestPaths.Repository, "src/Base/core.game/assets/game/language", language, "core.game.txt"))
                .Select(l => l.Split('\t')[0]).ToHashSet();
            foreach (var key in typeof(LobbyEndKeys).GetFields().Select(f => (string)f.GetRawConstantValue()!))
                if (key.StartsWith("!core.game.", StringComparison.Ordinal)) Assert.Contains(key, texts);
        }
    }

    /// <summary>
    /// The character an account without one asks for: the message and data of the original's creation (<c>86 AddCharacter</c>), asked
    /// for once; a lobby that refuses leaves the account logged in and playing as itself.
    /// </summary>
    [Theory]
    [InlineData((byte)0, 100_123u, true)]
    [InlineData((byte)3, 0u, false)]
    [InlineData((byte)0, 0u, false)]
    public void AnAccountWithoutACharacterAsksForOneOnce(byte error, uint id, bool made)
    {
        var (answers, asked, client) = LogIn("Joerg der Siebzehnte", error, id);
        using var _ = client;
        Assert.Equal([made], answers);
        Assert.Equal(made ? id : LoginPermId, client.AvatarId);
        var request = Assert.Single(asked, m => m.Type == 86).Fields;
        Assert.Equal(("Joerg der Siebze", LoginPermId), ((string)request["name"]!, System.Convert.ToUInt32(request["user_id"])));     // 16 bytes
        Assert.Equal(made ? ["Joerg der Siebze"] : [], client.Characters.Select(c => c.Name));
        // six sizes, then the creation block alone: variant 1 and ten values
        var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>((byte[])request["data"]!).ToArray();
        Assert.Equal([44u, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], words);
    }

    /// <summary>
    /// The community's lobby drops the connection when it has to list a character of an account whose name is not plain ASCII (the
    /// login's field takes umlauts), so such an account is neither asked about nor given one: it plays as itself.
    /// </summary>
    [Fact]
    public void AnAccountWithAnUmlautGetsNoCharacter()
    {
        var (answers, asked, client) = LogIn("Jörg", 0, 100_123u);
        using var _ = client;
        Assert.Empty(answers);
        Assert.DoesNotContain(asked, m => m.Type is 72 or 86);
        Assert.Equal(LoginPermId, client.AvatarId);
    }

    /// <summary>
    /// A character's name is the account's, cut to 16 bytes between two letters.
    /// </summary>
    [Theory]
    [InlineData("Jörg der Siebzehnte", "Jörg der Siebze")]
    [InlineData("fünfzehn Zeicheü", "fünfzehn Zeiche")]
    [InlineData("kurz", "kurz")]
    public void ACharactersNameFitsItsField(string account, string name) => Assert.Equal(name, TinCatLobbyClient.CharacterName(account));

    const uint LoginPermId = 42u;

    // logs an account in at a lobby that has no character for it and answers a new one with error and id: what the client told, every
    // message it sent, and the client, logged in
    static (List<bool> Answers, List<(int Type, Dictionary<string, object?> Fields)> Asked, TinCatLobbyClient Client) LogIn(string account, byte error, uint id)
    {
        var codec = new NetMsgCodec(NetMsgSchema.CreateBuiltinLobbySchema());
        using var lobby = TinCatPeer.Listen(IPAddress.Loopback, 0);
        var client = new TinCatLobbyClient();
        var asked = new List<(int Type, Dictionary<string, object?> Fields)>();
        var answers = new List<bool>();
        byte[]? shared = null;
        client.FirstCharacterAnswered += answers.Add;
        client.ConnectAndLogin("127.0.0.1", lobby.Port, account, "x");
        DateTime until = DateTime.UtcNow + TimeSpan.FromSeconds(10), quiet = DateTime.MaxValue;
        while (DateTime.UtcNow < until && DateTime.UtcNow < quiet)
        {
            Serve();
            client.Pump();
            // the room list's subscription follows the question about the characters
            if ((answers.Count > 0 || !asked.Any(m => m.Type == 72) && asked.Any(m => m.Type == 171)) && quiet == DateTime.MaxValue) quiet = DateTime.UtcNow.AddMilliseconds(200);   // time for a second request
            Thread.Sleep(2);
        }
        Assert.Equal(LobbyClientState.LoggedIn, client.State);
        return (answers, asked, client);

        void Serve()
        {
            while (lobby.TryReceive(out var ev))
            {
                if (ev.Kind != TinCatEventKind.DataReceived || ev.ModuleId != TinCatConstants.ModuleCommLayer || ev.Body is null) continue;
                var (type, fields) = codec.DecodePropertySet(ev.Body);
                asked.Add((type, fields));
                uint ticket = fields.TryGetValue("ticket_id", out var t) && t is not null ? System.Convert.ToUInt32(t) : 0u;
                switch (type)
                {
                    case 201:
                        (var reply, shared) = LobbyAuthCrypto.ProcessClientAuth((byte[])fields["key"]!);
                        Send(202, new() { ["cipher"] = reply, ["ticket_id"] = ticket });
                        break;
                    case 204:
                        Send(207, new() { ["perm_id"] = LoginPermId, ["cipher"] = LobbyAuthCrypto.EncryptWithRandomIv(shared!, new byte[32]), ["ticket_id"] = ticket });
                        break;
                    case 161:
                        Send(162, new() { ["kategory"] = 1, ["index"] = 1, ["value"] = 0, ["ticket_id"] = ticket });
                        goto default;
                    case 86:
                        Send(153, new() { ["errorcode"] = error, ["errormsg"] = null, ["id"] = id, ["ticket_id"] = ticket });
                        break;
                    default:
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                }

                void Send(ushort message, Dictionary<string, object?> f) =>
                    lobby.SendData(ev.From, TinCatConstants.ModuleCommLayer, message, codec.EncodePropertySet(message, f));
            }
        }
    }

    [Fact]
    public void LobbyClient_Login_ServerBrowser_CreateUpdateRemove_AndRefereeEndToEnd()
    {
        var schema = NetMsgSchema.CreateBuiltinLobbySchema();
        var codec = new NetMsgCodec(schema);

        using var mockLobby = TinCatPeer.Listen(IPAddress.Loopback, 0);
        using var mockReferee = TinCatPeer.Listen(IPAddress.Loopback, 0);

        byte[]? serverShared = null;
        byte[] serverSessionKey = RandomNumberGenerator.GetBytes(32);
        const uint permId = 42u;
        const uint refServerId = 77u;
        uint hostedSid = 500u;
        byte[]? refNonce = null;

        void PumpMockLobby()
        {
            while (mockLobby.TryReceive(out var ev))
            {
                if (ev.Kind != TinCatEventKind.DataReceived || ev.ModuleId != TinCatConstants.ModuleCommLayer || ev.Body is null) continue;
                var (msgType, fields) = codec.DecodePropertySet(ev.Body);
                uint ticket = fields.TryGetValue("ticket_id", out var t) && t is not null ? System.Convert.ToUInt32(t) : 0u;
                void Send(ushort id, Dictionary<string, object?> f) =>
                    mockLobby.SendData(ev.From, TinCatConstants.ModuleCommLayer, id, codec.EncodePropertySet(id, f));

                switch (msgType)
                {
                    case 188: // CheckVersion
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                    case 201: // StartAuthenticateSession
                        var (reply202, shared) = LobbyAuthCrypto.ProcessClientAuth((byte[])fields["key"]!);
                        serverShared = shared;
                        Send(202, new() { ["cipher"] = reply202, ["ticket_id"] = ticket });
                        break;
                    case 204: // AuthenticateUser
                        var blob = LobbyAuthCrypto.DecryptWithIv(serverShared!, (byte[])fields["cipher"]!);
                        var (user, pw, _) = LobbyAuthCrypto.DecodeLoginBlob(blob);
                        if (System.Text.Encoding.ASCII.GetString(pw) != "correct")
                        {
                            Send(42, new() { ["errorcode"] = (byte)1, ["errormsg"] = "Wrong password", ["ticket_id"] = ticket });
                            break;
                        }
                        Assert.Equal("player1", user);
                        var skCipher = LobbyAuthCrypto.EncryptWithRandomIv(serverShared!, serverSessionKey);
                        Send(207, new() { ["perm_id"] = permId, ["cipher"] = skCipher, ["ticket_id"] = ticket });
                        break;
                    case 161: // PropertyGet
                        Send(162, new() { ["kategory"] = 1, ["index"] = 1, ["value"] = 0, ["ticket_id"] = ticket });
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                    case 72: // RequestCharacters -> one 75 per character, in the order they were made, + Result
                        foreach (var (charId, charName) in new[] { (100_007u, "Anna"), (100_009u, "Berta") })
                            Send(75, new()
                            {
                                ["char_id"] = charId, ["name"] = charName, ["owner_id"] = permId, ["owner_name"] = "player", ["guild_id"] = 0u,
                                ["guild_name"] = null, ["guild_role"] = (byte)0, ["status"] = (byte)0, ["server_id"] = 0u, ["server_name"] = null,
                                ["data"] = new byte[] { 1, 2, 3 }, ["ticket_id"] = ticket,
                            });
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                    case 171: // RegObserverServerList (type 5) -> push existing game + Result
                        Send(170, new()
                        {
                            ["server_id"] = 101u, ["name"] = "Existing Game", ["owner_id"] = 9u,
                            ["description"] = "34688|2|1|0|0|HostOne", ["ip"] = "127.0.0.1", ["port"] = 5479u,
                            ["password_required"] = true, ["server_type"] = (byte)5, ["server_subtype"] = (byte)1,
                            ["version"] = "1.0", ["max_players"] = (ushort)4, ["cur_players"] = (ushort)1,
                            ["max_spectators"] = (ushort)1, ["cur_spectators"] = (ushort)0, ["ai_players"] = (ushort)1,
                            ["room_id"] = 0u, ["level"] = (byte)0, ["game_mode"] = (byte)1, ["hardcore"] = true,
                            ["map"] = "MP_4P_icicles", ["running"] = false, ["locked_config"] = false,
                            ["data"] = null, ["ticket_id"] = ticket,
                        });
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                    case 189: // AssignServer (4/4 referee)
                        Send(170, new()
                        {
                            ["server_id"] = refServerId, ["name"] = "Referee", ["owner_id"] = 0u,
                            ["description"] = "", ["ip"] = "127.0.0.1", ["port"] = (uint)mockReferee.Port,
                            ["password_required"] = false, ["server_type"] = (byte)4, ["server_subtype"] = (byte)4,
                            ["version"] = "1.0", ["max_players"] = (ushort)0, ["cur_players"] = (ushort)0,
                            ["max_spectators"] = (ushort)0, ["cur_spectators"] = (ushort)0, ["ai_players"] = (ushort)0,
                            ["room_id"] = 0u, ["level"] = (byte)0, ["game_mode"] = (byte)0, ["hardcore"] = false,
                            ["map"] = "", ["running"] = false, ["locked_config"] = false,
                            ["data"] = null, ["ticket_id"] = ticket,
                        });
                        break;
                    case 168: // AddGameServer
                        Send(153, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["id"] = hostedSid, ["ticket_id"] = ticket });
                        Send(170, new()
                        {
                            ["server_id"] = hostedSid, ["name"] = fields["name"], ["owner_id"] = permId,
                            ["description"] = fields["description"], ["ip"] = "127.0.0.1", ["port"] = fields["port"],
                            ["password_required"] = false, ["server_type"] = (byte)5, ["server_subtype"] = (byte)1,
                            ["version"] = "1.0", ["max_players"] = fields["max_players"], ["cur_players"] = (ushort)1,
                            ["max_spectators"] = fields["max_spectators"], ["cur_spectators"] = (ushort)0,
                            ["ai_players"] = fields["ai_players"], ["room_id"] = 0u, ["level"] = (byte)0,
                            ["game_mode"] = fields["game_mode"], ["hardcore"] = fields["hardcore"],
                            ["map"] = fields["map"], ["running"] = false, ["locked_config"] = false,
                            ["data"] = null, ["ticket_id"] = 0u,
                        });
                        break;
                    case 177: // ChangeGameServer
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                    case 169: // RemoveServer
                        uint remId = System.Convert.ToUInt32(fields["server_id"]);
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        Send(169, new() { ["server_id"] = remId, ["running"] = false, ["ticket_id"] = 0u });
                        break;
                    case 221: // RequestConnectionData
                        Send(222, new()
                        {
                            ["perm_id"] = permId, ["server_id"] = fields["server_id"],
                            ["ip"] = "127.0.0.1", ["port"] = (uint)mockReferee.Port,
                            ["nonce"] = new byte[16], ["errorcode"] = (byte)0, ["errormsg"] = null,
                            ["ticket_id"] = ticket,
                        });
                        break;
                }
            }
        }

        void PumpMockReferee()
        {
            while (mockReferee.TryReceive(out var ev))
            {
                if (ev.Kind != TinCatEventKind.DataReceived || ev.ModuleId != TinCatConstants.ModuleCommLayer || ev.Body is null) continue;
                var (msgType, fields) = codec.DecodePropertySet(ev.Body);
                uint ticket = fields.TryGetValue("ticket_id", out var t) && t is not null ? System.Convert.ToUInt32(t) : 0u;
                void Send(ushort id, Dictionary<string, object?> f) =>
                    mockReferee.SendData(ev.From, TinCatConstants.ModuleCommLayer, id, codec.EncodePropertySet(id, f));
                void SendRef(ushort refMsg, byte[] data) =>
                    Send(74, new() { ["msg_type"] = LobbyMessageEnvelope.PackTypeWord(refMsg, 3), ["data"] = data });

                switch (msgType)
                {
                    case 188:
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                    case 211:
                        refNonce = RandomNumberGenerator.GetBytes(32);
                        Send(212, new() { ["nonce"] = refNonce, ["ticket_id"] = ticket });
                        break;
                    case 213:
                        var plain = LobbyAuthCrypto.DecryptWithIv(serverSessionKey, (byte[])fields["cipher"]!);
                        var parsed = LobbyAuthCrypto.ParseTokenPlaintext(plain);
                        Assert.Equal(permId, parsed.PermId);
                        Assert.Equal(refNonce, parsed.Nonce);
                        Send(153, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["id"] = permId, ["ticket_id"] = ticket });
                        // Push LoginSuccess (0xDCA) with matching PermID
                        var ok = new LobbyBitWriter();
                        ok.WriteUInt32(permId);
                        SendRef(TinCatRefereeClient.MsgLoginSuccess, ok.ToArray());
                        break;
                    case 74:
                        uint tw = System.Convert.ToUInt32(fields["msg_type"]);
                        var (refId, cat, _) = LobbyMessageEnvelope.UnpackTypeWord(tw);
                        Assert.Equal(3, cat);
                        var r = new LobbyBitReader((byte[])fields["data"]!);
                        uint gid = r.ReadUInt32();
                        if (refId == TinCatRefereeClient.MsgRegisterGame)
                        {
                            _ = r.ReadBytes(16); // MapGUID
                            Assert.Equal("MP_4P_icicles", r.ReadString());
                            Assert.Equal("120", r.ReadString());
                            Assert.False(r.ReadBool());
                            Assert.Equal(0u, r.ReadUInt32());
                            Assert.Equal(1, r.ReadByte());
                            Assert.Equal(permId, r.ReadUInt32());

                            var ack = new LobbyBitWriter();
                            ack.WriteUInt32(gid).WriteUInt32(0);
                            SendRef(TinCatRefereeClient.MsgRegisterGameAck, ack.ToArray());

                            var res = new LobbyBitWriter();
                            res.WriteUInt32(gid).WriteUInt32(0).WriteUInt32(0xCAFEBABEu);
                            SendRef(TinCatRefereeClient.MsgRegisterGameResult, res.ToArray());
                        }
                        else if (refId == TinCatRefereeClient.MsgGiveUpGame)
                        {
                            var ack = new LobbyBitWriter();
                            ack.WriteUInt32(gid).WriteUInt32(0);
                            SendRef(TinCatRefereeClient.MsgGiveUpGameAck, ack.ToArray());
                        }
                        break;
                }
            }
        }

        // 1. Wrong password is rejected cleanly
        using (var badClient = new TinCatLobbyClient(schema))
        {
            string? failedMsg = null;
            badClient.LoginFailed += m => failedMsg = m;
            badClient.ConnectAndLogin("127.0.0.1", mockLobby.Port, "player1", "wrong");
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (failedMsg is null && DateTime.UtcNow < deadline) { PumpMockLobby(); badClient.Pump(); Thread.Sleep(5); }
            Assert.NotNull(failedMsg);
            Assert.Equal(LobbyClientState.Failed, badClient.State);
            Assert.Equal(LobbyEndKeys.Login, badClient.LastErrorKey);
        }

        // 2. Successful login skips character/village, receives server browser list + referee id
        using var client = new TinCatLobbyClient(schema);
        bool loggedIn = false;
        uint createdId = 0;
        LobbyConnectionData? connData = null;
        client.LoggedIn += () => loggedIn = true;
        client.GameCreated += id => createdId = id;
        client.ConnectionDataReceived += cd => connData = cd;

        client.ConnectAndLogin("127.0.0.1", mockLobby.Port, "player1", "correct", "ABCD-1234-EFGH-5678");
        var d1 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while ((!loggedIn || client.Games.Count == 0 || client.RefereeServerId == 0) && DateTime.UtcNow < d1)
        {
            PumpMockLobby();
            client.Pump();
            Thread.Sleep(5);
        }

        Assert.True(loggedIn);
        Assert.Equal(permId, client.PermId);
        // the match is played as the account's first character
        Assert.Equal(("Anna", 100_007u), (client.Characters[0].Name, client.AvatarId));
        Assert.Equal(serverSessionKey, client.SessionKey);
        Assert.Equal(refServerId, client.RefereeServerId);
        Assert.Single(client.Games);
        Assert.Equal("Existing Game", client.Games[0].Name);
        Assert.Equal(2, client.Games[0].Occupied); // max_spectators(1) + ai_players(1)
        Assert.True(client.Games[0].PasswordRequired);
        Assert.True(client.Games[0].Hardcore);
        Assert.Equal(new[] { "HostOne" }, client.Games[0].PlayerNames);

        // 3. Create, update and remove a hosted game
        Assert.True(client.CreateGameServer("player1 Game", "34688|2|1|0|0|player1", "MP_4P_icicles", 5479, 4));
        var d2 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while ((createdId == 0 || client.Games.Count < 2) && DateTime.UtcNow < d2) { PumpMockLobby(); client.Pump(); Thread.Sleep(5); }
        Assert.Equal(hostedSid, createdId);
        Assert.Equal(hostedSid, client.HostedGameId);
        Assert.Equal(2, client.Games.Count);

        Assert.True(client.UpdateGameServer("player1 Game", "34688|2|1|0|0|player1", "MP_4P_icicles", 4, 1, 1, 1, false, false));
        Assert.True(client.RemoveGameServer());
        var d3 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while ((client.HostedGameId != TinCatLobbyClient.NoHostedGameId || client.Games.Count != 1) && DateTime.UtcNow < d3)
        {
            PumpMockLobby();
            client.Pump();
            Thread.Sleep(5);
        }
        Assert.Equal(TinCatLobbyClient.NoHostedGameId, client.HostedGameId);
        Assert.Single(client.Games);

        // 4. RequestConnectionData for referee -> connect TinCatRefereeClient -> RegisterGame -> GameSeed
        Assert.True(client.RequestConnectionData(client.RefereeServerId));
        var d4 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (connData is null && DateTime.UtcNow < d4) { PumpMockLobby(); client.Pump(); Thread.Sleep(5); }
        Assert.NotNull(connData);
        Assert.Equal((uint)mockReferee.Port, connData!.Port);

        using var referee = new TinCatRefereeClient(schema);
        bool refReady = false;
        uint gotSeed = 0;
        bool gaveUp = false;
        referee.LoginSucceeded += () => refReady = true;
        referee.RegisterGameSucceeded += (_, seed) => gotSeed = seed;
        referee.GiveUpAcknowledged += (_, res) => gaveUp = res == 0;

        referee.Connect(connData.Ip, (int)connData.Port, client.PermId, client.Username, client.SessionKey!, client.CdKey);
        var d5 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!refReady && DateTime.UtcNow < d5) { PumpMockReferee(); referee.Pump(); Thread.Sleep(5); }
        Assert.True(refReady);

        var guid = new byte[16];
        var avatars = new uint[] { permId, 0, 0, 0, 0, 0 };
        Assert.True(referee.RegisterGame(hostedSid, guid, "MP_4P_icicles", "120", rankedGame: false, wager: 0, aiCount: 1, avatars));
        var d6 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (gotSeed == 0 && DateTime.UtcNow < d6) { PumpMockReferee(); referee.Pump(); Thread.Sleep(5); }
        Assert.Equal(0xCAFEBABEu, gotSeed);

        Assert.True(referee.SendGiveUpGame(hostedSid, guid));
        var d7 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!gaveUp && DateTime.UtcNow < d7) { PumpMockReferee(); referee.Pump(); Thread.Sleep(5); }
        Assert.True(gaveUp);
    }
}
