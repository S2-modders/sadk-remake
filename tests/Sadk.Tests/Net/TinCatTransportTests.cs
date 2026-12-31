using System.Net;
using Sadk.Net.TinCat;
using Sadk.Net.Transport;

namespace Sadk.Tests.Net;

/// <summary>
/// Live TCP tests for <see cref="TinCatPeer"/> (the lobby's and the referee's transport):
/// logon id allocation, data between a client and the server, loopback delivery.
/// </summary>
public sealed class TinCatTransportTests
{
    static List<TinCatEvent> DrainUntil(TinCatPeer peer, Func<List<TinCatEvent>, bool> done, int timeoutMs = 4000)
    {
        var list = new List<TinCatEvent>();
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline && !done(list))
        {
            while (peer.TryReceive(out var ev)) list.Add(ev);
            if (!done(list)) Thread.Sleep(5);
        }
        return list;
    }

    static TinCatEvent Data(TinCatPeer peer) =>
        DrainUntil(peer, l => l.Any(e => e.Kind == TinCatEventKind.DataReceived)).First(e => e.Kind == TinCatEventKind.DataReceived);

    [Fact]
    public void ClientsLogOnAndExchangeDataWithTheServerOnly()
    {
        using var host = TinCatPeer.Listen(IPAddress.Loopback, 0);
        using var c1 = TinCatPeer.Connect("127.0.0.1", host.Port, TimeSpan.FromSeconds(5), waitForLogon: true);
        using var c2 = TinCatPeer.Connect("127.0.0.1", host.Port, TimeSpan.FromSeconds(5), waitForLogon: true);

        Assert.Equal(TinCatConstants.ServerId, host.LocalId);
        Assert.Equal(1u, c1.LocalId);
        Assert.Equal(2u, c2.LocalId);
        Assert.Equal(2, DrainUntil(host, l => l.Count(e => e.Kind == TinCatEventKind.LoggedIn) == 2).Count);
        DrainUntil(c1, l => l.Any(e => e.Kind == TinCatEventKind.LoggedIn));
        DrainUntil(c2, l => l.Any(e => e.Kind == TinCatEventKind.LoggedIn));

        // the server to one client
        Assert.True(host.SendData(1u, TinCatConstants.ModuleCommLayer, 74, new byte[] { 1, 2, 3 }));
        var atClient = Data(c1);
        Assert.Equal((TinCatConstants.ServerId, 1u), (atClient.From, atClient.To));
        Assert.Equal(new byte[] { 1, 2, 3 }, atClient.Body);

        // a client to the server; a frame for another client is not passed on
        Assert.True(c1.SendData(2u, TinCatConstants.ModuleCommLayer, 74, new byte[] { 9 }));
        Assert.True(c1.SendData(TinCatConstants.ServerId, TinCatConstants.ModuleCommLayer, 74, new byte[] { 4, 5 }));
        var atHost = Data(host);
        Assert.Equal(1u, atHost.From);
        Assert.Equal(new byte[] { 4, 5 }, atHost.Body);
        Assert.False(host.TryReceive(out _));
        Assert.False(c2.TryReceive(out _));

        // local loopback (0xEFFFFF88) delivers without the socket
        Assert.True(c1.SendData(TinCatConstants.LocalId, TinCatConstants.ModuleCommLayer, 74, new byte[] { 42 }));
        Assert.True(c1.TryReceive(out var local));
        Assert.Equal(new byte[] { 42 }, local.Body);
    }
}
