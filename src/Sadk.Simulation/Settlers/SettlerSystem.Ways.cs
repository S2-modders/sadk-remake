using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// Ways over the open ground for a mod's own walkers (<see cref="SteeredSettler"/>): the free walkers' path search asked for its cells,
/// and straight lines on the fine grid. A remake addition over the original's search.
/// </para>
/// </remarks>
public sealed partial class SettlerSystem
{
    // the cells of the last search and of the last line: scratch of one question, empty between two
    readonly List<GridCell> found = new();
    readonly List<MapPos> line = new();

    /// <summary>
    /// The way a settler takes over the open ground (<c>NMovement::FreePath::FindPath</c> S 00775170), its cells from
    /// <paramref name="from"/> to <paramref name="to"/> with both ends into <paramref name="way"/>, which it clears first; false with an
    /// empty list when none leads there. The way from a cell to itself is that cell.
    /// <para>
    /// A step of the tick, not a question: among equally short ways the original draws (<see cref="World.Random"/>), so it is called
    /// from a system, a settler or a command's <c>Execute</c>, never from a rule or a <c>Validate</c>.
    /// </para>
    /// </summary>
    [ModApi(Since = "0.5")]
    public bool FindWay(MapPos from, MapPos to, List<MapPos> way)
    {
        way.Clear();
        if (from == to)
        {
            way.Add(to);
            return true;
        }
        found.Clear();
        if (!Walk.FreePaths.FindPath(MapGrid.Of(from), MapGrid.Of(to), false, found)) return false;
        // the search stores the target first
        for (int i = found.Count - 1; i >= 0; i--) way.Add(MapGrid.Of(found[i]));
        return true;
    }

    /// <summary>
    /// Whether the straight line between two places of the fine grid can be walked: every place of it is walkable
    /// (<see cref="MapSystem.IsWalkable(FinePos)"/>), the ones in the cell of <paramref name="from"/> aside, so that a settler put onto
    /// a blocked cell gets away. A question: it changes and draws nothing.
    /// </summary>
    [ModApi(Since = "0.5")]
    public bool IsStraightWay(FinePos from, FinePos to)
    {
        var map = World.System<MapSystem>();
        var start = HexGrid.NearestCell(from, map.Width, map.Height);
        LineOf(from, to);
        foreach (var p in line)
        {
            var place = new FinePos(p.X, p.Y);
            if (!map.IsWalkable(place) && HexGrid.NearestCell(place, map.Width, map.Height) != start) return false;
        }
        return true;
    }

    /// <summary>
    /// The next corner on the way from one place of the fine grid to another: <paramref name="goal"/> itself while the straight line to
    /// it can be walked (<see cref="IsStraightWay"/>) or both lie in one cell, else the farthest cell of the settlers' own way
    /// (<see cref="FindWay"/>) that a straight line reaches. Null when no way leads there. A step of the tick as
    /// <see cref="FindWay"/> is.
    /// </summary>
    [ModApi(Since = "0.5")]
    public FinePos? NextCorner(FinePos from, FinePos goal)
    {
        var map = World.System<MapSystem>();
        MapPos start = HexGrid.NearestCell(from, map.Width, map.Height), end = HexGrid.NearestCell(goal, map.Width, map.Height);
        if (start == end || IsStraightWay(from, goal)) return goal;
        found.Clear();
        if (!Walk.FreePaths.FindPath(MapGrid.Of(start), MapGrid.Of(end), false, found) || found.Count < 2) return null;
        // the cell so many steps ahead: the search stores the target first
        FinePos Ahead(int steps) => HexGrid.SampleVertex(MapGrid.Of(found[found.Count - 1 - steps]));
        // doubling steps while the line is clear, then halving between the last clear one and the first that is not
        int last = found.Count - 1, near = 1, far = 2;
        while (far <= last && IsStraightWay(from, Ahead(far))) (near, far) = (far, far * 2);
        far = Math.Min(far, last + 1);
        while (far - near > 1)
        {
            int middle = (near + far) / 2;
            if (IsStraightWay(from, Ahead(middle))) near = middle;
            else far = middle;
        }
        return Ahead(near);
    }

    /// <summary>
    /// The place so many fine steps along the straight line from one place to another, or the end when the line is shorter.
    /// </summary>
    internal FinePos AlongLine(FinePos from, FinePos to, int steps)
    {
        LineOf(from, to);
        var p = line[Math.Min(steps, line.Count - 1)];
        return new(p.X, p.Y);
    }

    // the fine grid has the cells' geometry, so its lines are the cells'
    void LineOf(FinePos from, FinePos to) => HexGrid.Line(new(from.X, from.Y), new(to.X, to.Y), line);
}
