using Core.Game.Settlers;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace League.Client;

/// <summary>
/// One of the lane's buildings as the screen shows it; no id before the lane has found it or once it fell.
/// </summary>
public readonly record struct LaneBuilding(EntityId Id, int Team, bool Headquarters, MapPos Cell, int Life, int MaxLife);

/// <summary>
/// The lane as the screen shows it all the time: whether the map has one, its four buildings (team 0's tower and headquarters,
/// then team 1's) and each team's shop.
/// </summary>
public sealed record LaneFacts(bool HasLane, LaneBuilding[] Buildings, MapPos?[] Shops);

/// <summary>
/// Asks for the lane's buildings and shops (a standing question of the screen: their life comes with every frame, after a load
/// too).
/// </summary>
public sealed record LaneQuery : IWorldQuery<LaneFacts>
{
    public static LaneFacts None { get; } = new(false, [], [null, null]);

    public LaneFacts Answer(IWorldView live)
    {
        if (live.View<LaneSystem>() is not { LanePoints.Count: > 0 } lane) return None;
        var buildings = new LaneBuilding[2 * LeagueNames.Teams];
        for (int team = 0; team < LeagueNames.Teams; team++)
        {
            buildings[2 * team] = Of(lane.Tower(team), team, false);
            buildings[2 * team + 1] = Of(lane.Headquarters(team), team, true);
        }
        return new(true, buildings, [lane.Point(LeagueNames.ShopPoint, 0), lane.Point(LeagueNames.ShopPoint, 1)]);

        LaneBuilding Of(Core.Game.Village.Building? b, int team, bool headquarters) =>
            b is not null && lane.LifeOf(b.Id) is (> 0, _) and var life ? new(b.Id, team, headquarters, b.Cell, life.Life, life.MaxLife)
            : new(EntityId.None, team, headquarters, MapPos.None, 0, 0);
    }
}

/// <summary>
/// A living lane unit as the screen first shows it: with the straight leg it walks (null: it stands) and whom it strikes at.
/// </summary>
public readonly record struct LaneUnitFacts(EntityId Id, int Team, bool Hero, int Life, int MaxLife)
{
    public (FinePos From, FinePos To)? Leg { get; init; }

    public EntityId Target { get; init; }
}

/// <summary>
/// Asks for the units already on the lane: a loaded match's, whose life no event repeats.
/// </summary>
public sealed record LaneUnitsQuery : IWorldQuery<LaneUnitFacts[]>
{
    public LaneUnitFacts[] Answer(IWorldView live)
    {
        var found = new List<LaneUnitFacts>();
        if (live.View<SettlerSystem>() is { } settlers)
            foreach (var s in settlers.All)
                if (s is LaneUnit { Alive: true } u and not Ward)
                    found.Add(new(u.Id, u.Team, u.IsHero, u.Life, u.MaxLife)
                    {
                        Leg = (u as LaneWalker)?.Leg, Target = u switch { WaveSoldier w => w.Target, Hero h => h.Target, _ => EntityId.None },
                    });
        return found.ToArray();
    }
}

/// <summary>
/// All the events have told of a match before its screen came: the units, both players' sides, what lies on the units, the abilities
/// on their way and the lane's buildings. A new match has next to nothing of it.
/// </summary>
public sealed record LaneStanding(LaneUnitFacts[] Units, HeroState?[] Sides, UnitEffect[] Effects, AbilityUnderWay[] Abilities, LaneFacts Lane, int Tick)
{
    public static LaneStanding None { get; } = new([], new HeroState?[LeagueNames.Teams], [], [], LaneQuery.None, 0);
}

/// <summary>
/// Asks for it, once, while the match is set up: no tick runs yet, so the answer is there at once and every event comes after it.
/// </summary>
public sealed record LaneStandingQuery : IWorldQuery<LaneStanding>
{
    public LaneStanding Answer(IWorldView live)
    {
        if (live.View<HeroSystem>() is not { } heroes) return LaneStanding.None;
        return new(new LaneUnitsQuery().Answer(live), Enumerable.Range(0, LeagueNames.Teams).Select(heroes.StateOf).ToArray(), heroes.EffectsNow().ToArray(),
            heroes.AbilitiesNow().ToArray(), new LaneQuery().Answer(live), live.Tick);
    }
}

/// <summary>
/// Asks why a player cannot buy each of the wares now (the refusal's code, null for one he can), while the shop is open. The rule
/// is the heroes' own (<see cref="HeroSystem.CanBuy"/>).
/// </summary>
public sealed record WaresQuery(int Player, string Wares) : IWorldQuery<string?[]>
{
    /// <summary>
    /// The question for a list of wares, in whose order the answer comes.
    /// </summary>
    public static WaresQuery For(int player, IEnumerable<string> wares) => new(player, string.Join(' ', wares));

    public string?[] Answer(IWorldView live)
    {
        var keys = Wares.Split(' ');
        var refusals = new string?[keys.Length];
        if (live.View<HeroSystem>() is not { } heroes) return refusals;
        for (int i = 0; i < keys.Length; i++) refusals[i] = heroes.CanBuy(Player, keys[i]) is { Accepted: false, Reason: var why } ? why : null;
        return refusals;
    }
}
