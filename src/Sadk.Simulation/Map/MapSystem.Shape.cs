using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map.Kernels;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <remarks>
/// <para>
/// Land raised and lowered in a running match, the remake's own: the original changes heights in a match only under a flag and a
/// building site (<see cref="FlattenAroundCell"/>, <see cref="LevelVertexDisk"/>) and derives the water, shore and cliff bits in its
/// editor alone (<see cref="GridBitPasses"/>).
/// </para>
/// </remarks>
public sealed partial class MapSystem
{
    // the vertices around a building's anchor that move with it as one: its cell, the six around it and their levelled disks
    // (LevelVertexDisk with its smoothed ring)
    const int PlotVertices = 7;

    // the land that is lowered ends this far above the water: the largest step that still counts as level (SlopeRules.SlopeClass)
    const int AboveWater = 200;

    /// <summary>
    /// Raises the land around a cell to a hill, or lowers it to a hollow with a negative <paramref name="by"/>: by the whole amount in
    /// the middle, by less and less towards <paramref name="radius"/> cells from it, where the land stays as it is.
    /// <list type="bullet">
    /// <item><description>A building's plot moves as one piece and stays level.</description></item>
    /// <item><description>Ground that rises out of the water becomes land, and the fish and plants in it go. Land that is lowered stays
    /// just above the water, so nothing is ever flooded.</description></item>
    /// <item><description>Harbours and the cells of sea routes keep their height: ships sail on.</description></item>
    /// <item><description>Where the slope becomes too steep (a step of more than 2400 between two cells) there is a cliff nobody
    /// crosses, but not under a street or a building.</description></item>
    /// </list>
    /// The shore, the cliffs, the continents, the construction flags and what the computer players know of them follow.
    /// </summary>
    [ModApi(Since = "0.5")]
    public void RaiseLand(MapPos around, int radius, int by)
    {
        if (!InMap(around)) throw new ArgumentOutOfRangeException(nameof(around), around, "outside the map");
        if (radius < 1) throw new ArgumentOutOfRangeException(nameof(radius), radius, "a hill reaches one cell at least");
        if (by == 0) return;
        var centre = HexGrid.SampleVertex(around);
        int reach = 4 * radius;
        var plots = PlotsNear(centre, reach);

        World.MapBatch.Begin();
        var changed = GridRect.Empty;
        for (int d = 0; d < reach; d++)
        {
            foreach (var v in d == 0 ? [centre] : HexGrid.Ring(centre, d))
            {
                if (!InVertexGrid(v)) continue;
                var cell = HexGrid.CellOfVertex(v);
                if (InMap(cell) && HasBits(cell, SeaLanes)) continue;
                int old = heights[v.Y * VertexWidth + v.X];
                int now = old + Lift(plots.TryGetValue(v, out int asAnchor) ? asAnchor : d, reach, by);
                if (by < 0 && old >= WaterLevel) now = Math.Max(now, Math.Min(old, WaterLevel + AboveWater));
                if (now == old) continue;
                heights[v.Y * VertexWidth + v.X] = now;
                changed = changed.Include(v.X, v.Y);
            }
        }
        bool parted = false;
        if (!changed.IsEmpty)
        {
            HeightsChanged(changed);
            parted = FollowHeights(changed);
        }
        World.MapBatch.End();
        if (!parted) return;
        RebuildContinents();
        if (World.TryGetSystem<AI.ComputerPlayerSystem>(out var computers)) computers.RefreshPlayersAndResourceMap();
    }

    static uint SeaLanes => GridBits.Harbour | GridBits.HarbourExit | GridBits.Dock | GridBits.ShipRoute | GridBits.ShipTile;

    // the share of the lift at a distance from the middle: 3t² − 2t³ of t = 1 − d / reach, a hill without an edge at its top or foot, in
    // whole numbers so that every machine has the same one
    static int Lift(int d, int reach, int by)
    {
        long t = Math.Max(0, reach - d), r = reach;
        return (int)(by * (3 * t * t * r - 2 * t * t * t) / (r * r * r));
    }

    // the vertices of the buildings' plots with the distance of their building's anchor from the middle: the plot takes the anchor's lift
    Dictionary<FinePos, int> PlotsNear(FinePos centre, int reach)
    {
        var plots = new Dictionary<FinePos, int>();
        if (!World.TryGetSystem<VillageSystem>(out var village)) return plots;
        foreach (var b in village.Buildings)
        {
            var anchor = HexGrid.SampleVertex(b.Cell);
            int d = HexGrid.Distance(centre, anchor);
            if (d >= reach + PlotVertices) continue;
            foreach (var v in HexGrid.Spiral(anchor, PlotVertices)) plots.TryAdd(v, d);
        }
        return plots;
    }

    // the bits that follow the heights, and what stands on ground that is no water any more; whether a continent may have changed
    bool FollowHeights(GridRect vertices)
    {
        var grown = vertices.Inflate(16).Clamp(VertexWidth, VertexHeight);
        var from = HexGrid.CellOfVertex(new FinePos(grown.X0, grown.Y0));
        var to = HexGrid.CellOfVertex(new FinePos(grown.X1, grown.Y1));
        var cells = new GridRect(from.X, from.Y, to.X, to.Y).Clamp(Width, Height);
        // the passes go over [x0, x1), mark a neighbour beyond it and clear a shore whose water lies there: compared one cell further out
        var seen = cells.Inflate(1).Clamp(Width, Height);
        uint kinds = GridBits.Water | GridBits.Cliff;
        var before = new uint[(seen.Y1 - seen.Y0 + 1) * (seen.X1 - seen.X0 + 1)];
        int at = 0;
        for (int y = seen.Y0; y <= seen.Y1; y++)
            for (int x = seen.X0; x <= seen.X1; x++) before[at++] = gridStates[y * Width + x];

        var passes = new GridBitPasses(World) { Rule = CliffRule.Symmetric };
        passes.RefreshWater(cells.X0, cells.Y0, cells.X1 + 1, cells.Y1 + 1);
        passes.RefreshShore(seen.X0, seen.Y0, seen.X1 + 1, seen.Y1 + 1);
        passes.UpdateCliffs(cells.X0, cells.Y0, cells.X1 + 1, cells.Y1 + 1);

        World.TryGetSystem<ResourceSystem>(out var resources);
        World.TryGetSystem<DoodadSystem>(out var doodads);
        bool parted = false;
        at = 0;
        for (int y = seen.Y0; y <= seen.Y1; y++)
            for (int x = seen.X0; x <= seen.X1; x++)
            {
                var c = new MapPos(x, y);
                uint old = before[at++];
                // what is there keeps its way
                if (HasBits(c, GridBits.Cliff) && (old & GridBits.Cliff) == 0
                    && (HasBits(c, GridBits.Street | GridBits.Building) || ObjectAt(c, EntityKind.Flag).IsValid))
                    ClearBits(c, GridBits.Cliff);
                uint now = gridStates[y * Width + x];
                if (((old ^ now) & kinds) == 0) continue;
                parted = true;
                if ((old & GridBits.Water) == 0 || (now & GridBits.Water) != 0) continue;
                if (resources?.DepositAt(c) is { DepletedTicks: 0 }) resources.KillDepositAt(c);
                if (doodads?.FindAtCell(c, DoodadType.Landscape) is { } plant) doodads.Remove(plant, RemoveReason.Removed);
            }
        RecomputeConstruction(seen.Inflate(3).Clamp(Width, Height));
        return parted;
    }
}
