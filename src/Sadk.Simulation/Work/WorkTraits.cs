using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Work;

/// <summary>
/// The properties of a building type's work (<see cref="WorkBehaviourTraits"/>) made from the behaviour it runs; what a match
/// asks is <see cref="Village.VillageSystem.TraitsOf"/>.
/// </summary>
[ModApi(Since = "0.4.1")]
public static class WorkTraits
{
    /// <summary>
    /// The properties <paramref name="work"/> answers for <paramref name="type"/>; <paramref name="mine"/> whether the type is a
    /// mine in the match (<see cref="Village.VillageSystem.IsMine"/>).
    /// </summary>
    public static WorkBehaviourTraits Of(BuildingDef type, IWorkBehaviour work, bool mine) =>
        new(WorkBehaviourNames.Of(type), work.IsSacrifice, mine, work.IsScholar, work.WorksAtDeposit)
        {
            Farming = work.IsFarming,
            Fishing = work.IsFishing,
            Hunting = work.HuntsAnimal,
            Foresting = work.IsForesting,
            Producing = work.IsProducing,
        };

    /// <summary>
    /// The properties of the original's working mode (<c>BuildingProperty +0x80</c>), for a type that is asked outside a match,
    /// where no behaviour runs: what <see cref="Of"/> answers of the base game's behaviours.
    /// </summary>
    public static WorkBehaviourTraits OfMode(BuildingDef type)
    {
        var mode = type.Production.WorkingMode;
        return new(WorkBehaviourNames.Of(type), mode == BuildingWorkingMode.Sacrifice,
            type.Size == Village.Kernels.MineRules.MineSize && mode == BuildingWorkingMode.Producing, mode == BuildingWorkingMode.Scholar,
            mode == BuildingWorkingMode.Mining)
        {
            Farming = mode == BuildingWorkingMode.Farming,
            Fishing = mode == BuildingWorkingMode.Fishing,
            Hunting = mode == BuildingWorkingMode.Hunting,
            Foresting = mode == BuildingWorkingMode.Foresting,
            Producing = mode == BuildingWorkingMode.Producing,
        };
    }
}
