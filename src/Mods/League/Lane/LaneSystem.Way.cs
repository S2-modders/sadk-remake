using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// Where the lane's walkers (<see cref="LaneWalker"/>) walk and stand on the fine grid: the corners of a way, the straight line between
/// two, the place to fight from.
/// </summary>
public sealed partial class LaneSystem
{
    MapSystem Ground => World.System<MapSystem>();

    /// <summary>
    /// The cell a place is nearest to.
    /// </summary>
    public MapPos CellAt(FinePos place) => HexGrid.NearestCell(place, Ground.Width, Ground.Height);

    /// <summary>
    /// The place of a wave's soldier beside the others around a way point: the point itself for the first, then the places
    /// <see cref="FileSteps"/> away from it in the six directions, then twice as far. The point where one cannot stand there.
    /// </summary>
    public FinePos InFile(MapPos point, int place)
    {
        var middle = HexGrid.SampleVertex(point);
        if (place <= 0) return middle;
        var at = HexGrid.Step(middle, (place - 1) % HexGrid.Directions, FileSteps * (1 + (place - 1) / HexGrid.Directions));
        return Ground.IsWalkable(at) ? at : middle;
    }

    /// <summary>
    /// The room between the soldiers of a wave on the march, in fine steps.
    /// </summary>
    public const int FileSteps = 3;
}
