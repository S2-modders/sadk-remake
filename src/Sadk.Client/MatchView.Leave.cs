using Sadk.Session.Net;

namespace Core.Game.Rendering;

/// <remarks>
/// The way out of a network match and the referee's connection while it runs (docs/remake/multiplayer.md §10).
/// </remarks>
public sealed partial class MatchView
{
    Lobby.MatchExit? exit;
    Action? afterExit;

    /// <summary>
    /// Leaves the match and then runs <paramref name="then"/> (the main screen, the program's end): at once offline; in a network match
    /// after the session's leave and, with <paramref name="givesUp"/> in a lobby match, the giving up at the referee
    /// (<see cref="Lobby.MatchExit"/>). A machine that only watches gives nothing up. A second call while the first one runs does
    /// nothing. From the first call on the session brings this view no other world to be built again from
    /// (<see cref="NetSession.ResyncWanted"/>, <see cref="NetSession.MatchLoadWanted"/>), so the leaving always ends.
    /// </summary>
    public void LeaveMatch(bool givesUp, Action then)
    {
        if (netSession is null) { then(); return; }
        if (exit is not null) return;
        var referee = givesUp && seat.Plays ? network?.Report : null;
        if (resyncAsked || matchLoadAsked)
        {
            // confirmed in the frame after the match was asked for again from another world: this view goes with that intent and
            // would take the leaving with it, so the way out follows the intent in the queue; the match's end leaves the session
            referee?.GiveUp();
            then();
            return;
        }
        afterExit = then;
        exit = new Lobby.MatchExit(netSession, referee);
    }

    /// <summary>
    /// Leaves through the end dialog: the match as in <see cref="LeaveMatch"/>, given up unless its end was told to the referee
    /// (<see cref="Lobby.MatchReferee.GiveUp"/>). The original leaves without a word (<c>LeaveMatchToMainMenu</c> S 0061fea0), so a
    /// player eliminated while the others play on gets nothing for the match [original-bug] S 0061fea0.
    /// </summary>
    public void LeaveEndedMatch(Action then) => LeaveMatch(givesUp: true, then);

    // once per frame: the referee's answers, then the leaving
    void PumpLeave()
    {
        network?.Report?.Pump();
        if (exit is null || !exit.Update()) return;
        exit = null;
        var then = afterExit;
        afterExit = null;
        then?.Invoke();
    }
}
