using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// Room between the lane's units, on the fine grid (<see cref="FineSteps"/> a cell): where each stands, or will stand and fight,
/// so that nobody ends up inside anybody.
/// </summary>
public sealed partial class LaneSystem
{
    /// <summary>
    /// The fine grid's steps from one cell's centre to the next one's.
    /// </summary>
    public const int FineSteps = 4;

    /// <summary>
    /// The room a unit keeps to the next one where it stops, in fine steps: half a cell, two figures' width. It is also how near
    /// two that fight at close quarters come to each other; a cell apart they would strike at air.
    /// </summary>
    public const int Room = 2;

    /// <summary>
    /// Where a unit is now on the fine grid. A walk over the cells is followed within its step, which
    /// <c>Settler.FinePos</c> is not: that is the centre of the cell it left.
    /// </summary>
    public static FinePos PlaceOf(LaneUnit unit)
    {
        var m = unit.Motion;
        if (!m.Moving || (m.Flags & MotionFlags.FineMode) != 0) return unit.FinePos;
        int steps = Math.Clamp((int)(m.Progress * FineSteps + 0.5f), 0, HexGrid.Distance(m.From, m.To));
        return HexGrid.Step(m.From, HexGrid.DirectionTo(m.From, m.To), steps);
    }

    /// <summary>
    /// The places the other lane units take: where they stand, or where they walk to fight (<see cref="LaneWalker.TakenPlace"/>).
    /// </summary>
    public List<FinePos> TakenPlaces(LaneUnit except)
    {
        var taken = new List<FinePos>();
        foreach (var u in Units)
            if (u != except && (u is LaneWalker w ? w.TakenPlace : u.FinePos) is { } place) taken.Add(place);
        return taken;
    }

    /// <summary>
    /// Whether a place is at least <see cref="Room"/> from every one of <paramref name="taken"/>.
    /// </summary>
    public static bool IsFree(FinePos place, List<FinePos> taken)
    {
        foreach (var t in taken)
            if (HexGrid.Distance(t, place) < Room) return false;
        return true;
    }

    /// <summary>
    /// Whether another lane unit stands on the cell, too near to its middle, or is on its way there to fight.
    /// </summary>
    public bool IsHeld(MapPos cell, LaneUnit except) => !IsFree(HexGrid.SampleVertex(cell), TakenPlaces(except));

    /// <summary>
    /// Where a unit goes to strike an aim: the free place nearest to <paramref name="from"/> from which it reaches it, in the row
    /// nearest to the aim that has one. One that shoots goes towards its aim (that place is no free one: it stops on the way, in
    /// reach) and only looks around when it has no room there. Null when every place in reach is taken.
    /// </summary>
    public FinePos? PlaceToFight(LaneAim aim, FinePos from, int range, List<FinePos> taken)
    {
        int reach = aim.Reach(range);
        bool here = aim.FineDistance(from) <= reach;
        if (range > 1)
            return here ? Nearest(HexGrid.Spiral(from, 2 * FineSteps)) : aim.Unit is { } far ? PlaceOf(far) : Nearest(CellsAround(range).Select(HexGrid.SampleVertex));
        for (int row = aim.Near(range); row <= reach; row++)
        {
            // the row around a building is made of those around the cells of its site
            var places = aim.Unit is { } unit ? HexGrid.Ring(PlaceOf(unit), row) : aim.Cells.SelectMany(c => HexGrid.Ring(HexGrid.SampleVertex(c), row)).Where(p => aim.FineDistance(p) == row);
            if (Nearest(places) is { } place) return place;
        }
        return null;

        IEnumerable<MapPos> CellsAround(int cells) => HexGrid.Spiral(aim.Building!.Cell, cells + FineSteps).Where(c => aim.Distance(c) <= cells);

        FinePos? Nearest(IEnumerable<FinePos> places)
        {
            FinePos? best = null;
            int least = int.MaxValue;
            foreach (var p in places)
                if (HexGrid.Distance(p, from) is var d && d < least && IsFree(p, taken) && aim.FineDistance(p) <= reach && Ground.IsWalkable(p)) (best, least) = (p, d);
            return best;
        }
    }
}
