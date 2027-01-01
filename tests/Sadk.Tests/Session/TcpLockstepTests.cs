using System.Net;
using Core.Game;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using SimTestTypes;
using static Sadk.Tests.Session.NetKit;

namespace Sadk.Tests.Session;

/// <summary>
/// Lockstep sessions over <see cref="TcpLink"/> on <c>127.0.0.1</c>: socket framing, ping-driven net-tick-length
/// adaptation, refusal gates, abrupt peer disconnect, induced desync detection, bidirectional gameplay commands on
/// shipped maps, and multi-thousand-tick runs with computer players.
/// </summary>
public sealed class TcpLockstepTests
{
    static readonly SimulationCatalog TestCatalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);

    static (MatchPeer Host, MatchPeer Client) StartTcpTestMatch(NetSessionOptions hostOptions, NetSessionOptions clientOptions)
    {
        var (host, client) = TcpRoom(TestCatalog, Humans(2), hostOptions, clientOptions);
        StartMatch([host, client], p => Open(p, TestCatalog));
        return (host, client);
    }

    static MatchSetup RemoteSetup(LoadedMap map, int remoteSlots) =>
        MatchKit.Setup(map, (i, s) => i > 0 && i <= remoteSlots ? s with { Kind = SlotKind.RemoteHuman } : s);

    // on from a tick until the net tick length is 1 on every peer, 4000 ticks at most: the pings come by the clock, and the host
    // adapts at the ping after the first answer, while the ticks run as fast as the machine does
    static void RunUntilAdapted(MatchPeer[] peers, int tick)
    {
        for (int target = tick + 80; target <= tick + 4000 && peers.Any(p => p.World!.Session.NetTickLength != 1); target += 80)
            Run(peers, target, stallMs: 30_000);
    }

    [Fact]
    public void TcpLinkRelaysBidirectionalCommandsAndAdaptsNetTickLength()
    {
        var hostOpts = new NetSessionOptions { Name = "host", PingSeconds = 0.05 };
        var clientOpts = new NetSessionOptions { Name = "join", PingSeconds = 0.05 };
        var (host, client) = StartTcpTestMatch(hostOpts, clientOpts);
        using var _h = host;
        using var _c = client;
        var peers = new[] { host, client };

        Run(peers, 120, (p, tick) =>
        {
            if (tick is 10 or 50)
                Assert.True(p.Host!.Submit(new Note(p == host ? tick : 1000 + tick)).Queued);
            if (tick == 30) Thread.Sleep(70);
        });
        RunUntilAdapted(peers, 120);

        Assert.Equal(host.Host!.Log.Checksums, client.Host!.Log.Checksums);
        Assert.Equal(host.World!.ComputeStateHash(), client.World!.ComputeStateHash());
        Assert.True(host.Session.InSync && client.Session.InSync, host.Session.ChecksumReport);
        // loopback RTT ~ 1 ms triggers ping-driven adaptation from initial 4 down to 1
        Assert.Equal(1, host.World.Session.NetTickLength);
        Assert.Equal(1, client.World.Session.NetTickLength);
    }

    [Fact]
    public void TcpLinkWithPingDisabledKeepsInitialNetTickLength()
    {
        var hostOpts = new NetSessionOptions { Name = "host", PingSeconds = null };
        var clientOpts = new NetSessionOptions { Name = "join", PingSeconds = null };
        var (host, client) = StartTcpTestMatch(hostOpts, clientOpts);
        using var _h = host;
        using var _c = client;
        var peers = new[] { host, client };

        Run(peers, 80, (_, tick) =>
        {
            if (tick == 20) Thread.Sleep(40);
        });

        Assert.Equal(4, host.World!.Session.NetTickLength);
        Assert.Equal(4, client.World!.Session.NetTickLength);
        Assert.Equal(host.World.ComputeStateHash(), client.World.ComputeStateHash());
        Assert.True(host.Session.InSync && client.Session.InSync);
    }

    [Fact]
    public void TcpLinkRefusesWrongPasswordMismatchedHashAndFullGame()
    {
        int contentHash = MatchKit.Available
            ? NetSession.ContentHash(MatchIdentity.Of(MatchKit.Catalog(), MatchKit.Registry))
            : 0x11223344;
        int wrongHash = MatchKit.Available
            ? NetSession.ContentHash(MatchIdentity.Of(MatchKit.RuleLayersCatalog(), MatchKit.Registry))
            : 0x55667788;
        Assert.NotEqual(contentHash, wrongHash);

        using var hostLink = TcpLink.Listen(IPAddress.Loopback, 0);
        var hostOpts = new NetSessionOptions { Name = "host", ContentHash = contentHash, Password = "secret", PingSeconds = null };
        var hostSession = NetSession.Host(hostLink, TestCatalog.Commands, hostOpts, Humans(2), Array.Empty<(string, string)>());
        TcpLink? heldLink = null;
        NetSession? heldSession = null;
        try
        {
            string TryJoin(NetSessionOptions opts, bool keepConnected = false)
            {
                var link = TcpLink.Connect("127.0.0.1", hostLink.Port, TimeSpan.FromSeconds(5));
                var client = NetSession.Join(link, TestCatalog.Commands, opts);
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < deadline && client.State != NetSessionState.None && client.LocalSlot < 0)
                {
                    hostSession.Pump();
                    client.Pump();
                    Thread.Sleep(2);
                }
                string outcome = client.State == NetSessionState.None ? client.Failure! : "joined";
                if (keepConnected && outcome == "joined")
                {
                    heldLink = link;
                    heldSession = client;
                }
                else
                {
                    client.Shutdown();
                    link.Dispose();
                }
                return outcome;
            }

            Assert.Equal("!PASSWORD_MISMATCH", TryJoin(new NetSessionOptions { Name = "j1", ContentHash = contentHash, Password = "wrong", PingSeconds = null }));
            Assert.Equal("!CHECKSUM MISMATCH", TryJoin(new NetSessionOptions { Name = "j1", ContentHash = wrongHash, Password = "secret", PingSeconds = null }));
            Assert.Equal("joined", TryJoin(new NetSessionOptions { Name = "j1", ContentHash = contentHash, Password = "secret", PingSeconds = null }, keepConnected: true));
            Assert.Equal("!GAME FULL", TryJoin(new NetSessionOptions { Name = "j2", ContentHash = contentHash, Password = "secret", PingSeconds = null }));
        }
        finally
        {
            heldSession?.Shutdown();
            heldLink?.Dispose();
            hostSession.Shutdown();
        }
    }

    [Fact]
    public void TcpLinkHandlesAbruptDisconnectAndInducedDesync()
    {
        static NetSessionOptions NoPing(string name) => new() { Name = name, PingSeconds = null, ReconnectSeconds = 0, Resyncs = 0 };

        // Case 1: client drops TCP socket mid-match -> host receives PlayerLeft and finishes in sync
        {
            var (host, client) = StartTcpTestMatch(NoPing("host"), NoPing("join"));
            using var _h = host;
            using var _c = client;
            Run(new[] { host, client }, 40);
            client.Stopped = true;
            client.Session.Link.Dispose();
            Run(new[] { host }, 100);
            Assert.Contains(host.Session.Notices, n => n.Kind == SessionNoticeKind.Left);
            Assert.Equal(SlotState.Left, host.Session.Description.Slots[1].State);
            Assert.True(host.Session.InSync, host.Session.ChecksumReport);
        }

        // Case 2: host drops TCP socket mid-match -> client reports ConnectionLost
        {
            var (host, client) = StartTcpTestMatch(NoPing("host"), NoPing("join"));
            using var _h = host;
            using var _c = client;
            Run(new[] { host, client }, 40);
            host.Stopped = true;
            host.Session.Link.Dispose();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline && client.Session.Failure is null)
            {
                client.Host!.Step(1);
                Thread.Sleep(2);
            }
            Assert.NotNull(client.Session.Failure);
            Assert.Contains(client.Session.Notices, n => n.Kind == SessionNoticeKind.ConnectionLost);
        }

        // Case 3: induced desync over TCP -> both report Desync naming test.recorder
        {
            var (host, client) = StartTcpTestMatch(NoPing("host"), NoPing("join"));
            using var _h = host;
            using var _c = client;
            var peers = new[] { host, client };
            // the recorder's hash goes with one net tick of each round of the check's parts: run a round and the packages' delay on
            int round = host.World!.CheckParts.Count * host.World.Session.TicksPerNetTick;
            Run(peers, 40 + round + 4 * host.World.Session.TicksPerNetTick, (p, tick) =>
            {
                if (p == host && tick == 40) p.World!.System<Recorder>().Journal.Add("perturbed-tcp");
            });
            foreach (var p in peers)
            {
                Assert.False(p.Session.InSync);
                Assert.Contains(p.Session.Notices, n => n.Kind == SessionNoticeKind.Desync);
                var report = Assert.Single(p.Session.DesyncReports);
                Assert.Contains(report.Systems, s => s.System == "test.recorder");
            }
        }
    }

    [Heavy]
    [MatchFact]
    public void RealMapTcpLockstepWithBidirectionalGameplayCommandsStaysInSync()
    {
        var map = MatchKit.Map("MP_2P_steinfjord");
        var catalog = MatchKit.Catalog();
        var setup = RemoteSetup(map, remoteSlots: 1);
        var (host, client) = StartTcpMapMatch(map, catalog, setup, pingSeconds: null);
        using var _h = host;
        using var _c = client;
        var peers = new[] { host, client };

        int initialBuildings = host.World!.System<VillageSystem>().Buildings.Count;
        Run(peers, 2500, (p, tick) =>
        {
            if (p == host)
            {
                if (tick == 0) p.Host!.Submit(new PlaceBuilding(1519546275, 46, 60), force: true);
                if (tick == 1)
                {
                    p.Host!.Submit(new StartStreet(46, 59, false), force: true);
                    p.Host!.Submit(new ExtendStreet(46, 55), force: true);
                }
                if (tick == 5) p.Host!.Submit(new PlaceBuilding(317093379, 52, 56), force: true);
                if (tick == 6)
                {
                    p.Host!.Submit(new StartStreet(52, 55, false), force: true);
                    p.Host!.Submit(new ExtendStreet(46, 55), force: true);
                }
                if (tick == 100) p.Host!.Submit(new SetGameSpeed(2), force: true);
                if (tick == 1400) p.Host!.Submit(new StartAttack(69627, 1.0f), force: true);
                if (tick == 2000) p.Host!.Submit(new SetGameSpeed(1), force: true);
            }
            else
            {
                if (tick == 0) p.Host!.Submit(new PlaceBuilding(-1852837005, 68, 60), force: true);
                if (tick == 1)
                {
                    p.Host!.Submit(new StartStreet(68, 59, false), force: true);
                    p.Host!.Submit(new ExtendStreet(68, 55), force: true);
                }
                if (tick == 5) p.Host!.Submit(new PlaceBuilding(317093379, 63, 56), force: true);
                if (tick == 6)
                {
                    p.Host!.Submit(new StartStreet(63, 55, false), force: true);
                    p.Host!.Submit(new ExtendStreet(68, 55), force: true);
                }
                if (tick == 600) p.Host!.Submit(new SetGameSpeed(3), force: true);
                if (tick == 1500) p.Host!.Submit(new StartAttack(69623, 1.0f), force: true);
                if (tick == 1800) p.Host!.Submit(new SetGameSpeed(1), force: true);
            }
        }, stallMs: 30_000);

        Assert.True(host.Session.InSync && client.Session.InSync, host.Session.ChecksumReport);
        Assert.Equal(host.World.ComputeStateHash(), client.World!.ComputeStateHash());
        Assert.True(host.World.System<VillageSystem>().Buildings.Count >= initialBuildings + 4,
            "both players should have placed two buildings each");
        Assert.Equal(1, host.World.Session.GameSpeed);
        Assert.Equal(1, client.World.Session.GameSpeed);
    }

    [Heavy]
    [MatchFact]
    public void RealMapTcpLockstepWithComputerPlayersRunsLongMatchInSync()
    {
        var map = MatchKit.Map("MP_4P_icicles");
        var catalog = MatchKit.Catalog();
        var setup = RemoteSetup(map, remoteSlots: 1);
        var (host, client) = StartTcpMapMatch(map, catalog, setup, pingSeconds: 0.05);
        using var _h = host;
        using var _c = client;
        var peers = new[] { host, client };

        Run(peers, 4000, stallMs: 30_000);
        RunUntilAdapted(peers, 4000);

        Assert.True(host.Session.InSync && client.Session.InSync, host.Session.ChecksumReport);
        Assert.Equal(host.World!.ComputeStateHash(), client.World!.ComputeStateHash());
        Assert.Equal(1, host.World.Session.NetTickLength);
        Assert.Equal(1, client.World.Session.NetTickLength);
    }
}
