using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <remarks>
/// <para>
/// What the presentation reads of the map's info record and asks of the building placement (sim-boundary.md §6.1).
/// </para>
/// </remarks>
public sealed partial class MapSystem : IMapInfoView, IBuildingPlacementQueries
{
    string IMapInfoView.Name => Info.Name;

    IReadOnlyList<MapPos> IMapInfoView.StartPositions => Info.StartPositions;
    int IMapInfoView.MapType => Info.MapType;

    MapPos? IMapInfoView.StartOf(int slot) =>
        slot < 0 || slot >= Info.StartPositions.Count ? null
        : World.TryGetSystem<Village.VillageSystem>(out var village) && village.MapHeadquarters(slot) is { } headquarters ? headquarters
        : Info.StartPositions[slot];

    bool IBuildingPlacementQueries.CanPlaceBuildingTypeAt(int player, BuildingDef type, MapPos cell) =>
        Query.CanPlaceBuildingTypeAt(type, cell, player);

    bool IBuildingPlacementQueries.PlacementRulesAllow(int player, BuildingDef type, MapPos cell) =>
        PlacementRules.Allow(World, type, cell, player);

    /// <summary>
    /// Whether a settler walking freely can stand on a cell (<c>NMap::AStar::GetStepCost</c> S 00676840 over the grid bits,
    /// <see cref="MapGrid.IsWalkable"/>): inside the map, no water, no cliff, not blocked by an object or a building's site. Streets and
    /// flags do not block. A question only: it changes nothing and draws nothing, so a command's <c>Validate</c> may ask it.
    /// </summary>
    [ModApi(Since = "0.5")]
    public bool IsWalkable(MapPos cell) => Grid.IsWalkable(MapGrid.Of(cell));

    /// <summary>
    /// The same of a place on the fine grid (four steps a cell): every cell the place touches is walkable, both of two whose common
    /// border it lies on. A remake addition: the original's fine walks test nothing.
    /// </summary>
    [ModApi(Since = "0.5")]
    public bool IsWalkable(FinePos place)
    {
        // the fine steps from a cell's centre to its border
        const int border = 2;
        var cell = HexGrid.NearestCell(place, Width, Height);
        if (!InVertexGrid(place) || !IsWalkable(cell)) return false;
        if (HexGrid.Distance(HexGrid.SampleVertex(cell), place) < border) return true;
        for (int dir = 0; dir < HexGrid.Directions; dir++)
            if (HexGrid.Step(cell, dir) is var next && HexGrid.Distance(HexGrid.SampleVertex(next), place) == border && !IsWalkable(next)) return false;
        return true;
    }
}
