using System.Net;
using Core.Game;
using Core.Game.Chests;
using Core.Game.Map;
using Core.Game.Rendering;
using Core.Game.Rendering.Lobby;
using Core.Game.Victory;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Net.Lobby;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Net;

/// <summary>
/// A lobby match of two players from the login to what the lobby keeps of it, against the real Python lobby on 127.0.0.1
/// (<see cref="LocalLobby"/>): the room registered and found, the match registered at the referee, played over UDP on a shipped map,
/// ended by a winner or by giving up; then the lobby's own store is read back (docs/remake/multiplayer.md §10). What it pays is the
/// lobby's rule (<c>rewards.py</c>): 500 experience, doubled for the winner and a quarter more per chest, a tenth of it in gold.
/// </summary>
public sealed class LobbyMatchPayTests(Xunit.Abstractions.ITestOutputHelper output)
{
    sealed class Player(string name, TinCatLobbyClient lobby) : IDisposable
    {
        public readonly string Name = name;
        public readonly TinCatLobbyClient Lobby = lobby;
        public readonly TinCatRefereeClient Referee = new();
        public readonly MatchEvents Events = new();
        public NetSession Session = null!;
        public World World = null!;
        public SimHost Host = null!;
        public MatchReferee Report = null!;
        public uint Seed;
        public bool Out;

        public void Pump()
        {
            Lobby.Pump();
            Referee.Pump();
            if (!Out) Session?.Pump();
        }

        public void Step()
        {
            Lobby.Pump();
            Report.Pump();
            if (Out) return;
            foreach (var record in Host.Step(1).Records) Events.Publish(record);
        }

        public void Dispose()
        {
            Session?.Shutdown();
            Referee.Dispose();
            Lobby.Dispose();
        }
    }

