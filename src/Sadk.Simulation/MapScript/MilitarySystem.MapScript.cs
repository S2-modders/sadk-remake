using Core.Game.Village;
using Sadk.Engine;

namespace Core.Game.Military;

/// <remarks>
/// <para>
/// The military's operation of the map scripts, kept beside the bindings.
/// </para>
/// </remarks>
public sealed partial class MilitarySystem
{
    /// <summary>
    /// The target building of the first fight against the player whose target still stands (<c>FightList::GetPositionUnderAttack</c>
    /// S 005739a0).
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public Building? BuildingUnderAttack(int player)
    {
        if (!World.TryGetSystem<VillageSystem>(out var village)) return null;
        foreach (var f in Fights)
            if (f.DefenderPlayer == player && f.Target.IsValid && village.ById(f.Target) is { } target) return target;
        return null;
    }
}
