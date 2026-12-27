using System.Diagnostics;
using Core.Game.Chests;
using Sadk.Engine.Simulation;
using Sadk.Net.Lobby;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// What a running lobby match tells the referee (docs/remake/multiplayer.md §10): the declared winner (<c>FinishGame</c> 0xDC0,
/// S 00535990), a player who gives up (<c>GiveUpGame</c> 0xDD4, S 00600760) and an opened chest of a network match
/// (<c>ClaimChest</c> 0xDAC, S 00782a60). The lobby pays by them; the referee's answers change nothing in the match
/// (<c>ClaimChestResult</c> S 0047a160 has no subscriber in the original).
/// <para>
/// One per match, for as long as the match lasts: a view built again from the host's world (a resync, a way back after a lost
/// connection, a save loaded into the match) gets the same one (<see cref="ActiveNetworkMatch.Carry"/>). The winner is declared
/// again in such a world, since a save keeps no victory conditions, and a chest may open again, so what was told is remembered here
/// and each thing is told once.
/// </para>
/// <para>
/// A connection to the referee that ends is said once in the log; the match goes on, and what it would still tell is lost, as in the
/// original (<c>LobbyMessage</c>s to a closed connection are dropped). There is none in a LAN match, offline and in a replay.
/// </para>
/// </summary>
public sealed class MatchReferee
{
    readonly NetSession session;
    readonly TinCatRefereeClient client;
    readonly Action<string> log;
    readonly uint gameId;
    readonly byte[] mapGuid;
    readonly HashSet<uint> claimed = new();
    bool gaveUp, answered, goneTold;

    /// <param name="session">the match's session, its description complete (the match is about to load)</param>
    /// <param name="client">the connection the match was registered over</param>
    /// <param name="log">a line of the match's log</param>
    public MatchReferee(NetSession session, TinCatRefereeClient client, Action<string>? log = null)
    {
        this.session = session;
        this.client = client;
        this.log = log ?? (_ => { });
        var d = session.Description;
        gameId = d.GameId;
        mapGuid = d.MapGuid.Value.ToByteArray();
        client.GiveUpAcknowledged += OnGiveUpAnswer;
        client.FinishGameResult += (game, result) => this.log($"the referee closed game {game} (result {result})");
        client.ClaimChestResult += (avatar, chest, _) => this.log(avatar == 0
            ? $"the referee gave chest {chest} to nobody"
            : $"the referee gave chest {chest} to avatar {avatar}");
    }

    /// <summary>
    /// Registers a match that is about to start (<c>OnRefereeLoginSuccess_RegisterGame</c> S 00432240: <c>RegisterGame</c> 0xDB6), from
    /// every player's machine once its referee login succeeded: the game's id, map and settings, the wager, the number of computer
    /// players and the avatars of the first six slots, which is all the message has room for; the humans of a seventh and eighth slot
    /// play without being named.
    /// </summary>
    public static bool Register(TinCatRefereeClient client, SessionDescription d)
    {
        Span<uint> avatars = stackalloc uint[6];
        for (int i = 0; i < avatars.Length && i < d.Slots.Length; i++) avatars[i] = d.Slots[i].AvatarId;
        return client.RegisterGame(d.GameId, d.MapGuid.Value.ToByteArray(), d.MapName, d.SettingsDigits(), d.RankedGame != 0, d.Wager,
            (byte)d.Slots.Count(s => s.Kind == SlotKindNet.Ai), avatars);
    }

    /// <summary>
    /// The match's winner was told: the lobby has closed this player's match by it, so leaving afterwards gives nothing up
    /// (<see cref="GiveUp"/>).
    /// </summary>
    public bool Finished { get; private set; }

    /// <summary>
    /// Nothing is waited for any more after <see cref="GiveUp"/>: the referee answered, there was nothing to give up, or its
    /// connection is gone.
    /// </summary>
    public bool GiveUpSettled => answered || client.State != RefereeClientState.Ready;

    /// <summary>
    /// Once per frame, on the main thread: the referee's answers taken, a connection that ended said once.
    /// </summary>
    public void Pump()
    {
        client.Pump();
        if (goneTold || client.State == RefereeClientState.Ready) return;
        goneTold = true;
        log($"the referee's connection ended ({client.LastError ?? "closed"}): the match goes on, the lobby hears no more of it");
    }

    /// <summary>
    /// Tells what a view's events say, until the result is disposed: <see cref="MatchDecided"/> (S 00535990) and
    /// <see cref="ChestOpened(Chests.ChestOpened)"/> (S 00782a60).
    /// </summary>
    public IDisposable Listen(MatchEvents events) =>
        Undo.All(events.On<MatchDecided>(e => Decided(e.Declared)), events.On<ChestOpened>(ChestOpened));