    static void Until(Player[] players, Func<bool> done, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!done() && DateTime.UtcNow < deadline)
        {
            foreach (var p in players) p.Pump();
            Thread.Sleep(2);
        }
        Assert.True(done(), what);
    }

    // the room as LobbyOverlay makes it: the host's session registered with the lobby, the guest's joined at the address the lobby
    // lists; the match registered at the referee by both, its seed theirs; then the worlds
    Player[] Start(LocalLobby server, uint wager)
    {
        var catalog = MatchKit.Catalog();
        var map = MatchKit.Map("MP_2P_steinfjord");
        int tribe = MatchKit.Setup(map).Slots[0].Tribe;
        var host = new Player("anna", server.Login("anna"));
        var guest = new Player("bert", server.Login("bert"));
        var both = new[] { host, guest };
        Assert.NotEqual(host.Lobby.PermId, host.Lobby.AvatarId);
        var guid = NetGuid.New();
        int hash = NetSession.ContentHash(MatchIdentity.Of(catalog, MatchKit.Registry));

        var link = UdpLink.Listen(IPAddress.Loopback, 0);
        host.Session = NetSession.HostRoom(link, catalog.Commands, LobbyRooms.HostOptions("anna", host.Lobby.AvatarId, hash) with { Tribe = tribe },
            "MP_2P_steinfjord", guid, maxPlayers: 2, startResources: 2, winCondition: WinConditions.DestroyAllEnemies, fogOfWar: 0);
        uint game = 0;
        host.Lobby.GameCreated += id => { game = id; host.Session.SetGameIdAndBroadcast(id); };
        Assert.True(host.Lobby.CreateGameServer("anna's game", LobbyRooms.Description(host.Session.Description), "MP_2P_steinfjord", (uint)link.Port, 2));
        Until(both, () => game != 0 && guest.Lobby.FindGame(game) is not null, "the room did not come into the guest's list");
        var listed = guest.Lobby.FindGame(game)!;
        Assert.Equal(("127.0.0.1", (uint)link.Port), (listed.Ip, listed.Port));
        guest.Session = NetSession.Join(UdpLink.Connect(new IPEndPoint(IPAddress.Parse(listed.Ip), (int)listed.Port)), catalog.Commands,
            LobbyRooms.JoinOptions("bert", guest.Lobby.AvatarId, hash, null, (_, _) => map.Ref.Path) with { Tribe = tribe });
        Until(both, () => guest.Session.LocalSlot == 1 && host.Session.Description.Slots[1].IsFilled, "the guest did not join");
        Assert.True(host.Session.SetSlotSetup(0, SlotKindNet.Human, tribe, team: 0, colour: 0, playerIndex: 0));
        Assert.True(host.Session.SetSlotSetup(1, SlotKindNet.Human, tribe, team: 1, colour: 1, playerIndex: 1));
        Assert.True(host.Session.SetWager(wager));
        Until(both, () => guest.Session.Description is { Wager: var w } d && w == wager && d.GameId == game && d.Slots[1].PlayerIndex == 1, "the room's set-up did not reach the guest");

        Assert.True(host.Session.StartLoading());
        host.Lobby.RemoveGameServer(running: true);
        Until(both, () => both.All(p => p.Session.LoadingRequested), "the match did not start to load");
        foreach (var p in both)
        {
            p.Lobby.ConnectionDataReceived += cd =>
                p.Referee.Connect(cd.Ip, (int)cd.Port, p.Session.Description.Slots[p.Session.LocalSlot].AvatarId, p.Name, p.Lobby.SessionKey!);
            p.Referee.LoginSucceeded += () => MatchReferee.Register(p.Referee, p.Session.Description);
            p.Referee.RegisterGameSucceeded += (id, seed) => { Assert.Equal(game, id); p.Seed = seed; };
            p.Referee.RegisterGameFailed += (_, code, reason) => output.WriteLine($"{p.Name}: refused {code} {reason}");
            Assert.True(p.Lobby.RequestConnectionData(p.Lobby.RefereeServerId));
        }
        Until(both, () => both.All(p => p.Seed != 0), $"the referee did not register the match\n{server.Log}");

        foreach (var p in both)
        {
            Assert.True(p.Session.SetGameSeedIfState2(p.Seed));
            p.World = new World(catalog, p.Session.BuildRoomSetup(map.Ref), new WorldInputs(MatchKit.Registry, map.Map) { MatchSettings = p.Session.MatchSettings });
            p.Host = new SimHost(p.World, p.Session, SimKit.Options(p.World.System<VillageSystem>().GameConfig.GameSpeed) with { LocalPlayer = p.Session.LocalPlayer, Fences = false });
            p.Session.StateHashes = p.World.ComputeStateHashes;
            p.Report = new MatchReferee(p.Session, p.Referee, line => output.WriteLine($"{p.Name}@{p.World.Tick}: {line}"));
            p.Report.Listen(p.Events);
            p.Host.Flush();
        }
        Until(both, () => both.All(p => p.Session.State == NetSessionState.GameRunning), "the match did not start");
        return both;
    }

    static void Run(Player[] players, Func<bool> done, string what, Action? frame = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (!done() && DateTime.UtcNow < deadline)
        {
            foreach (var p in players) p.Step();
            frame?.Invoke();
        }
        Assert.True(done(), $"{what} (ticks {string.Join(", ", players.Select(p => p.World.Tick))}, {string.Join(", ", players.Select(p => p.Session.Waiting ?? p.Session.Failure))})");
    }

    // the referee's answers to what was told last, so its store is written
    static void Settle(Player[] players)
    {
        for (int i = 0; i < 100; i++)
        {
            foreach (var p in players) p.Referee.Pump();
            Thread.Sleep(5);
        }
    }

    static Building Castle(World world, int player) =>
        world.System<VillageSystem>().DepotBuildings.First(b => b.Owner == player && VillageSystem.IsHeadquartersType(b.Definition));

    /// <summary>
    /// The guest opens a chest and loses its castle: both machines tell the winner and claim the chest, and each player is paid once.
    /// </summary>
    [Heavy]
    [Fact]
    public void AMatchWithAWinnerAndAChestIsPaidToEachPlayersCharacter()
    {
        if (!MatchKit.Available || !LocalLobby.Available) return;
        using var server = new LocalLobby("anna", "bert");
        var before = new[] { server.Stored("anna"), server.Stored("bert") };
        var both = Start(server, wager: 0);
        try
        {
            // the same chest of the network's kind in the guest's land on both machines
            foreach (var p in both)
            {
                var map = p.World.System<MapSystem>();
                var castle = Castle(p.World, 1);
                var cell = HexGrid.Spiral(castle.Cell, 9).First(c => HexGrid.Distance(c, castle.Cell) >= 3 && map.InMap(c) && map.TerritoryAt(c) == 1
                    && !map.HasBits(c, GridBits.LogicObject) && !map.ObjectAt(c, CellLayer.Building).IsValid && !map.ObjectAt(c, CellLayer.Flag).IsValid);
                var chest = p.World.System<ChestSystem>().AddChest(Chest.RefereeContent, cell);
                typeof(Chest).GetProperty(nameof(Chest.ChestId))!.SetValue(chest, 4711u);
            }
            int opened = 0;
            foreach (var p in both) p.Events.On<ChestOpened>(e => { Assert.Equal((1, 4711u), (e.Player, e.ChestId)); opened++; });
            Run(both, () => opened == 2, "the chest did not open on both machines");

            // the guest's castle falls at the same tick on both
            int fall = both.Max(p => p.World.Tick) + 5;
            var fallen = new HashSet<Player>();
            Run(both, () => both.All(p => p.Report.Finished), "the match did not end with a winner", () =>
            {
                foreach (var p in both)
                    if (p.World.Tick == fall && fallen.Add(p)) Castle(p.World, 1).Destroy();
            });
            Settle(both);
            Assert.True(both[0].Session.InSync, both[0].Session.ChecksumReport);

            var anna = server.Stored("anna");
            var bert = server.Stored("bert");
            Assert.Equal(both[0].Lobby.AvatarId, anna.Id);
            Assert.Equal((1000, 100, 0), (anna.Exp - before[0].Exp, anna.Gold - before[0].Gold, anna.Items - before[0].Items));
            Assert.Equal((625, 62, 1), (bert.Exp - before[1].Exp, bert.Gold - before[1].Gold, bert.Items - before[1].Items));
        }
        finally { foreach (var p in both) p.Dispose(); }
    }

    /// <summary>
    /// The guest gives up: it waits for the host's answer and the referee's and is out; the match of the one who stays ends with it as
    /// the winner, and the wager goes from one to the other.
    /// </summary>
    [Heavy]
    [Fact]
    public void AMatchThatOneGivesUpIsPaidToBothAndTheWagerToTheOtherOne()
    {
        if (!MatchKit.Available || !LocalLobby.Available) return;
        using var server = new LocalLobby("anna", "bert");
        var before = new[] { server.Stored("anna"), server.Stored("bert") };
        var both = Start(server, wager: 200);
        try
        {
            Run(both, () => both.All(p => p.World.Tick >= 60), "the match did not run");
            var exit = new MatchExit(both[1].Session, both[1].Report);
            Run(both, () => both[1].Out, "the guest did not get out", () =>
            {
                if (both[1].Out || !exit.Update()) return;
                both[1].Out = true;
                both[1].Session.Shutdown();
            });
            Assert.True(both[1].Report.GiveUpSettled);
            Assert.Equal(RefereeClientState.Ready, both[1].Referee.State);
            Assert.False(both[1].Report.Finished);
            Run(both, () => both[0].Report.Finished, "the one who stayed did not win");
            // its own way out through the end dialog gives nothing up: the match was finished
            Assert.True(both[0].Report.Finished);
            Settle(both);

            var anna = server.Stored("anna");
            var bert = server.Stored("bert");
            Assert.Equal((1000, 100 + 200), (anna.Exp - before[0].Exp, anna.Gold - before[0].Gold));
            Assert.Equal((500, 50 - 200), (bert.Exp - before[1].Exp, bert.Gold - before[1].Gold));
        }
        finally { foreach (var p in both) p.Dispose(); }
    }

    /// <summary>
    /// An account without a character gets one of its own name at its first login, which the lobby keeps and lists again at the next;
    /// an account that has one gets no second.
    /// </summary>
    [Fact]
    public void AnAccountWithoutACharacterGetsOneAtItsFirstLogin()
    {
        if (!LocalLobby.Available) return;
        using var server = new LocalLobby("anna");
        using var with = server.Login("anna");
        Assert.Equal(("anna", with.AvatarId), (with.Characters[0].Name, with.Characters[0].Id));
        uint made;
        using (var first = server.Login("a_player_with_a_long_name"))
        {
            Assert.Equal("a_player_with_a_", first.Characters.Single().Name);
            made = first.AvatarId;
            Assert.NotEqual(first.PermId, made);
        }
        using var again = server.Login("a_player_with_a_long_name");
        for (int i = 0; i < 40; i++) { with.Pump(); again.Pump(); Thread.Sleep(5); }
        Assert.Equal(("a_player_with_a_", made), (again.Characters.Single().Name, again.AvatarId));
        Assert.Single(with.Characters);
        // the lobby reads the save as a fresh character's
        Assert.Equal((made, 0, 50, 0), server.Stored("a_player_with_a_long_name"));
    }
}
