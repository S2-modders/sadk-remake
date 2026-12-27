using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's placement class (PlacementClassTests): a terrace of two cells, the anchor and its direction-3 neighbour, whose
/// neighbours may be as steep as any slope class (4) against the average of radius 1, asked on its own.
/// </summary>
[SlotImplementation(Name)]
public sealed class TerracePlot : PlacementClassKind
{
    public const string Name = "test.class.terrace";

    public override int Id => 7;

    public override IReadOnlyList<int> FootprintSteps => [3];

    public override int NeighbourAverageRadius => 1;

    public override int SlopeLimit => 4;
}

/// <summary>
/// A mod's class under a base game's number: refused.
/// </summary>
[SlotImplementation("test.class.taken")]
public sealed class TakenIdPlot : PlacementClassKind
{
    public override int Id => 2;
}

/// <summary>
/// A mod's wide mine: two cells of mining ground, which the anchor's rule of the original's mine does not test, so it says itself
/// that it is a mine, and that its neighbours stay unlevelled.
/// </summary>
[SlotImplementation(Name)]
public sealed class WideMinePlot : PlacementClassKind
{
    public const string Name = "test.class.wideMine";

    public override int Id => 8;

    public override IReadOnlyList<int> FootprintSteps => [3];

    public override uint EntranceGround => GridBits.Mining;

    public override uint FootprintGround => GridBits.Mining;

    public override bool Mine => true;

    public override bool LevelsNeighbours => false;
}

/// <summary>
/// A mod's ship site under a number of its own (PlacementClassTests).
/// </summary>
[SlotImplementation(Name)]
public sealed class WideSlipPlot : PlacementClassKind
{
    public const string Name = "test.class.wideSlip";

    public override int Id => 9;

    public override bool ShipSite => true;
}

/// <summary>
/// A layer of a mod made before a mine was asked of its class: it says that nothing is a mine.
/// </summary>
[SlotImplementation(Core.Game.Work.WorkBehaviourNames.Producing)]
public sealed class NoMineWork(Core.Game.Work.IWorkBehaviour below) : Core.Game.Work.WorkBehaviourLayer(below)
{
    public override bool IsMine(Sadk.Engine.Content.BuildingDef type) => false;
}

/// <summary>
/// A layer that says nothing of mines.
/// </summary>
[SlotImplementation(Core.Game.Work.WorkBehaviourNames.Producing)]
public sealed class QuietWork(Core.Game.Work.IWorkBehaviour below) : Core.Game.Work.WorkBehaviourLayer(below);
