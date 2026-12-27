using Core.Game.AI.Economy;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Needs;

/// <remarks>
/// <para>
/// core.game's way out of the loop in which the original's computer player stops for good: without a soldier it takes no new
/// ground (<c>MilitaryBuildingCreation::Update</c> S 0059abb0 leaves every expansion request unanswered), a soldier comes from
/// a casern, the casern waits for ten tools (S 00598110), a tool for iron, and iron for an ore the realm does not hold. The
/// last pieces in stock are used then instead of kept.
/// </para>
/// </remarks>
public sealed partial class NeedsArrangement
{
    /// <summary>
    /// The player should expand and has no soldier to send (<see cref="Expansion.MilitaryBuildingCreation.HasStockedSoldier"/>):
    /// what its realm does not hold it cannot get.
    /// </summary>
    public bool IsStranded => player.ExpansionEnabled && !player.Military.MilitaryCreation.HasStockedSoldier();

    /// <summary>
    /// Whether the last of <paramref name="input"/> in stock, below the profile's
    /// <see cref="Sadk.Engine.Content.AiLimitsSection.InputStock"/>, counts as supplied for a first producer of
    /// <paramref name="good"/>: the player is stranded (<see cref="IsStranded"/>), has some of the input, no cell makes the good
    /// or has a need of it, and nothing in the realm can make more of the input (<see cref="CanBeMade"/>).
    /// [original-bug] S 00593aa0, S 00593b50: the original waits for six of it, which never come, so a realm without iron ore
    /// keeps its five iron and never makes a tool or a sword.
    /// </summary>
    public bool IsLastStock(int input, int good) =>
        player.Stock(input) > 0 && IsStranded && !IsMadeOrPlaced(good) && !CanBeMade(input);

    /// <summary>
    /// Whether the realm can make a good: a cell makes it or has a need of it; a good bound to a resource, when an own cell
    /// has a free resource cell of it; any other, when each of its inputs is stocked
    /// (<see cref="Sadk.Engine.Content.AiLimitsSection.InputStock"/>) or can be made. A good that needs itself cannot.
    /// </summary>
    public bool CanBeMade(int good)
    {
        if (IsMadeOrPlaced(good)) return true;
        if (player.Data.Good(good) is not { } g) return false;
        if ((g.EnableDeposits || g.EnableFields) && good != PlantedResourceType)
        {
            int mining = EconomyTribe.MiningGood(player.Data, good);
            foreach (var cell in player.Cells.All)
                if (player.ResourceAdds.FindBestOwnedCell(player, player.System.ResourceMap, cell.Pos, mining).X >= 0) return true;
            return false;
        }
        if (g.Costs.Count == 0) return true;
        if (asked.Contains(good)) return false;
        asked.Add(good);
        bool can = true;
        foreach (int input in AiData.InputsOf(g))
            if (player.Stock(input) < player.Limits.InputStock && !CanBeMade(input))
            {
                can = false;
                break;
            }
        asked.Remove(good);
        return can;
    }

    // the goods CanBeMade is asking for (scratch, empty between its calls)
    readonly List<int> asked = new();

    bool IsMadeOrPlaced(int good)
    {
        foreach (var cell in player.Cells.All)
            if (cell.CountObjectsOfType(good) > 0 || cell.CountNeedsOfType(good) > 0) return true;
        return false;
    }
}
