using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// A lane unit that walks and fights: a wave's soldier, a hero. It is steered over the fine grid (<see cref="LaneSystem.FineSteps"/>
/// steps a cell; <see cref="SteeredSettler"/>), so a hero turns within two ticks of an order, at a pace of its own
/// (<see cref="LanePace"/>), and keeps its room from the others where it fights.
/// <para>
/// A class derived from it walks with <see cref="Toward"/> and stops with <see cref="Halt()"/>.
/// </para>
/// </summary>
public abstract class LaneWalker(SettlerInit init) : LaneUnit(init)
{
    // a target that moves no farther than this many fine steps does not turn the walk
    const int SameGoal = 1;

    // the walk's end is a place it takes: one to fight from
    [Saved] bool takesPlace;

    /// <summary>
    /// The states of the class while it stands and while it walks.
    /// </summary>
    protected abstract int StandingState { get; }

    /// <inheritdoc cref="StandingState"/>
    protected abstract int WalkingState { get; }

    /// <summary>
    /// The slowest it walks, in percent: a step of speed 0 would never end.
    /// </summary>
    protected virtual int SlowestPercent => LaneSystem.SlowestPercent;

    /// <summary>
    /// How fast it walks now, in percent of a settler (<see cref="LanePace"/> asks at every step's start).
    /// </summary>
    public int PacePercent => Math.Max(SlowestPercent, SpeedPercent);

    /// <summary>
    /// The lane it walks on.
    /// </summary>
    protected LaneSystem Lane => System.World.System<LaneSystem>();

    // the place it goes to and has taken: to fight there, or where it is about to stop
    FinePos? TakenOnTheWay => takesPlace || Stopping ? SteersTo : null;

    /// <summary>
    /// The place it takes from others: where it stands, or where it walks to fight or is about to stop; none while it
    /// only passes.
    /// </summary>
    public FinePos? TakenPlace => !IsWalking ? FinePos : TakenOnTheWay;

    /// <summary>
    /// Sets the unit down on a cell at once (a leap, a recall): the walk under way ends.
    /// </summary>
    public void PutAt(MapPos cell)
    {
        PlaceAt(cell);
        if (State == WalkingState) State = StandingState;
    }

    /// <summary>
    /// The same on a place of the fine grid.
    /// </summary>
    public void PutAtPlace(FinePos place)
    {
        PlaceAt(place);
        if (State == WalkingState) State = StandingState;
    }

    /// <summary>
    /// Walks to the place, which it takes from others when it goes there <paramref name="toFight"/>; false when no way leads there.
    /// Rooted it stands.
    /// </summary>
    protected bool Toward(FinePos goal, bool toFight = false)
    {
        takesPlace = toFight;
        if (System.World.Tick < RootedUntilTick)
        {
            Halt();
            return true;
        }
        if (!SteerTo(goal, WalkingState, SameGoal)) return false;
        // it is there already
        if (!IsWalking && State == WalkingState) State = StandingState;
        return true;
    }

    /// <summary>
    /// Told of every leg of its way, for the figure on the screen, which walks it in a straight line.
    /// </summary>
    protected override void OnTurned(FinePos from, FinePos to) => System.World.Emit(new UnitHeads(Id, from, to));

    /// <summary>
    /// Stops where it can (<see cref="SteeredSettler.Stop"/>); true once it stands.
    /// </summary>
    protected bool Halt() => Halt(StandingState);

    /// <summary>
    /// How closing in on an aim stands: on the way, standing in reach with room to strike, standing and waiting since all places are
    /// taken, or no way leads there.
    /// </summary>
    protected enum Closing { Walks, Stands, Waits, NoWay }

    /// <summary>
    /// A tick of closing in on an aim with an attack of a range in cells: to a free place in reach of it
    /// (<see cref="LaneSystem.PlaceToFight"/>), which it takes, so the next one chooses another.
    /// </summary>
    protected Closing CloseIn(LaneAim aim, int range)
    {
        var at = Stop;
        var taken = Lane.TakenPlaces(this);
        int distance = aim.FineDistance(at), reach = aim.Reach(range);
        // one that walks goes on to its place unless it is near enough already; one that stands strikes from where it reaches
        if (distance <= (IsWalking ? aim.Near(range) : reach) && LaneSystem.IsFree(at, taken)) return Halt() ? Closing.Stands : Closing.Walks;
        // the place it goes to still serves
        if (TakenOnTheWay is { } held && aim.FineDistance(held) <= reach && LaneSystem.IsFree(held, taken)) return Toward(held, true) ? Closing.Walks : Closing.NoWay;
        if (Lane.PlaceToFight(aim, at, range, taken) is { } place)
            return place == at ? Halt() ? Closing.Stands : Closing.Walks : Toward(place, aim.FineDistance(place) <= reach && LaneSystem.IsFree(place, taken)) ? Closing.Walks : Closing.NoWay;
        // no room: it stays behind the others, or strikes from where it is when it got in between
        if (distance <= reach) return Halt() ? Closing.Stands : Closing.Walks;
        if (distance <= reach + LaneSystem.Room + 1) return Halt() ? Closing.Waits : Closing.Walks;
        return Toward(aim.Unit is { } unit ? LaneSystem.PlaceOf(unit) : HexGrid.SampleVertex(aim.Cells.MinBy(c => HexGrid.Distance(HexGrid.SampleVertex(c), at)))) ? Closing.Walks : Closing.NoWay;
    }
}

/// <summary>
/// The pace of the lane's units: their own percentage of the base game's step (<c>movement.stepSpeed</c>), whatever other rules made of it.
/// </summary>
[SlotImplementation]
public sealed class LanePace(IStepSpeedRule below) : StepSpeedLayer(below)
{
    public override StepSpeed Step(in StepSpeedQuery query)
    {
        var step = base.Step(query);
        return query.Walker is LaneWalker unit ? step with { Speed = step.Speed * (unit.PacePercent / 100f) } : step;
    }
}
