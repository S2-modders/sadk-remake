using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// The recall: the hero stands still for <see cref="LeagueHeroRulesDef.RecallTicks"/> ticks and is then at its team's spawn point.
/// A hit, a root or a taunt and any other order of the player's end it.
/// </summary>
public sealed partial class HeroSystem
{
    public CommandResult CanRecall(int player) =>
        HeroOf(player) is not { } hero ? NoHero
        : hero.Recalling ? CommandResult.Refused("recalling")
        : IsHeld(hero) ? CommandResult.Refused("rooted")
        : CommandResult.Ok;

    /// <summary>
    /// Starts the hero's recall; what it was about is forgotten.
    /// </summary>
    public void Recall(int player)
    {
        if (HeroOf(player) is not { } hero) return;
        hero.Give(HeroOrder.None, MapPos.None, EntityId.None, MapPos.None);
        hero.HomeAtTick = World.Tick + Math.Max(1, Numbers.RecallTicks);
        World.Emit(new HeroRecalls(hero.Id, player, hero.HomeAtTick));
    }

    /// <summary>
    /// Ends the hero's recall where it stands, if one is under way.
    /// </summary>
    public void EndRecall(Hero hero)
    {
        if (!hero.Recalling) return;
        hero.HomeAtTick = 0;
        World.Emit(new HeroRecalls(hero.Id, hero.Owner, 0));
    }

    // rooted, or drawn onto an enemy
    bool IsHeld(Hero hero) => World.Tick < hero.RootedUntilTick || TaunterOf(hero) is not null;

    // a life gained names nobody; the ability is a player's order whose command is the abilities' own
    void EndRecallsOnHits()
    {
        On<LaneUnitLifeChanged>(e =>
        {
            if (e.By.IsValid && World.Settler(e.Unit) is Hero { Recalling: true } hit) EndRecall(hit);
        });
        On<AbilityUsed>(e =>
        {
            if (HeroById(e.Hero) is { } hero) EndRecall(hero);
        });
    }

    // one tick of the hero's recall; false when it has none, or no longer
    bool StepRecall(Hero hero)
    {
        if (!hero.Recalling) return false;
        // a hero that was given something to do, or was rooted or taunted, since it began
        if (hero.Order != HeroOrder.None || IsHeld(hero))
        {
            EndRecall(hero);
            return false;
        }
        hero.Hold();
        if (World.Tick < hero.HomeAtTick) return true;
        if (Lane.Point(LeagueNames.SpawnPoint, hero.Team) is { } spawn && Walkable(spawn) is { } cell) hero.PutAt(cell);
        EndRecall(hero);
        return true;
    }
}
