using Core.Game.Victory;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace League;

public sealed partial class LaneSystem
{
    /// <summary>
    /// A team's tower while it stands, else null.
    /// </summary>
    public Building? Tower(int team) => IsTeam(team) && !Sides[team].TowerFell ? World.Building(Sides[team].Tower) : null;

    /// <summary>
    /// A team's headquarters while it stands, else null.
    /// </summary>
    public Building? Headquarters(int team) => IsTeam(team) ? World.Building(Sides[team].Headquarters) : null;

    /// <summary>
    /// Whether the building is a team's tower or headquarters.
    /// </summary>
    public bool IsLaneBuilding(EntityId id) => TeamOfBuilding(id) >= 0;

    /// <summary>
    /// The team whose tower or headquarters the building is, or -1.
    /// </summary>
    public int TeamOfBuilding(EntityId id) => id.IsValid ? Sides.FindIndex(s => s.Tower == id || s.Headquarters == id) : -1;

    /// <summary>
    /// The life a tower or headquarters has left and its full life; (0, 0) for another building.
    /// </summary>
    public (int Life, int MaxLife) LifeOf(EntityId building) =>
        TeamOfBuilding(building) is not (>= 0 and var team) ? (0, 0)
        : Sides[team].Tower == building ? (Sides[team].TowerLife, Numbers.TowerLife)
        : (Sides[team].HeadquartersLife, Numbers.HeadquartersLife);

    /// <summary>
    /// A hit by a hero's ability: <see cref="HurtBuilding"/> with at most <see cref="LeagueLaneDef.AbilityShare"/> percent of
    /// the building's full life, so that no cast takes a tower or headquarters down from full life.
    /// </summary>
    public bool HurtBuildingByAbility(EntityId building, int damage, EntityId by, int byPlayer)
    {
        int full = LifeOf(building).MaxLife;
        return HurtBuilding(building, full > 0 ? Math.Min(damage, Math.Max(1, full * Numbers.AbilityShare / 100)) : damage, by, byPlayer);
    }

    /// <summary>
    /// A hit on a tower or headquarters: the whole damage, as armour does not apply to buildings, announced
    /// (<see cref="LaneBuildingHit"/>). A building with no life left falls in this system's next tick, so a hit is safe from
    /// anywhere, a settler's tick included. False, and nothing done, when it is no lane building, when it is the hitting player's
    /// own, a headquarters whose tower stands, one with no life left, or the match is decided.
    /// </summary>
    public bool HurtBuilding(EntityId building, int damage, EntityId by, int byPlayer)
    {
        int team = TeamOfBuilding(building);
        if (team < 0 || team == byPlayer || damage <= 0 || Winner >= 0) return false;
        var side = Sides[team];
        bool headquarters = side.Headquarters == building;
        if (headquarters && side.TowerLife > 0) return false;
        int life = headquarters ? side.HeadquartersLife : side.TowerLife;
        if (life <= 0) return false;
        life = Math.Max(0, life - damage);
        if (headquarters) side.HeadquartersLife = life;
        else side.TowerLife = life;
        World.Emit(new LaneBuildingHit(building, team, headquarters, life, headquarters ? Numbers.HeadquartersLife : Numbers.TowerLife, by));
        return true;
    }

    // with a wave that leaves late in the match every team's tower, or its headquarters once the tower fell, loses some of its life by
    // itself (LeagueLaneDef.CrumbleAfter)
    void CrumbleBuildings()
    {
        if (Numbers.CrumbleAfter <= 0 || World.Tick < Ticks(Numbers.CrumbleAfter)) return;
        for (int team = 0; team < LeagueNames.Teams; team++)
        {
            if ((Tower(team) ?? Headquarters(team)) is not { } building) continue;
            var (life, full) = LifeOf(building.Id);
            int least = Math.Max(1, full * Numbers.CrumbleLeast / 100);
            if (Math.Min(full * Numbers.Crumble / 100, life - least) is > 0 and var falls) HurtBuilding(building.Id, falls, EntityId.None, EnemyOf(team));
        }
    }

