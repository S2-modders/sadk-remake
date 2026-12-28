using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// What a wave's soldier attacks: a lane unit or a building of the enemy's.
/// </summary>
public readonly struct LaneAim
{
    readonly IReadOnlyList<MapPos>? footprint;

    public LaneAim(LaneUnit unit) => Unit = unit;

    public LaneAim(Building building)
    {
        Building = building;
        footprint = building.FootprintCells.ToList();
    }

    /// <summary>
    /// The unit; null for a building.
    /// </summary>
    public LaneUnit? Unit { get; }

    /// <summary>
    /// The building; null for a unit.
    /// </summary>
    public Building? Building { get; }

    public EntityId Id => Unit?.Id ?? Building!.Id;

    /// <summary>
    /// The cells it stands on: a unit's cell, a building's footprint.
    /// </summary>
    public IReadOnlyList<MapPos> Cells => footprint ?? [Unit!.Cell];

    /// <summary>
    /// The distance from a cell to the nearest of <see cref="Cells"/>.
    /// </summary>
    public int Distance(MapPos from) => Unit is { } unit ? HexGrid.Distance(from, unit.Cell) : footprint!.Min(c => HexGrid.Distance(from, c));

    /// <summary>
    /// The distance from a place in fine steps: to where a unit is within its step (<see cref="LaneSystem.PlaceOf"/>), to the middle of
    /// the nearest cell of a building's site.
    /// </summary>
    public int FineDistance(FinePos from)
    {
        if (Unit is { } unit) return HexGrid.Distance(from, LaneSystem.PlaceOf(unit));
        int least = int.MaxValue;
        foreach (var c in footprint!) least = Math.Min(least, HexGrid.Distance(from, HexGrid.SampleVertex(c)));
        return least;
    }

    /// <summary>
    /// How near one goes to it with an attack of a range in cells, in fine steps: at close quarters <see cref="LaneSystem.Room"/> from a
    /// unit and to the edge of a building's site; one that shoots stops in its <see cref="Reach"/>.
    /// </summary>
    public int Near(int range) => range > 1 ? Reach(range) : LaneSystem.Room + (Unit is null ? 1 : 0);

    /// <summary>
    /// How far such an attack reaches, in fine steps: a step more than one goes, for a second row and for a target that moves a little.
    /// </summary>
    public int Reach(int range) => ReachOfUnit(range) + (range <= 1 && Unit is null ? 1 : 0);

    /// <summary>
    /// <see cref="Reach"/> at a unit.
    /// </summary>
    public static int ReachOfUnit(int range) => range > 1 ? range * LaneSystem.FineSteps + 1 : LaneSystem.Room + 1;
}

public sealed partial class LaneSystem
{
    // the blows that have landed since this system's last tick, dealt in its next: the soldiers' of the settlers' tick right after it, so that
    // of two who strike each other down in one tick both fall; the heroes', who strike after this system, a tick later
    [Saved] List<LaneBlow> blows = new();

    // ── the lane's units ──────────────────────────────────────────────────────────────────────────────────────────────

    // every living lane unit, in the settlers' order (whatever type its good has)
    IEnumerable<LaneUnit> Units => Enumerable.Range(0, SettlerTypes.Count).SelectMany(t => World.System<SettlerSystem>().Of((SettlerType)t))
        .OfType<LaneUnit>().Where(u => u.Alive && !u.IsDying);

    /// <summary>
    /// The living lane unit of an id (any class derived from <see cref="LaneUnit"/>), or null.
    /// </summary>
    public LaneUnit? UnitById(EntityId id) => World.Settler(id) is LaneUnit { Alive: true, IsDying: false } unit ? unit : null;

    /// <summary>
    /// Every living lane unit (a wave's soldier, a hero, the ward; of both teams) within a hex distance of a cell, by their ids. The
    /// list is made for the caller: a unit may die while it is walked through.
    /// </summary>
    public IEnumerable<LaneUnit> UnitsNear(MapPos cell, int radius) =>
        Units.Where(u => HexGrid.Distance(u.Cell, cell) <= radius).OrderBy(u => u.Id.Value).ToList();

    // ── what a soldier attacks ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// How far a wave's soldier looks for enemy units once it is past the lane's last way point or in the range of the enemy's tower,
    /// in cells.
    /// </summary>
    public const int SightInBase = 2;

