using Core.Game.Chests;
using Core.Game.Rendering.Lobby;
using Sadk.Engine.Simulation;
using Sadk.Net.CommLayer;
using Sadk.Net.Lobby;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Net;

/// <summary>
/// What a running lobby match tells the referee (<see cref="MatchReferee"/>, docs/remake/multiplayer.md §10) and how it is left
/// (<see cref="MatchExit"/>): the winner, the chests and the giving up, each once for the whole match, whatever view of it runs.
/// </summary>
public sealed class MatchRefereeTests
{
    static readonly SimulationCatalog Catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);

    const uint Game = 77, Host = 100_001, Guest = 100_002;

    static readonly NetGuid Map = NetGuid.New();

    // a room of three: the host in slot 0, a guest in slot 1, a computer player in slot 2; the seats in reverse, so that a slot is not
    // its player by chance
    static (NetSession Host, NetSession Guest) Room()
    {
        var hub = new LoopbackHub();
        var host = NetSession.HostRoom(hub.Host(), Catalog.Commands, Options("host", Host), "map", Map, maxPlayers: 4, startResources: 2, winCondition: 1, fogOfWar: 0);
        var guest = NetSession.Join(hub.Join(), Catalog.Commands, Options("guest", Guest));
        Until(() => guest.LocalSlot == 1 && host.Description.Slots[1].IsFilled, host, guest);
        Assert.True(host.SetSlotSetup(0, SlotKindNet.Human, tribe: 100, team: 0, colour: 0, playerIndex: 2));
        Assert.True(host.SetSlotSetup(1, SlotKindNet.Human, tribe: 100, team: 1, colour: 1, playerIndex: 1));
        Assert.True(host.SetSlotSetup(2, SlotKindNet.Ai, tribe: 100, team: 2, colour: 2, playerIndex: 0));
        Assert.True(host.SetSlotSetup(3, SlotKindNet.Closed, tribe: -1, team: -1, colour: -1, playerIndex: 1));
        Assert.True(host.SetGameIdAndBroadcast(Game));
        Until(() => guest.Description.GameId == Game && guest.Description.Slots[2].Kind == SlotKindNet.Ai, host, guest);
        return (host, guest);
    }

    static NetSessionOptions Options(string name, uint avatar) =>
        new() { Name = name, Guid = NetGuid.New(), PingSeconds = null, AvatarId = (int)avatar, LeaveTimeoutSeconds = 30 };

    static void Until(Func<bool> done, params NetSession[] sessions)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!done() && DateTime.UtcNow < deadline)
        {
            foreach (var s in sessions) s.Pump();
            Thread.Sleep(1);
        }
        Assert.True(done(), "the sessions did not get there in time");
    }

    static SimHost[] Running(NetSession host, NetSession guest)
    {
        Assert.True(host.StartLoading());
        Until(() => host.LoadingRequested && guest.LoadingRequested, host, guest);
        // a world without a map takes its players from Players
        var hosts = new[] { host, guest }.Select(s => new SimHost(
            new World(Catalog, s.BuildRoomSetup(new MapRef("test", "")) with { Map = null, Players = new[] { 1, 2 } }, new WorldInputs()),
            s, SimKit.Options() with { LocalPlayer = s.LocalPlayer })).ToArray();
        Until(() => host.State == NetSessionState.GameRunning && guest.State == NetSessionState.GameRunning, host, guest);
        return hosts;
    }

    static void Close(params IDisposable[] all) { foreach (var d in all) d.Dispose(); }

    static ChestOpened Opened(int player, uint number, int kind = Chest.RefereeContent) => new(new EntityId(5), player, kind, new MapPos(1, 1)) { ChestId = number };

    [Fact]
    public void TheDeclaredWinnerIsToldOnceWithItsSlotsAvatarAndTheMatchsSettings()
    {
        using var referee = new MockReferee();
        var (host, guest) = Room();
        using var client = referee.Login(Guest);
        var log = new List<string>();
        var match = new MatchReferee(guest, client, log.Add);

        // player 2 is the host, in slot 0
        match.Decided(2);
        Assert.True(match.Finished);
        referee.Until(() => referee.Told.Count == 1, client);
        var (id, fields) = referee.Told[0];
        Assert.Equal(TinCatRefereeClient.MsgFinishGame, id);
        var r = new LobbyBitReader(fields);
        Assert.Equal(Game, r.ReadUInt32());
        Assert.Equal(Map.Value.ToByteArray(), r.ReadBytes(16));
        Assert.Equal("120", r.ReadString());
        Assert.Equal(Host, r.ReadUInt32());

        // a view built again from the host's world declares its winner again: a save has no victory conditions
        match.Decided(2);
        match.Decided(1);
        referee.Settle();
        Assert.Single(referee.Told);
        Assert.Single(log);
        Close(guest, host);
    }

    [Fact]
    public void AWinnerWithoutASlotIsNotToldAndAComputersHasNoAvatar()
    {
        using var referee = new MockReferee();
        var (host, guest) = Room();
        using var client = referee.Login(Host);
        var match = new MatchReferee(host, client);
        match.Decided(5);
        match.Decided(0xff);
        match.Decided(-1);
        Assert.False(match.Finished);
        match.Decided(0);
        Assert.True(match.Finished);
        referee.Until(() => referee.Told.Count == 1, client);
        Assert.Equal(0u, WinnerOf(referee.Told[0]));

        // the closed slot before it holds the same position: the player's own slot is meant
        var d = host.Description;
        (d.Slots[1], d.Slots[3]) = (d.Slots[3], d.Slots[1]);
        Assert.Equal((SlotKindNet.Closed, 1), (d.Slots[1].Kind, (int)d.Slots[1].PlayerIndex));
        Assert.Equal(3, d.FindSlotByPlayerIndex(1));
        Close(guest, host);
    }

    static uint WinnerOf((ushort Id, byte[] Fields) finish)
    {
        var r = new LobbyBitReader(finish.Fields);
        r.ReadBytes(20);
        r.ReadString();
        return r.ReadUInt32();
    }

    [Fact]
    public void ANetworkMatchsChestIsClaimedOnceForTheHumanWhoOpenedIt()
    {
        using var referee = new MockReferee();
        var (host, guest) = Room();
        using var client = referee.Login(Guest);
        var match = new MatchReferee(guest, client);
        match.ChestOpened(Opened(2, 0, Chest.GoodsContent));      // goods are paid in the match
        match.ChestOpened(Opened(0, 11));                          // the computer player's
        match.ChestOpened(Opened(7, 12));                          // a player without a slot
        match.ChestOpened(Opened(2, 4711));                        // the host's: every machine claims it for the opener
        match.ChestOpened(Opened(2, 4711));                        // again in a world loaded from before it
        match.ChestOpened(Opened(1, 4712));
        referee.Until(() => referee.Told.Count >= 2, client);
        referee.Settle();
        Assert.Equal(2, referee.Told.Count);
        Assert.All(referee.Told, m => Assert.Equal(TinCatRefereeClient.MsgClaimChest, m.Id));
        Assert.Equal((Host, 4711u), ClaimOf(referee.Told[0]));
        Assert.Equal((Guest, 4712u), ClaimOf(referee.Told[1]));
        Close(guest, host);
    }

    static (uint Avatar, uint Chest) ClaimOf((ushort Id, byte[] Fields) claim)
    {
        var r = new LobbyBitReader(claim.Fields);
        Assert.Equal(Game, r.ReadUInt32());
        r.ReadBytes(16);
        return (r.ReadUInt32(), r.ReadUInt32());
    }

    [Fact]
    public void ALeaverWaitsForTheHostsAnswerThenForTheReferees()
    {
        using var referee = new MockReferee { Answers = false };
        var (host, guest) = Room();
        using var client = referee.Login(Guest);
        var running = Running(host, guest);
        var match = new MatchReferee(guest, client);
        var exit = new MatchExit(guest, match);

        // the host has not answered the leave: nothing is given up yet
        Assert.False(exit.Update());
        referee.Settle();
        Assert.Empty(referee.Told);

        // the host sends the leave with its next package
        for (int i = 0; i < 2_000 && !guest.LeaveCompleted; i++)
        {
            foreach (var h in running) h.Step(1);
            Thread.Sleep(1);
        }
        Assert.True(guest.LeaveCompleted);
        Assert.False(exit.Update());
        referee.Until(() => referee.Told.Count == 1, client);
        Assert.Equal(TinCatRefereeClient.MsgGiveUpGame, referee.Told[0].Id);
        Assert.False(exit.Update());

        // the answer for another game is not this one's
        referee.Answers = true;
        referee.AnswerGame = Game + 1;
        Assert.True(client.SendGiveUpGame(Game, Map.Value.ToByteArray()));
        referee.Until(() => referee.Told.Count == 2, client);
        for (int i = 0; i < 20; i++) { match.Pump(); Thread.Sleep(2); }
        Assert.False(exit.Update());
        referee.AnswerGame = 0;
        Assert.True(client.SendGiveUpGame(Game, Map.Value.ToByteArray()));
        referee.Until(() => match.GiveUpSettled, client);
        Assert.True(exit.Update());
        Close(guest, host);
    }

    [Fact]
    public void TheWaitForTheRefereeEndsByItselfAndASecondGivingUpIsNotSent()
    {
        using var referee = new MockReferee { Answers = false };
        var (host, guest) = Room();
        using var client = referee.Login(Host);
        Running(host, guest);
        double now = 100;
        var match = new MatchReferee(host, client);
        // the host's own leave is complete at once
        var exit = new MatchExit(host, match, () => now);
        Assert.False(exit.Update());
        now += MatchExit.AnswerSeconds - 0.1;
        Assert.False(exit.Update());
        now += 0.2;
        Assert.True(exit.Update());
        match.GiveUp();
        referee.Settle();
        Assert.Single(referee.Told);
        Close(guest, host);
    }

    /// <summary>
    /// The lobby closed the match for a player whose machine told it the winner: the way out, by the game menu as by the end dialog,
    /// gives nothing up and waits for no answer.
    /// </summary>
    [Fact]
    public void AMatchWhoseWinnerWasToldIsLeftWithoutAGivingUp()
    {
        using var referee = new MockReferee { Answers = false };
        var (host, guest) = Room();
        using var client = referee.Login(Host);
        Running(host, guest);
        var match = new MatchReferee(host, client);
        match.Decided(1);
        referee.Until(() => referee.Told.Count == 1, client);
        Assert.False(match.GiveUpSettled);
        double now = 0;
        Assert.True(new MatchExit(host, match, () => now).Update());
        referee.Settle();
        Assert.Equal(TinCatRefereeClient.MsgFinishGame, Assert.Single(referee.Told).Id);
        Close(guest, host);
    }

    [Fact]
    public void AMatchWhoseRefereeIsGoneGoesOnWithOneLineInTheLogAndIsLeftWithoutAWait()
    {
        var referee = new MockReferee();
        var (host, guest) = Room();
        using var client = referee.Login(Host);
        Running(host, guest);
        var log = new List<string>();
        var match = new MatchReferee(host, client, log.Add);
        match.Pump();
        Assert.Empty(log);
        referee.Dispose();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (log.Count == 0 && DateTime.UtcNow < deadline) { match.Pump(); Thread.Sleep(2); }
        for (int i = 0; i < 10; i++) match.Pump();
        match.Decided(2);
        match.ChestOpened(Opened(2, 5));
        Assert.Contains("the match goes on", Assert.Single(log));
        double now = 0;
        Assert.True(new MatchExit(host, match, () => now).Update());
        Close(guest, host);
    }

    [Fact]
    public void AMatchWithoutARefereeIsLeftOnceItsSessionLeft()
    {
        var (host, guest) = Room();
        Running(host, guest);
        double now = 0;
        var exit = new MatchExit(guest, null, () => now);
        Assert.False(exit.Update());
        // a host that does not answer, and a session nobody pumps any more
        now = 4;
        Assert.True(exit.Update());
        // a session that ended before
        Close(guest, host);
        Assert.True(new MatchExit(guest, null, () => now).Update());
    }

    [Fact]
    public void TheNextViewOfAMatchKeepsWhatWasTold()
    {
        using var referee = new MockReferee();
        var (host, guest) = Room();
        using var client = referee.Login(Guest);
        var first = new ActiveNetworkMatch(guest, client, null);
        Assert.NotNull(first.Report);
        var next = first.Carry(new ResyncLoad(1, Array.Empty<byte>(), default));
        Assert.Same(first.Report, next.Report);
        // the first view's end closes nothing of it
        first.Dispose();
        Assert.Equal(RefereeClientState.Ready, client.State);
        Assert.Null(new ActiveNetworkMatch(host, null, null).Report);
        Close(guest, host);
    }

    [Fact]
    public void ASlotThatChangesHandsKeepsNoAvatar()
    {
        var (host, guest) = Room();
        Assert.Equal(new[] { Host, Guest, 0u, 0u }, host.Description.Slots.Take(4).Select(s => s.AvatarId));
        Assert.True(host.SetSlotSetup(1, SlotKindNet.Ai, tribe: 100, team: 1, colour: 1, playerIndex: 1));
        Assert.Equal(0u, host.Description.Slots[1].AvatarId);
        Close(guest, host);
    }
}
