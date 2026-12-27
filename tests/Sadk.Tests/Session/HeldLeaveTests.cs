using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Session;

/// <summary>
/// A player who goes for good while the host holds the match (docs/remake/multiplayer.md §5 "A player who leaves"): the host
/// answers a leave itself, since no net tick closes that could carry the answer, and a player who loads the host's world
/// meanwhile keeps the removal beside the older view that world brings. Three players on a real map over the in-process
/// loopback by a clock the test moves, so no wait of the session ends unless the test lets it.
/// </summary>
public sealed class HeldLeaveTests
{
    sealed class Peer(string name, NetSession session)
    {
        public readonly string Name = name;
        public readonly NetSession Session = session;
        public World? World;
        public SimHost? Host;
        // the player's driver loads a world the host sends
        public bool Loads = true;
        public uint Id => Session.Link.LocalId;
    }

    sealed class ManualClock
    {
        public double Now;
        public double Read() => Now;
    }

    /// <summary>
    /// A client's link whose file channel can come later than its session channels (each keeps an order of its own,
    /// <see cref="NetChannel.File"/>).
    /// </summary>
    sealed class LateFiles(INetLink link) : INetLink
    {
        readonly Queue<NetLinkEvent> files = new();
        public bool Late;
        public int Waiting => files.Count;
        public bool IsHost => link.IsHost;
        public uint LocalId => link.LocalId;
        public IReadOnlyCollection<uint> Users => link.Users;
        public void Send(uint to, NetChannel channel, ReadOnlySpan<byte> data) => link.Send(to, channel, data);

        public bool TryReceive(out NetLinkEvent report)
        {
            if (!Late && files.TryDequeue(out report)) return true;
            while (link.TryReceive(out report))
            {
                if (!Late || report.Channel != NetChannel.File) return true;
                files.Enqueue(report);
            }
            return false;
        }

        public void Disconnect(uint user) => link.Disconnect(user);
        public void Ping() => link.Ping();
        public int LatencyMs(uint user) => link.LatencyMs(user);
        public void Dispose() => link.Dispose();
    }

    sealed class Match
    {
        public readonly ManualClock Clock = new();
        public readonly LoopbackHub Hub = new();
        public readonly LateFiles Files;
        public readonly Peer Host, Alpha, Beta;
        readonly SimulationCatalog catalog = MatchKit.Catalog();

        /// <summary>Three players, 60 ticks into the match; <see cref="Files"/> is beta's link.</summary>
        public Match()
        {
            var map = MatchKit.Map("MP_4P_icicles");
            var setup = MatchKit.Setup(map, (i, s) => i is 1 or 2 ? s with { Kind = SlotKind.RemoteHuman } : s);
            NetSessionOptions Options(string name) => new() { Name = name, PingSeconds = null, Clock = Clock.Read };
            Host = new Peer("host", NetSession.Host(Hub.Host(), catalog.Commands, Options("host"), setup, []));
            Alpha = new Peer("alpha", NetSession.Join(Hub.Join(), catalog.Commands, Options("alpha")));
            Pump(() => Alpha.Session.LocalSlot >= 0, Host, Alpha);
            Files = new LateFiles(Hub.Join());
            Beta = new Peer("beta", NetSession.Join(Files, catalog.Commands, Options("beta")));
            Peer[] all = [Host, Alpha, Beta];
            Pump(() => Beta.Session.LocalSlot >= 0, all);
            Assert.True(Host.Session.StartLoading());
            Pump(() => all.All(p => p.Session.LoadingRequested), all);
            foreach (var p in all)
            {
                p.World = new World(catalog, p.Session.LocalSetup, new WorldInputs(MatchKit.Registry, map.Map) { MatchSettings = p.Session.MatchSettings });
                Drive(p, new SimHost(p.World, p.Session, Driver(p)));
            }
            Pump(() => all.All(p => p.Session.State == NetSessionState.GameRunning), all);
            Run(60, all);
        }

        static SimHostOptions Driver(Peer p) =>
            SimKit.Options(p.World!.System<VillageSystem>().GameConfig.GameSpeed) with { LocalPlayer = p.Session.LocalPlayer, Fences = false };

