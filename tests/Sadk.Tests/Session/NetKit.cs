using System.Net;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Session;

/// <summary>
/// One machine of a network match in a test: its session, then its world and its tick driver once the match loads.
/// </summary>
class MatchPeer(string name, NetSession session) : IDisposable
{
    public readonly string Name = name;
    public readonly NetSession Session = session;
    public World? World;
    public SimHost? Host;
    public bool Stopped;
    public uint Id => Session.Link.LocalId;

    public void Dispose()
    {
        Session.Shutdown();
        Session.Link.Dispose();
    }
}

/// <summary>
/// The room, the start and the run of a lockstep match between sessions in one process.
/// </summary>
static class NetKit
{
    /// <summary>
    /// A setup without a map whose first <paramref name="humans"/> slots are humans, the first the local one.
    /// </summary>
    public static MatchSetup Humans(int humans) => new()
    {
        Players = Enumerable.Range(0, humans).ToArray(),
        Slots = Enumerable.Range(0, MatchSetup.SlotCount).Select(i => i < humans
            ? new MatchSlot(i == 0 ? SlotKind.LocalHuman : SlotKind.RemoteHuman, Colour: i, Team: i, Name: $"p{i}") : new MatchSlot()).ToArray(),
    };

    /// <summary>
    /// Pumps the sessions until <paramref name="done"/> holds, for links that take time (sockets); fails after 10 s.
    /// </summary>
    public static void PumpUntil(Func<bool> done, params IEnumerable<NetSession> sessions)
    {
        var all = sessions.ToArray();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && !done())
        {
            foreach (var s in all) s.Pump();
            Thread.Sleep(2);
        }
        Assert.True(done(), "the sessions did not reach the expected state in time");
    }

    public static void PumpUntil(IEnumerable<MatchPeer> peers, Func<bool> done) => PumpUntil(done, peers.Select(p => p.Session));

    /// <summary>
    /// <see cref="PumpUntil(Func{bool}, IEnumerable{NetSession})"/>, then each session once more: what the last message made the
    /// others send has arrived.
    /// </summary>
    public static void PumpSettled(Func<bool> done, params IEnumerable<NetSession> sessions)
    {
        var all = sessions.ToArray();
        PumpUntil(done, all);
        foreach (var s in all) s.Pump();
    }

    /// <summary>
    /// Pumps the sessions of a <see cref="LoopbackHub"/> until <paramref name="done"/> holds: counted, without waiting, since a
    /// loopback message is there at the next pump.
    /// </summary>
    public static void PumpRounds(Func<bool> done, params IEnumerable<NetSession> sessions)
    {
        var all = sessions.ToArray();
        for (int i = 0; i < 400 && !done(); i++)
            foreach (var s in all) s.Pump();
        Assert.True(done(), "the sessions did not reach the expected state");
    }

    public static void PumpRounds(IEnumerable<MatchPeer> peers, Func<bool> done) => PumpRounds(done, peers.Select(p => p.Session));

    /// <summary>
    /// The number of humans in the room as <paramref name="viewer"/> sees it.
    /// </summary>
    public static int HumansIn(NetSession viewer) => viewer.Description.Slots.Count(s => s.IsFilled && s.Kind == SlotKindNet.Human);

    /// <summary>
    /// The world a session starts: the map's, or one without a map.
    /// </summary>
    public static World WorldOf(NetSession session, SimulationCatalog catalog, LoadedMap? map = null) =>
        new(catalog, session.LocalSetup, (map is null ? new WorldInputs() : new WorldInputs(MatchKit.Registry, map.Map)) with { MatchSettings = session.MatchSettings });

    /// <summary>
    /// The peer's world (<see cref="WorldOf"/>) and its driver at the world's own tick length; <paramref name="opened"/> runs on
    /// the world before its driver takes it, whose fences refuse a change from outside.
    /// </summary>
    public static void Open(MatchPeer p, SimulationCatalog catalog, LoadedMap? map = null, Action<World>? opened = null)
    {
        p.World = WorldOf(p.Session, catalog, map);
        opened?.Invoke(p.World);
        var options = map is null ? SimKit.Options() : SimKit.Options(p.World.System<VillageSystem>().GameConfig.GameSpeed);
        p.Host = new SimHost(p.World, p.Session, options with { LocalPlayer = p.Session.LocalPlayer });
    }

    /// <summary>
    /// The first peer, the host, starts the match: every peer gets its world and driver from <paramref name="open"/>; returns
    /// when the match runs on all.
    /// </summary>
    public static void StartMatch<T>(IReadOnlyList<T> peers, Action<T> open) where T : MatchPeer
    {
        Assert.True(peers[0].Session.StartLoading());
        PumpUntil(peers, () => peers.All(p => p.Session.LoadingRequested));
        foreach (var p in peers)
        {
            open(p);
            p.Session.StateHashes = p.World!.ComputeStateHashes;
            p.Host!.Flush();
        }
        PumpUntil(peers, () => peers.All(p => p.Session.State == NetSessionState.GameRunning));
    }

    /// <summary>
    /// A host and a client over <see cref="TcpLink"/> on 127.0.0.1, both in the room.
    /// </summary>
    public static (MatchPeer Host, MatchPeer Client) TcpRoom(SimulationCatalog catalog, MatchSetup setup, NetSessionOptions hostOptions, NetSessionOptions clientOptions)
    {
        var hostLink = TcpLink.Listen(IPAddress.Loopback, 0);
        var host = new MatchPeer("host", NetSession.Host(hostLink, catalog.Commands, hostOptions, setup, Array.Empty<(string, string)>()));
        var clientLink = TcpLink.Connect("127.0.0.1", hostLink.Port, TimeSpan.FromSeconds(5));
        var client = new MatchPeer("join", NetSession.Join(clientLink, catalog.Commands, clientOptions));
        PumpUntil([host, client], () => client.Session.LocalSlot >= 0 && HumansIn(host.Session) == 2);
        return (host, client);
    }

    /// <summary>
    /// A match on a map between the two of <see cref="TcpRoom"/> (<paramref name="opened"/> as in <see cref="Open"/>).
    /// </summary>
    public static (MatchPeer Host, MatchPeer Client) StartTcpMapMatch(LoadedMap map, SimulationCatalog catalog, MatchSetup setup, double? pingSeconds = null,
        Action<World>? opened = null)
    {
        var options = new NetSessionOptions { ContentHash = NetSession.ContentHash(MatchIdentity.Of(catalog, MatchKit.Registry)), PingSeconds = pingSeconds };
        var (host, client) = TcpRoom(catalog, setup, options with { Name = "host" }, options with { Name = "join", Guid = NetGuid.New() });
        StartMatch([host, client], p => Open(p, catalog, map, opened));
        return (host, client);
    }

    // the longest a run may take while its peers keep ticking
    const int RunCeilingMs = 15 * 60_000;

    /// <summary>
    /// Steps the peers over sockets until each that is not stopped reached <paramref name="targetTick"/>; fails when no peer ran a
    /// tick for <paramref name="stallMs"/>.
    /// </summary>
    public static void Run(IReadOnlyList<MatchPeer> peers, int targetTick, Action<MatchPeer, int>? beforeStep = null, int stallMs = 20_000)
    {
        // the limit follows the machine: the run counts as stuck only when no peer ran a tick for stallMs, so a slow (capped)
        // processor runs the match to its end; a run that keeps going without end stops at the ceiling
        var ceiling = DateTime.UtcNow.AddMilliseconds(Math.Max(stallMs, RunCeilingMs));
        var lastTick = DateTime.UtcNow;
        long ticks = peers.Sum(p => (long)p.World!.Tick);
        while (DateTime.UtcNow < ceiling && (DateTime.UtcNow - lastTick).TotalMilliseconds < stallMs)
        {
            if (!StepBehind(peers, targetTick, beforeStep)) return;
            long now = peers.Sum(p => (long)p.World!.Tick);
            if (now != ticks) (ticks, lastTick) = (now, DateTime.UtcNow);
            if (peers.All(p => p.Stopped || p.World!.Tick >= targetTick || !string.IsNullOrEmpty(p.Session.Waiting)))
                Thread.Sleep(1);
        }
        Assert.Fail($"{NotThere(peers, targetTick)}; {((DateTime.UtcNow - lastTick).TotalMilliseconds >= stallMs ? $"no tick for {stallMs / 1000} s" : "the ceiling")}");
    }

    /// <summary>
    /// The same over a <see cref="LoopbackHub"/>: counted, without waiting.
    /// </summary>
    public static void RunRounds(IReadOnlyList<MatchPeer> peers, int targetTick, Action<MatchPeer, int>? beforeStep = null)
    {
        for (int round = 0; round < 100_000; round++)
            if (!StepBehind(peers, targetTick, beforeStep)) return;
        Assert.Fail(NotThere(peers, targetTick));
    }

    // one step of every running peer that is not at the tick yet; false when none is behind
    static bool StepBehind(IReadOnlyList<MatchPeer> peers, int targetTick, Action<MatchPeer, int>? beforeStep)
    {
        bool any = false;
        foreach (var p in peers)
        {
            if (p.Stopped || p.World!.Tick >= targetTick) continue;
            any = true;
            beforeStep?.Invoke(p, p.World.Tick);
            p.Host!.Step(1);
        }
        return any;
    }

    static string NotThere(IReadOnlyList<MatchPeer> peers, int targetTick) =>
        $"the peers did not reach tick {targetTick}: {string.Join(", ", peers.Select(p => $"{p.Name} at {p.World?.Tick} ({p.Session.Waiting})"))}";
}