    /// <summary>
    /// <c>VictoryConditions::DeclareWinner</c> S 00535990, its lobby branch: the avatar of the declared winner's slot, with the match's
    /// settings; every player's machine tells it. A computer player's slot has no avatar (0). A winner without a slot is not told.
    /// </summary>
    public void Decided(int winner)
    {
        if (Finished) return;
        var d = session.Description;
        int slot = d.FindSlotByPlayerIndex(winner);
        if (slot < 0) return;
        Finished = true;
        if (client.SendFinishGame(gameId, mapGuid, d.SettingsDigits(), d.Slots[slot].AvatarId))
            log($"told the referee the winner of game {gameId}: avatar {d.Slots[slot].AvatarId}");
    }

    /// <summary>
    /// <c>Referee_OnChestOpened_SendClaimChest</c> S 00782a60, the chest system's observer: a network match's chest
    /// (<see cref="Chest.RefereeContent"/>) that a human player opened, by its number and the avatar of the opener's slot. Every
    /// player's machine claims it for the opener; the referee gives it once.
    /// </summary>
    public void ChestOpened(ChestOpened e)
    {
        if (e.ContentKind != Chest.RefereeContent) return;
        var d = session.Description;
        int slot = d.FindSlotByPlayerIndex(e.Player);
        // the original asks the player's kind (Player +0x8, 1 a computer's): the slot's says the same
        if (slot < 0 || d.Slots[slot].Kind != SlotKindNet.Human) return;
        if (!claimed.Add(e.ChestId)) return;
        if (client.SendClaimChest(gameId, mapGuid, d.Slots[slot].AvatarId, e.ChestId))
            log($"claimed chest {e.ChestId} at the referee for avatar {d.Slots[slot].AvatarId}");
    }

    /// <summary>
    /// <c>Requester::SendGiveUpGame</c> S 00600760: this player leaves the match; the answer settles it
    /// (<see cref="GiveUpSettled"/>). Told once: the original sends it again with every frame until the answer comes
    /// [original-bug] S 006009b0. After the winner was told (<see cref="Finished"/>) there is nothing to give up and nothing to wait
    /// for; the original asks for no such thing (<c>ExecuteConfirmed</c> S 006008b0) and gives a decided match up as well, which the
    /// lobby passes over.
    /// </summary>
    public void GiveUp()
    {
        if (gaveUp) return;
        gaveUp = true;
        if (Finished) { answered = true; return; }
        if (client.SendGiveUpGame(gameId, mapGuid)) log($"gave up game {gameId} at the referee");
    }

    // S 006005c0 (result 0) and S 00600690 (a refusal): both leave when the answer names the session's game
    void OnGiveUpAnswer(uint game, uint result)
    {
        if (game != gameId) return;
        answered = true;
        log($"the referee took the giving up (result {result})");
    }
}

/// <summary>
/// The way out of a network match (<c>Requester::Update</c> S 006009b0, state 1, and <c>ExecuteConfirmed</c> S 006008b0): the
/// session's leave goes out (<see cref="NetSession.Leave"/>, <c>SendEventUserLeave</c> S 00409240) and its completion is waited for,
/// then the giving up is told to the referee and its answer waited for. <see cref="Update"/> once per frame until it is true; then
/// the match may be closed.
/// <para>
/// Both waits end by themselves: the leave after the session's own 3 s, the referee's answer after <see cref="AnswerSeconds"/>.
/// The original waits for the answer without an end [original-bug] S 00600760: a referee that does not answer holds the player in
/// <c>!Finalizing...</c>.
/// </para>
/// </summary>
public sealed class MatchExit
{
    /// <summary>
    /// How long the referee's answer is waited for, in seconds (the remake's; as long as the session's leave).
    /// </summary>
    public const double AnswerSeconds = 3;

    // the session's own time for its leave (NetSessionOptions.LeaveTimeoutSeconds) and a little: a session that is no longer
    // pumped does not see its own time pass
    const double LeaveSeconds = 3.5;

    enum Step { Leaving, GivingUp, Out }

    readonly NetSession session;
    readonly MatchReferee? referee;
    readonly Func<double> clock;
    Step step = Step.Leaving;
    double deadline;

    /// <param name="session">the match's session</param>
    /// <param name="referee">the referee the giving up is told to; null in a LAN match and when nothing is given up</param>
    /// <param name="clock">seconds, for the waits</param>
    public MatchExit(NetSession session, MatchReferee? referee, Func<double>? clock = null)
    {
        this.session = session;
        this.referee = referee;
        this.clock = clock ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        deadline = this.clock() + LeaveSeconds;
        session.Leave();
    }

    /// <summary>
    /// One frame of the leaving; true once the match may be closed.
    /// </summary>
    public bool Update()
    {
        if (step == Step.Leaving)
        {
            if (session.IsInGame && !session.LeaveCompleted && clock() < deadline) return false;
            if (referee is null) step = Step.Out;
            else
            {
                referee.GiveUp();
                deadline = clock() + AnswerSeconds;
                step = Step.GivingUp;
            }
        }
        if (step == Step.GivingUp)
        {
            if (!referee!.GiveUpSettled && clock() < deadline) return false;
            step = Step.Out;
        }
        return true;
    }
}