    /// <summary>
    /// What a wave's soldier attacks now: the hero that has drawn it onto himself (<see cref="HeroSystem.TaunterOf"/>), else its
    /// target while that is a unit in its reach, else the nearest enemy unit it sees
    /// (<see cref="LaneUnit.Targetable"/>; of equally near ones the one with the lowest id), else the enemy's tower, or the
    /// headquarters once the tower fell, when it sees it or has passed the whole lane. Null: on along the lane.
    /// </summary>
    public LaneAim? AimOf(WaveSoldier soldier)
    {
        if (!IsTeam(soldier.Team)) return null;
        if (World.System<HeroSystem>().TaunterOf(soldier) is { } taunter) return new(taunter);
        if (UnitById(soldier.Target) is { } held && IsPrey(held) && HexGrid.Distance(held.Cell, soldier.Cell) <= soldier.Range) return new(held);
        int enemy = EnemyOf(soldier.Team);
        // in the enemy's base (every way point behind it) and under his tower's shots it goes for the buildings and turns only on an
        // enemy close by: with its full sight it would stand at the enemy's spawn point, or before the tower, where the next wave
        // and the returning hero always give it a unit to fight, and neither the headquarters nor a tower between equals would ever
        // fall
        bool there = soldier.Way >= LanePoints.Count || Tower(enemy) is { } tower && HexGrid.Distance(tower.Cell, soldier.Cell) <= Numbers.TowerRange;
        if (Nearest(soldier.Cell, there ? Math.Min(soldier.Sight, SightInBase) : soldier.Sight, IsPrey) is { } unit) return new(unit);
        if ((Tower(enemy) ?? Headquarters(enemy)) is not { } building) return null;
        var aim = new LaneAim(building);
        return aim.Distance(soldier.Cell) <= soldier.Sight || soldier.Way >= LanePoints.Count ? aim : null;

        bool IsPrey(LaneUnit u) => u.Team == EnemyOf(soldier.Team) && u.Targetable;
    }

    // the nearest unit within the radius that passes the test, the lowest id of equally near ones
    LaneUnit? Nearest(MapPos cell, int radius, Func<LaneUnit, bool> which)
    {
        LaneUnit? best = null;
        int distance = radius + 1;
        foreach (var u in Units)
        {
            int d = HexGrid.Distance(u.Cell, cell);
            if (d > distance || d == distance && (best is null || u.Id.Value > best.Id.Value) || !which(u)) continue;
            best = u;
            distance = d;
        }
        return best;
    }

    // ── blows and shots ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The moment a blow (<paramref name="range"/> 1) hits or a shot at a unit or building leaves the bow: a blow is dealt in this
    /// system's tick, if the target is still within a cell of its reach; a shot flies (<see cref="Shoot"/>).
    /// </summary>
    public void Strike(LaneUnit by, EntityId target, int damage, int range)
    {
        if (AimAt(target) is not { } aim || aim.Distance(by.Cell) > range + 1) return;
        if (range > 1) Shoot(by, target, damage, ShotOf(by));
        else blows.Add(new LaneBlow { By = by.Id, ByPlayer = by.Owner, Target = target, Damage = damage });
    }

    /// <summary>
    /// A wave soldier's damage for one blow: varied by <see cref="LeagueLaneDef.BlowSpread"/> percent to either side.
    /// </summary>
    public int Spread(int damage)
    {
        int spread = Numbers.BlowSpread;
        return spread <= 0 ? damage : Math.Max(1, damage * (100 - spread + (int)World.Random.Next((uint)(2 * spread + 1))) / 100);
    }

    LaneAim? AimAt(EntityId id) => UnitById(id) is { } unit ? new(unit) : IsLaneBuilding(id) && World.Building(id) is { } b ? new(b) : null;

    /// <summary>
    /// Whether a unit lives or a lane building stands under the id.
    /// </summary>
    public bool Stands(EntityId id) => AimAt(id) is not null;

    // what the soldier it is drawn as shoots
    static ProjectileType ShotOf(LaneUnit unit) =>
        (unit.Look?.Definition as GoodDef)?.Soldier.ProjectileType is { } type and not ProjectileType.None ? type : ProjectileType.Arrow;

    /// <summary>
    /// A lane unit's shot at a unit or a lane building, a projectile of the base game's (<c>settler.ShootAt</c>): it flies as long as a bow's
    /// over the distance, and its damage lands (<see cref="UnitShot"/>) wherever the target went by then, or is lost when it is gone.
    /// </summary>
    public void Shoot(LaneUnit by, EntityId target, int damage, ProjectileType type = ProjectileType.Arrow)
    {
        if (AimAt(target) is not { } aim) return;
        if (aim.Unit is { } unit) by.ShootAt(unit, damage, type, LaneNames.UnitShot);
        else by.ShootAt(aim.Building!, damage, type, LaneNames.UnitShot);
    }

    /// <summary>
    /// A hit on a living lane unit or a lane building, by the target's own rule (<see cref="LaneUnit.Hurt"/>,
    /// <see cref="HurtBuilding"/>). False when there is none of the id, or a building that is protected.
    /// </summary>
    public bool Hit(EntityId target, int damage, EntityId by, int byPlayer)
    {
        if (UnitById(target) is not { } unit) return HurtBuilding(target, damage, by, byPlayer);
        unit.Hurt(damage, by, byPlayer);
        return true;
    }

    void LandBlows()
    {
        // by index: a death may strike back
        for (int i = 0; i < blows.Count; i++) Hit(blows[i].Target, blows[i].Damage, blows[i].By, blows[i].ByPlayer);
        blows.Clear();
    }
}

/// <summary>
/// A lane unit's blow that has landed and is not dealt yet (<see cref="LaneSystem.Strike"/>).
/// </summary>
public sealed class LaneBlow
{
    [Saved] public EntityId By = EntityId.None, Target = EntityId.None;
    [Saved] public int ByPlayer, Damage;
}
