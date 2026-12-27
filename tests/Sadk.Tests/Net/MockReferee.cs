using System.Net;
using System.Security.Cryptography;
using Sadk.Net.CommLayer;
using Sadk.Net.Lobby;
using Sadk.Net.TinCat;
using Sadk.Net.Transport;

namespace Sadk.Tests.Net;

/// <summary>
/// A referee on 127.0.0.1 that lets everyone in and writes down what it is told (<see cref="Told"/>); it answers a giving up only while
/// <see cref="Answers"/> is set. Its own logins and answers are pumped by <see cref="Until"/>, with the clients'.
/// </summary>
sealed class MockReferee : IDisposable
{
    static readonly NetMsgCodec Codec = new(NetMsgSchema.CreateBuiltinLobbySchema());
    static readonly byte[] SessionKey = RandomNumberGenerator.GetBytes(32);

    readonly TinCatPeer server = TinCatPeer.Listen(IPAddress.Loopback, 0);

    /// <summary>The referee messages after the login, in their order: the id and the fields.</summary>
    public readonly List<(ushort Id, byte[] Fields)> Told = new();

    /// <summary>Whether a giving up is answered, and for which game (0: the one it names).</summary>
    public bool Answers = true;
    public uint AnswerGame;

    /// <summary>
    /// A client logged in as <paramref name="avatar"/>.
    /// </summary>
    public TinCatRefereeClient Login(uint avatar)
    {
        var client = new TinCatRefereeClient();
        client.Connect("127.0.0.1", server.Port, avatar, "player", SessionKey, timeout: TimeSpan.FromSeconds(30));
        Until(() => client.State == RefereeClientState.Ready, client);
        return client;
    }

    /// <summary>
    /// Pumps the referee and the clients until <paramref name="done"/>, at most 40 s: a client's connection is made by the thread pool,
    /// which the tests beside this one may have taken for a while, and has 30 s of its own here.
    /// </summary>
    public void Until(Func<bool> done, params TinCatRefereeClient[] clients)
    {
        var deadline = DateTime.UtcNow.AddSeconds(40);
        while (!done() && DateTime.UtcNow < deadline)
        {
            Pump();
            foreach (var c in clients) c.Pump();
            Thread.Sleep(2);
        }
        Assert.True(done(), $"the referee's exchange did not end in time ({string.Join(", ", clients.Select(c => $"{c.State} {c.LastError}"))})");
    }

    /// <summary>
    /// Pumps for a while, for what must not come.
    /// </summary>
    public void Settle(int milliseconds = 150)
    {
        var end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < end) { Pump(); Thread.Sleep(5); }
    }

    public void Pump()
    {
        while (server.TryReceive(out var ev))
        {
            if (ev.Kind != TinCatEventKind.DataReceived || ev.ModuleId != TinCatConstants.ModuleCommLayer || ev.Body is null) continue;
            var (type, fields) = Codec.DecodePropertySet(ev.Body);
            uint ticket = fields.TryGetValue("ticket_id", out var t) && t is not null ? System.Convert.ToUInt32(t) : 0u;
            void Send(ushort id, Dictionary<string, object?> f) =>
                server.SendData(ev.From, TinCatConstants.ModuleCommLayer, id, Codec.EncodePropertySet(id, f));
            void SendReferee(ushort id, byte[] data) =>
                Send(74, new() { ["msg_type"] = LobbyMessageEnvelope.PackTypeWord(id, 3), ["data"] = data });
            switch (type)
            {
                case 188:
                    Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                    break;
                case 211:
                    Send(212, new() { ["nonce"] = RandomNumberGenerator.GetBytes(32), ["ticket_id"] = ticket });
                    break;
                case 213:
                    Send(153, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["id"] = fields["perm_id"], ["ticket_id"] = ticket });
                    SendReferee(TinCatRefereeClient.MsgLoginSuccess, new LobbyBitWriter().WriteUInt32(System.Convert.ToUInt32(fields["perm_id"])).ToArray());
                    break;
                case 74:
                    var (message, _, _) = LobbyMessageEnvelope.UnpackTypeWord(System.Convert.ToUInt32(fields["msg_type"]));
                    var data = (byte[])fields["data"]!;
                    Told.Add((message, data));
                    if (message == TinCatRefereeClient.MsgGiveUpGame && Answers)
                        SendReferee(TinCatRefereeClient.MsgGiveUpGameAck,
                            new LobbyBitWriter().WriteUInt32(AnswerGame != 0 ? AnswerGame : new LobbyBitReader(data).ReadUInt32()).WriteUInt32(0).ToArray());
                    break;
            }
        }
    }

    public void Dispose() => server.Dispose();
}