        static void Drive(Peer p, SimHost host)
        {
            p.Host = host;
            p.Session.StateHashes = p.World!.ComputeStateHashes;
            host.Flush();
        }

        static void Pump(Func<bool> done, params Peer[] peers)
        {
            for (int i = 0; i < 200 && !done(); i++)
                foreach (var p in peers) p.Session.Pump();
            Assert.True(done(), "the session did not reach the expected state");
        }

        /// <summary>A frame of each player's driver: what its session asks of it, then a tick if the gate lets it.</summary>
        public void Step(params Peer[] peers)
        {
            foreach (var p in peers)
            {
                if (p.Session.ResyncSaveWanted is { } at && p.Host!.Net == at) p.Session.ProvideResyncSave(at, p.Host.Save());
                if (p.Loads && p.Session.ResyncWanted is { } load)
                {
                    var save = SaveGame.Parse(load.Save, MatchKit.Registry);
                    save.Seats = p.Session.LocalSetup.Slots.Select(s => s.Kind).ToArray();
                    p.World = World.Load(catalog, MatchKit.Registry, save);
                    Drive(p, SimHost.Resume(p.World, p.Session, Driver(p), load.At));
                    p.Session.ResyncDone(load.Round);
                }
                p.Host!.Step(1);
            }
        }

        public void Until(Func<bool> done, params Peer[] peers)
        {
            for (int i = 0; i < 2_000 && !done(); i++) Step(peers);
            Assert.True(done(), $"the match did not reach the expected point: {string.Join(", ", peers.Select(p => $"{p.Name}@{p.World!.Tick} ({p.Session.Waiting})"))}");
        }

        /// <summary>Runs the players to the tick; all stand at it then.</summary>
        public void Run(int tick, params Peer[] peers)
        {
            for (int i = 0; i < 20_000 && peers.Any(p => p.World!.Tick < tick); i++) Step(peers.Where(p => p.World!.Tick < tick).ToArray());
            Assert.True(peers.All(p => p.World!.Tick == tick),
                $"the players did not reach tick {tick}: {string.Join(", ", peers.Select(p => $"{p.Name}@{p.World!.Tick} ({p.Session.Waiting})"))}");
        }

        /// <summary>The player's world parts from the host's, outside the lockstep.</summary>
        public static void Part(Peer p)
        {
            var depot = p.World!.System<VillageSystem>().DepotBuildings.First(b => b.Owner == p.Session.LocalPlayer);
            depot.OutputStock.AddEntry(depot.OutputStock.Entries.First().Key, 1);
        }

        /// <summary>The players who stay play on in step, each expecting the checks of those that play.</summary>
        public void GoesOn(params Peer[] stay)
        {
            Run(stay.Max(p => p.World!.Tick) + 200, stay);
            Assert.All(stay, p => Assert.True(p.Session.ExpectedChecksums == stay.Length, $"{p.Name} expects {p.Session.ExpectedChecksums} checks of {stay.Length} players"));
            Assert.All(stay, p => Assert.True(p.Session.InSync, $"{p.Name}: {p.Session.ChecksumReport}"));
            Assert.All(stay, p => Assert.Equal(stay[0].World!.ComputeStateHash(), p.World!.ComputeStateHash()));
        }
    }

    /// <summary>
    /// The host removes a player for good (its 60 s are over) while another has the host's world and has not finished loading it:
    /// the world carries the host's view from before the removal, which must not bring the removed player back. The removal and the
    /// world go on channels of their own order, so either may come first.
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APlayerRemovedWhileAnotherLoadsTheHostsWorldIsNotExpectedByIt(bool removalFirst)
    {
        if (!MatchKit.Available) return;
        var m = new Match();
        m.Beta.Loads = false;
        m.Files.Late = removalFirst;
        Match.Part(m.Beta);
        m.Until(() => removalFirst ? m.Files.Waiting > 0 : m.Beta.Session.ResyncWanted is not null, m.Host, m.Alpha, m.Beta);
        int slot = m.Alpha.Session.LocalSlot;
        m.Hub.Cut(m.Alpha.Id);
        m.Until(() => m.Host.Session.Description.Slots[slot].State == SlotState.Dropped, m.Host, m.Beta);
        m.Clock.Now += 61;
        m.Until(() => m.Beta.Session.Description.Slots[slot].State == SlotState.Left, m.Host, m.Beta);
        m.Files.Late = false;
        m.Until(() => m.Beta.Session.ResyncWanted is not null, m.Host, m.Beta);
        m.Beta.Loads = true;
        m.GoesOn(m.Host, m.Beta);
    }

