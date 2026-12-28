using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace League.Client.Feel;

/// <summary>
/// What a player's hero is about as the screen shows it: whom it attacks (none while it only walks) and how far its attack reaches in
/// cells.
/// </summary>
public readonly record struct HeroAim(EntityId Hero, EntityId Target, int Range);

/// <summary>
/// Asks for it, a standing question of the screen for the local player; without a living hero there is none.
/// </summary>
public sealed record HeroAimQuery(int Player) : IWorldQuery<HeroAim?>
{
    public HeroAim? Answer(IWorldView live) =>
        live.View<HeroSystem>()?.HeroOf(Player) is { } hero ? new(hero.Id, hero.Target, hero.Range) : null;
}