    // the buildings at the named points, whatever their types; the map's script may put them there after the match's start
    void FindBuildings()
    {
        for (int team = 0; team < LeagueNames.Teams; team++)
        {
            var side = Sides[team];
            if (!side.Tower.IsValid && At(LeagueNames.TowerPoint) is { } tower) (side.Tower, side.TowerLife) = (tower.Id, Numbers.TowerLife);
            if (!side.Headquarters.IsValid && At(LeagueNames.BasePoint) is { } hq) (side.Headquarters, side.HeadquartersLife) = (hq.Id, Numbers.HeadquartersLife);

            Building? At(string kind) => Point(kind, team) is { } cell ? World.BuildingAt(cell) : null;
        }
    }

    // a tower or headquarters without life is destroyed; one that went another way (a player tore it down) has fallen as well
    void FallenBuildings()
    {
        for (int team = 0; team < LeagueNames.Teams && Winner < 0; team++)
        {
            var side = Sides[team];
            if (side.Tower.IsValid && !side.TowerFell && (side.TowerLife <= 0 || World.Building(side.Tower) is null))
            {
                side.TowerLife = 0;
                side.TowerFell = true;
                World.Building(side.Tower)?.Destroy();
                World.Emit(new TowerFell(team));
            }
            if (side.Headquarters.IsValid && (side.HeadquartersLife <= 0 || World.Building(side.Headquarters) is null))
            {
                side.HeadquartersLife = 0;
                Decide(EnemyOf(team));
                World.Building(side.Headquarters)?.Destroy();
            }
        }
    }

    // The time is up (LeagueLaneDef.TimeLimit) and nobody has won: the team whose buildings have more life left wins, then the
    // one whose living units have more life, then the dice.
    void Verdict()
    {
        if (Numbers.TimeLimit <= 0 || World.Tick < Ticks(Numbers.TimeLimit)) return;
        long Buildings(int team) => Sides[team].TowerLife + (long)Sides[team].HeadquartersLife;
        long Army(int team)
        {
            long life = 0;
            foreach (var u in Units)
                if (u.Team == team && u.Alive) life += u.Life;
            return life;
        }
        int verdict = Buildings(0).CompareTo(Buildings(1));
        if (verdict == 0) verdict = Army(0).CompareTo(Army(1));
        Decide(verdict > 0 ? 0 : verdict < 0 ? 1 : (int)World.Random.Next(2u));
    }

    // the match ends as a map script ends it (MapScript.Win): the winner declared, its enemy has lost
    void Decide(int winner)
    {
        Winner = winner;
        World.Emit(new LeagueDecided(winner));
        var victory = World.System<VictorySystem>();
        if (victory.Conditions.State[winner] == VictoryConditions.Playing && !victory.Conditions.Won[winner]) victory.DeclareWinner(winner);
    }

    /// <summary>
    /// The damage of a shot of the team's tower now: the whole at its full life, the less the less of it stands
    /// (<see cref="LeagueLaneDef.TowerLeastDamage"/>).
    /// </summary>
    public int TowerDamageOf(int team) =>
        Math.Max(1, Numbers.TowerDamage * (Numbers.TowerLeastDamage + (100 - Numbers.TowerLeastDamage) * Sides[team].TowerLife / Numbers.TowerLife) / 100);

    // each tower at the nearest enemy unit in its range, a wave's soldier before a hero; a shot that misses flies at the cell
    void TowersShoot()
    {
        for (int team = 0; team < LeagueNames.Teams; team++)
        {
            var side = Sides[team];
            if (World.Tick < side.TowerReadyTick || Tower(team) is not { } tower) continue;
            int range = Numbers.TowerRange;
            var target = Nearest(tower.Cell, range, u => IsPrey(u) && !u.IsHero) ?? Nearest(tower.Cell, range, IsPrey);
            if (target is null) continue;
            side.TowerReadyTick = World.Tick + Numbers.TowerAttackTicks;
            if (target.DodgePercent > 0 && World.Random.Next(100u) < (uint)target.DodgePercent)
                tower.ShootAt(target.Cell, 0, ProjectileType.Arrow, LaneNames.TowerShot);
            else tower.ShootAt(target, TowerDamageOf(team), ProjectileType.Arrow, LaneNames.TowerShot);

            bool IsPrey(LaneUnit u) => u.Team == EnemyOf(team) && u.Targetable;
        }
    }
}
