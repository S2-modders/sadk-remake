using Core.Game.Map;
using Core.Game.Settlers.Kernels;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The base of a mod's settler class that walks where it is told, turns under way and stops at once: a figure a player steers, a fighter
/// that closes in on something that moves, a dog at its master's heel. <see cref="NamedSettler.WalkTo"/> is the original's walk from
/// cell to cell, which goes to its end; <see cref="SteerTo(FinePos, int, int)"/> walks on the fine grid (four steps a cell) in straight lines from corner to
/// corner of the settlers' own way (<see cref="SettlerSystem.NextCorner"/>) and may be asked anew every tick.
/// <list type="bullet">
/// <item>The original's fine mover takes the steps (<c>Fine::UpdateStep</c> S 007740f0), at the original's speed over the ground and by
/// the match's <c>movement.stepSpeed</c> (<see cref="IStepSpeedRule"/>, which reads the settler from
/// <see cref="StepSpeedQuery.Walker"/> for a pace of its own). A pace at which a step takes less than a tick takes several a tick.</item>
/// <item>It turns and stops at <see cref="Stop"/>: a step less than half done is taken in the new direction instead, as far as it is done; any other
/// is finished first, a tick or two.</item>
/// <item>Its <see cref="Settler.Cell"/> is the cell it stands nearest to.</item>
/// </list>
/// The way, the leg and the pace are saved, loaded and compared between the machines as the class's own members are.
/// <code><![CDATA[
/// public sealed class Hound(SettlerInit init) : SteeredSettler(init)
/// {
///     static readonly ModState Following = new("hounds.following");
///     [Saved] public EntityId Master = EntityId.None;
///
///     protected override void UpdateState(int state)
///     {
///         if (System.ById(Master) is not { } master) GoHome();
///         else if (HexGrid.Distance(Stop, master.FinePos) <= 4) Halt(SettlerStates.Ready);
///         else SteerTo(master.FinePos, Following, slack: 2);
///     }
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.5")]
public abstract class SteeredSettler : NamedSettler
{
    // the most steps a tick a fast pace is split into
    const int MostPasses = 8;

    // the steps kept loaded beyond the one under way, and how many more are loaded at once
    int LeastLoaded => Math.Max(2, passes);
    int Loaded => LeastLoaded + 3;

    // where the walk leads, the leg under way, and the state that stands for the walk
    [Saved] FinePos goal = Nowhere, legFrom = Nowhere, legTo = Nowhere;
    // the walk ends with the step under way because it was told to stop
    [Saved] bool stopping;
    // how often the mover runs in a tick for the step under way
    [Saved] int passes = 1;

    static FinePos Nowhere => new(-1, -1);

    /// <summary>
    /// The settler, made by its class (<see cref="ISettlerClass.Create"/>) with what the system passes.
    /// </summary>
    protected SteeredSettler(SettlerInit init) : base(init)
    {
        var rule = Movement.StepSpeed;
        Movement.StepSpeed = (fine, slope, speed) =>
        {
            if (rule is not null) (slope, speed) = rule(fine, slope, speed);
            passes = 1;
            if (!fine) return (slope, speed);
            // the mover takes one step a tick at most: a step of less than a tick is split over several runs of the mover
            float rate = StepRate.Fine(1, slope, speed);
            if (rate > 1f) passes = Math.Min((int)MathF.Ceiling(rate), MostPasses);
            return (slope, speed / passes);
        };
    }

    // a fine walk runs, as steering starts them (a WalkTo runs between cells)
    bool Steers => IsWalking && Movement.Fine.Moving;

    // the step under way is less than half done: it may be taken in another direction instead
    bool TurnsNow => Movement.Interpolator.Progress < 0.5f;

    /// <summary>
    /// Where the step under way leads; where it stands while it takes none.
    /// </summary>
    public FinePos StepEnd => Steers ? MapGrid.Of(Movement.Fine.RequestedPos) : FinePos;

    /// <summary>
    /// The place it can stop or turn at now: where it stands, or the end of the step under way when that is at least half done.
    /// </summary>
    public FinePos Stop => Steers && !TurnsNow ? StepEnd : FinePos;

    /// <summary>
    /// Where it is on the way to (<see cref="SteerTo(FinePos, int, int)"/>), or about to stop (<see cref="Halt"/>); null while it does not steer.
    /// </summary>
    public FinePos? SteersTo => Steers ? goal : null;