    /// <summary>What holds the match, or not, when a player leaves.</summary>
    public enum Held
    {
        /// <summary>Nothing: the answer comes in the lockstep, as in the original.</summary>
        Nothing,
        /// <summary>The leaver is held for the host's world, which has not come.</summary>
        ForTheWorld,
        /// <summary>The leaver has the host's world and its driver has not loaded it.</summary>
        WithTheWorld,
        /// <summary>Another player has the host's world and has not loaded it.</summary>
        ByAnothersLoad,
        /// <summary>The match waits for another player whose connection ended.</summary>
        ByADrop,
        /// <summary>The match waits for another player whose connection ended after the leave went into the host's package.</summary>
        AfterTheLeave,
    }

    /// <summary>
    /// A leave is answered without any wait of its own time (the clock stands), whatever holds the match, and those who stay play on
    /// while the leaver's connection stands (it tells the referee that it gave up, and a referee may not answer).
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData(Held.Nothing)]
    [InlineData(Held.ForTheWorld)]
    [InlineData(Held.WithTheWorld)]
    [InlineData(Held.ByAnothersLoad)]
    [InlineData(Held.ByADrop)]
    [InlineData(Held.AfterTheLeave)]
    public void ALeaverIsAnsweredAtOnceAndNobodyWaitsForIt(Held held)
    {
        if (!MatchKit.Available) return;
        var m = new Match();
        var (host, leaver, other) = (m.Host, m.Alpha, m.Beta);
        Peer[] all = [host, leaver, other], stay = [host, other];
        int slot = leaver.Session.LocalSlot;
        bool HeldForResync(Peer p) => p.Session.Hang == NetSession.ResyncHangKey;
        switch (held)
        {
            case Held.ForTheWorld:
                Match.Part(leaver);
                m.Until(() => HeldForResync(leaver), all);
                Assert.Null(leaver.Session.ResyncWanted);
                break;
            case Held.WithTheWorld:
                leaver.Loads = false;
                Match.Part(leaver);
                m.Until(() => leaver.Session.ResyncWanted is not null, all);
                break;
            case Held.ByAnothersLoad:
                other.Loads = false;
                Match.Part(other);
                m.Until(() => other.Session.ResyncWanted is not null, all);
                break;
            case Held.ByADrop:
                m.Hub.Cut(other.Id);
                stay = [host];
                m.Until(() => host.Session.Waiting?.Contains(NetSession.ReconnectHangKey) == true, host, leaver);
                break;
        }
        // the players in the match when the leaver goes
        Peer[] with = held is Held.ByADrop or Held.AfterTheLeave ? [host, leaver] : all;
        var world = leaver.World;
        leaver.Session.Leave();
        Assert.Null(leaver.Session.ResyncWanted);
        if (held == Held.AfterTheLeave)
        {
            host.Session.Pump();
            m.Hub.Cut(other.Id);
            stay = [host];
        }
        m.Until(() => leaver.Session.LeaveCompleted, with);
        Assert.Same(world, leaver.World);
        // the connection stands: the host and the others do not wait for its end
        other.Loads = true;
        if (stay.Length == 1)
        {
            m.Until(() => host.Session.Description.Slots[slot].State == SlotState.Left, with);
            m.Clock.Now += 61;
        }
        m.GoesOn(stay);
        Assert.Contains(leaver.Id, host.Session.Link.Users);
        Assert.All(with, p => Assert.DoesNotContain(p.Session.Notices, n => n.Kind == SessionNoticeKind.Error));
        Assert.All(stay, p => Assert.Equal(SlotState.Left, p.Session.Description.Slots[slot].State));
        leaver.Session.Shutdown();
        m.GoesOn(stay);
    }
}
