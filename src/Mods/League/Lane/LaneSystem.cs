using Core.Game;
using Core.Game.Map;
using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// The lane: the waves (<c>LaneSystem.Waves.cs</c>), what a wave's soldier aims at and the blows and shots of the lane's fights
/// (<c>LaneSystem.Fights.cs</c>), the towers and headquarters with their life and fall (<c>LaneSystem.Buildings.cs</c>).
/// <para>
/// It runs right after the military, so after all settlers had their tick and the towers' shots landed: the blows struck in the
/// settlers' tick land first, then the shots of the soldiers, then what has no life left falls, the towers shoot and a due wave
/// leaves. On a map without the lane's named points it does nothing.
/// </para>
/// </summary>
[SimSystem("league.lane", After = "core.game.military")]
public sealed partial class LaneSystem : GameSystem
{
    /// <summary>
    /// The slowest a lane unit walks, in percent: a step of speed 0 would never end.
    /// </summary>
    public static int SlowestPercent => 10;

    /// <summary>
    /// What the lane remembers of each team, by its number.
    /// </summary>
    [Saved] public List<LaneSide> Sides = [new(), new()];

    /// <summary>
    /// The number of the last wave; 0 before the first.
    /// </summary>
    [Saved] public int Wave;

    /// <summary>
    /// The tick the next wave leaves at; -1 until the first tick of the match sets it.
    /// </summary>
    [Saved] public int NextWaveTick = -1;

    /// <summary>
    /// The team that won; -1 while the match runs.
    /// </summary>
    [Saved] public int Winner = -1;

    LeagueLaneDef? numbers;
    IReadOnlyList<MapPos>? lanePoints;
    IReadOnlyList<MapPos>[]? ways;

    /// <summary>
    /// The lane's numbers (<c>defs/lane.xml</c>).
    /// </summary>
    public LeagueLaneDef Numbers => numbers ??= World.Registry!.Get<LeagueLaneDef>(LaneNames.Lane);

    /// <summary>
    /// The enemy of a team.
    /// </summary>
    public static int EnemyOf(int team) => 1 - team;

    /// <summary>
    /// Whether a number is a team's (a player beyond the two takes no part).
    /// </summary>
    public static bool IsTeam(int player) => player is >= 0 and < LeagueNames.Teams;

    // ── the map's named points ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The cell of a team's named point (<see cref="LeagueNames.BasePoint"/>, <see cref="LeagueNames.ShopPoint"/>, …), or null when
    /// the map has none.
    /// </summary>
    public MapPos? Point(string kind, int team) => World.System<MapPoints>().Find(LeagueNames.Point(kind, team))?.Cell;

    /// <summary>
    /// The lane's way points from team 0's tower to team 1's; empty on a map without a lane. The points are the map's and never
    /// change in a match.
    /// </summary>
    public IReadOnlyList<MapPos> LanePoints => lanePoints ??= ReadLane();

    List<MapPos> ReadLane()
    {
        var cells = new List<MapPos>();
        while (World.System<MapPoints>().Find(LeagueNames.LanePoint + cells.Count) is { } p) cells.Add(p.Cell);
        return cells;
    }

    /// <summary>
    /// The way points as a team walks them: team 0 upwards, team 1 downwards.
    /// </summary>
    public IReadOnlyList<MapPos> WayOf(int team) => (ways ??= [LanePoints, LanePoints.Reverse().ToList()])[team];

    /// <summary>
    /// The way point a unit on a cell walks to next: <paramref name="next"/>, or a later one when it has reached that one or a
    /// fight took it past it (it stands nearer to the point after it than that way point does; after the last comes the enemy's
    /// headquarters). The number of way points when it has passed them all.
    /// </summary>
    public int NextWay(int team, int next, MapPos cell)
    {
        var way = WayOf(team);
        while (next < way.Count && (HexGrid.Distance(cell, way[next]) <= 1 || Passed(next))) next++;
        return next;

        bool Passed(int i) => (i + 1 < way.Count ? way[i + 1] : Point(LeagueNames.BasePoint, EnemyOf(team))) is { } after
            && HexGrid.Distance(cell, after) < HexGrid.Distance(way[i], after);
    }

    /// <summary>
    /// The cell around a point for the unit at a place of its wave: the walkable cells from the point outwards, one place each, so
    /// a wave walks beside each other. The point itself where there are none.
    /// </summary>
    public MapPos PlaceAt(MapPos point, int place)
    {
        var free = HexGrid.Spiral(point, 2).Where(IsWalkable).ToList();
        return free.Count == 0 ? point : free[place % free.Count];
    }

    /// <summary>
    /// Whether a settler can walk onto the cell (<c>Map_IsCellWalkable</c> S 0052df20).
    /// </summary>
    public bool IsWalkable(MapPos cell) => Ground.IsWalkable(cell);

    // a number of seconds of game time in ticks
    int Ticks(int seconds) => Math.Max(1, (int)(seconds / World.System<SettlerSystem>().Config.GameSpeed + 0.5f));

    public override void Update()
    {
        LandBlows();
        if (LanePoints.Count == 0) return;
        FindBuildings();
        if (Winner < 0) FallenBuildings();
        if (Winner < 0) Verdict();
        if (Winner >= 0) return;
        TowersShoot();
        SendWaves();
    }
}

/// <summary>
/// What the lane remembers of a team: its two buildings with their life, and its waves' strength.
/// </summary>
public sealed class LaneSide
{
    /// <summary>
    /// The building at the team's tower point and the one at its headquarters' point; none until the lane has found it.
    /// </summary>
    [Saved] public EntityId Tower = EntityId.None, Headquarters = EntityId.None;

    /// <summary>
    /// Their life; none left once they fell.
    /// </summary>
    [Saved] public int TowerLife, HeadquartersLife;

    /// <summary>
    /// The team's tower fell.
    /// </summary>
    [Saved] public bool TowerFell;

    /// <summary>
    /// The tick from which the tower may shoot again.
    /// </summary>
    [Saved] public int TowerReadyTick;

    /// <summary>
    /// The life and damage of the soldiers that leave from now on, in percent of their definition's: 100 unless a map's script (a
    /// handicap) or a test changes it.
    /// </summary>
    [Saved] public int WaveStrength = 100;

    /// <summary>
    /// The soldiers that join the team's next wave (<see cref="LeagueLaneDef.HeroSoldiers"/>).
    /// </summary>
    [Saved] public int Joining;
}