    /// <summary>
    /// It was told to stop (<see cref="Halt"/>, or <see cref="SteerTo(FinePos, int, int)"/> to where it can stop now) and only finishes its
    /// step: it will stand at <see cref="StepEnd"/>. So a class that keeps its settlers apart counts that place as taken.
    /// </summary>
    public bool Stopping => Steers && stopping;

    /// <summary>
    /// The straight leg under way, from corner to corner; null while it does not steer.
    /// </summary>
    public (FinePos From, FinePos To)? Leg => Steers ? (legFrom, legTo) : null;

    /// <summary>
    /// Walks to a place of the fine grid (<see cref="HexGrid.SampleVertex"/> for a cell's middle) in <paramref name="state"/>, turning
    /// there from a walk under way. Asked again with the same goal it goes on, so a class may call it every tick; with a
    /// <paramref name="slack"/> of so many fine steps a goal that moved no farther from the last one does not turn the walk (a target that
    /// moves a little). At the goal it stands (<see cref="NamedSettler.IsWalking"/> false). False, the walk under way left as it is, when
    /// no way leads there.
    /// </summary>
    protected bool SteerTo(FinePos place, int state, int slack = 0)
    {
        stopping = false;
        // a walk over the cells is none of its own: it starts anew from where it stands
        if (IsWalking && !Movement.Fine.Moving) Movement.Abort();
        if (IsWalking)
        {
            var end = StepEnd;
            if (legTo != end && HexGrid.Distance(place, goal) <= slack)
            {
                if (Movement.Fine.Path.Index <= LeastLoaded) LoadSteps(end);
                return true;
            }
            // the last step of the way
            if (legTo == end && goal == end && place == end) return true;
        }
        var at = Stop;
        if (place == at)
        {
            goal = place;
            Halt(state);
            return true;
        }
        if (System.NextCorner(at, place) is not { } corner) return false;
        goal = place;
        legFrom = at;
        legTo = corner;
        if (!LookAt.IsNone) ClearLookAt();
        State = state;
        if (IsWalking && !TurnsNow) LoadSteps(at);
        else
        {
            var steps = Movement.Interpolator;
            float done = IsWalking ? steps.Progress : 0f;
            // a walk begun over a running one would keep that one's steps
            Movement.Fine.Path.Reset();
            Movement.MoveToFinePos(MapGrid.Of(System.AlongLine(at, corner, Loaded)));
            steps.Restore(done, 0f, steps.StepRate);
        }
        OnTurned(at, corner);
        return true;
    }

    /// <summary>
    /// The same to the middle of a cell.
    /// </summary>
    protected bool SteerTo(MapPos cell, int state, int slack = 0) => SteerTo(HexGrid.SampleVertex(cell), state, slack);

    /// <summary>
    /// Stops the walk where it can (<see cref="Stop"/>). True once it stands, in <paramref name="state"/> when it walked until now; a
    /// settler that stands already keeps its state. False while a step is finished first: ask again the next tick.
    /// </summary>
    protected bool Halt(int state)
    {
        if (!IsWalking) return true;
        if (!Movement.Fine.Moving || TurnsNow)
        {
            Movement.Abort();
            State = state;
            return true;
        }
        goal = StepEnd;
        stopping = true;
        Movement.Fine.Path.Reset();
        return false;
    }

    /// <summary>
    /// It walks off along a new straight leg, from <paramref name="from"/> to <paramref name="to"/>: the moment to announce it with an
    /// event of the mod's own, for a figure drawn along the line instead of the fine grid's steps.
    /// </summary>
    protected virtual void OnTurned(FinePos from, FinePos to) { }

    // the leg's next steps into the mover, from where the step under way leads
    void LoadSteps(FinePos from)
    {
        var path = Movement.Fine.Path;
        path.Reset();
        path.SetTarget(Movement.World.Grid, MapGrid.Of(from), MapGrid.Of(System.AlongLine(legFrom, legTo, HexGrid.Distance(legFrom, from) + Loaded)));
    }

    // after the mover's step of the tick: the further ones of a fast pace, and the cell it stands nearest to (the mover's is the one whose
    // square it stands in, up to a cell off)
    private protected override void BeforeState()
    {
        if (!Movement.Fine.Moving) return;
        for (int i = passes; i > 1 && IsWalking; i--) Movement.Update();
        var map = System.World.System<MapSystem>();
        Movement.Cell = MapGrid.Of(HexGrid.NearestCell(FinePos, map.Width, map.Height));
    }
}
