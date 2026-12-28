using Core.Game;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// What a hero is about: nothing, a walk to a cell, an attack on a unit or building.
/// </summary>
public enum HeroOrder { None, Move, Attack, AttackMove }

/// <summary>
/// The hero's settler class (<c>league.hero</c> in <c>defs/heroes.xml</c>); it appears where it is made, out of no building.
/// </summary>
[SlotImplementation(LeagueNames.HeroClass)]
public sealed partial class HeroClass : ISettlerClass
{
    public Settler Create(in SettlerInit init) => new Hero(init);

    public bool LeavesBuilding => false;
}

/// <summary>
/// A player's hero on the lane. It carries out its order: the settler's tick (<see cref="UpdateState"/>) only ends what has run
/// out, and <see cref="Drive"/>, which the <see cref="HeroSystem"/> calls after every settler has moved, walks and strikes.
/// How it walks and closes in is <see cref="LaneWalker"/>'s.
/// </summary>
public sealed partial class Hero(SettlerInit init) : LaneWalker(init)
{
    /// <summary>
    /// Standing, walking over the map, in the swing of a basic attack.
    /// </summary>
    public static readonly ModState Standing = new("league.hero.standing"), Walking = new("league.hero.walking"),
        Striking = new("league.hero.striking");

    /// <summary>
    /// The champ it is (a <see cref="LeagueChampDef"/>'s key).
    /// </summary>
    [Saved] public string Champ = "";

    /// <summary>
    /// The damage and reach of its basic attack and the ticks between two, from its champ and what it carries.
    /// </summary>
    [Saved] public int Damage, Range, AttackTicks;

    /// <summary>
    /// Its order, the cell it goes to and the unit or building it attacks.
    /// </summary>
    [Saved] public HeroOrder Order;

    /// <inheritdoc cref="Order"/>
    [Saved] public MapPos Goal = MapPos.None;

    /// <inheritdoc cref="Order"/>
    [Saved] public EntityId Target = EntityId.None;

    /// <summary>
    /// The attack is its answer to a hit while it stood idle: where it stood then (none for an attack that was ordered).
    /// It follows no farther than <see cref="LeagueHeroRulesDef.Chase"/> from there.
    /// </summary>
    [Saved] public MapPos Post = MapPos.None;

    /// <summary>
    /// Where an attack-move leads (<see cref="HeroOrder.AttackMove"/>): the hero walks there and fights every enemy that comes
    /// into its sight on the way, then walks on.
    /// </summary>
    [Saved] public MapPos March = MapPos.None;

    /// <summary>
    /// The next basic attack is possible from this tick on.
    /// </summary>
    [Saved] public int NextStrikeTick;

    /// <summary>
    /// Until this tick the enemy's soldiers and tower do not see it.
    /// </summary>
    [Saved] public int UnseenUntilTick;

    // the cell it explored from last
    [Saved] MapPos explored = MapPos.None;

    // the blow under way: what it is aimed at (none: no blow, or it has landed) and when it lands
    [Saved] EntityId struckAt = EntityId.None;
    [Saved] int landsAtTick;

    // of the ticks between two attacks the share, in percent, until a blow lands
    const int WindupPercent = 30;

    // how near to the end of a move it looks whether somebody stands there, in fine steps
    const int ArrivalSteps = 2 * LaneSystem.FineSteps;

    public override bool IsHero => true;

    public override bool Targetable => Alive && System.World.Tick >= UnseenUntilTick;

    protected override int StandingState => Standing;

    protected override int WalkingState => Walking;

    protected override int SlowestPercent => Heroes.Numbers.MinSpeed;

    HeroSystem Heroes => System.World.System<HeroSystem>();

    /// <summary>
    /// The ticks from the start of a basic attack until it lands or its shot leaves. Another order before that breaks it off; after
    /// it the hero may walk on at once, the next attack waits for <see cref="NextStrikeTick"/> all the same.
    /// </summary>
    public int Windup => Math.Max(1, AttackTicks * WindupPercent / 100);

    protected override void UpdateState(int state)
    {
        if (state == SettlerStates.Ready || state == Walking && !IsWalking || state == Striking && !IsActing) State = Standing;
    }

    /// <summary>
    /// A new order; the old one is forgotten. The hero sets about it at once, not only when its turn in the tick comes.
    /// </summary>
    internal void Give(HeroOrder order, MapPos goal, EntityId target, MapPos post)
    {
        Take(order, goal, target, post);
        Drive();
    }

    void Take(HeroOrder order, MapPos goal, EntityId target, MapPos post)
    {
        Order = order;
        Goal = goal;
        Target = target;
        Post = post;
        March = MapPos.None;
    }

    /// <summary>
    /// The order to walk to a cell and fight what it meets on the way.
    /// </summary>
    internal void GiveMarch(MapPos to)
    {
        Take(HeroOrder.AttackMove, MapPos.None, EntityId.None, MapPos.None);
        March = to;
        Drive();
    }

    /// <summary>
    /// One tick of its order.
    /// </summary>
    internal void Drive()
    {
        if (!Alive) return;
        if (explored != Cell)
        {
            explored = Cell;
            Heroes.Explore(Cell, Heroes.Numbers.Explore, Owner);
        }
        switch (Order)
        {
            case HeroOrder.Move:
                DropBlow();
                Goal = FreeEnd(Goal);
                if (!GoTo(Goal)) Rest();
                break;
            case HeroOrder.Attack:
                if (!Engage()) Rest();
                break;
            case HeroOrder.AttackMove:
                Advance();
                break;
            default:
                DropBlow();
                Halt();
                break;
        }
    }

    // an attack-move: the nearest enemy in sight is fought, as the computer's hero chooses it; with none it walks on to where
    // it was sent and rests there
    void Advance()
    {
        // the same order again, or an enemy that comes nearer, does not break off the blow it is in; one in reach stays the target
        if (struckAt.IsValid) Target = struckAt;
        if (Heroes.TargetOf(this, Target) is not { } held || held.Aim.FineDistance(Stop) > held.Aim.Reach(Range)) Target = Heroes.NearestEnemy(this)?.Id ?? EntityId.None;
        if (Target.IsValid && Engage()) return;
        DropBlow();
        Target = EntityId.None;
        March = FreeEnd(March);
        if (!GoTo(March)) Rest();
    }

    // walks to the cell; false once it stands there, or when no way leads there
    bool GoTo(MapPos cell)
    {
        var end = HexGrid.SampleVertex(cell);
        return (IsWalking || FinePos != end) && Toward(end);
    }

    // where a move ends: the cell, or the nearest to it that nobody else stands on, looked for shortly before it is there
    MapPos FreeEnd(MapPos cell)
    {
        if (HexGrid.Distance(Stop, HexGrid.SampleVertex(cell)) > ArrivalSteps) return cell;
        var taken = Lane.TakenPlaces(this);
        foreach (var c in HexGrid.Spiral(cell, 3))
            if (Lane.IsWalkable(c) && LaneSystem.IsFree(HexGrid.SampleVertex(c), taken)) return c;
        return cell;
    }

    // strikes its target or closes in on it; false when there is none to fight or no way leads to it
    bool Engage()
    {
        if (Heroes.TargetOf(this, Target) is not { } target || !Post.IsNone && HexGrid.Distance(target.Cell, Post) > Heroes.Numbers.Chase)
        {
            DropBlow();
            return false;
        }
        int now = System.World.Tick;
        if (struckAt.IsValid && struckAt == target.Id)
        {
            if (now < landsAtTick) return true;
            struckAt = EntityId.None;
            Heroes.Strike(this, target);
            return true;
        }
        DropBlow();
        switch (CloseIn(target.Aim, Range))
        {
            case Closing.NoWay:
                return false;
            case not Closing.Stands:
                return true;
        }
        if (now < NextStrikeTick) return true;
        NextStrikeTick = now + AttackTicks;
        landsAtTick = now + Windup;
        struckAt = target.Id;
        LookAt = target.Cell;
        Act(ActionKinds.Work, AttackTicks, Striking);
        System.World.Emit(new BlowBegins(Id, target.Id, landsAtTick, NextStrikeTick));
        return true;
    }

    // a blow that has not landed is broken off, and the next may begin at once
    void DropBlow()
    {
        if (!struckAt.IsValid) return;
        struckAt = EntityId.None;
        NextStrikeTick = System.World.Tick;
        EndAct();
        if (State == Striking) State = Standing;
        System.World.Emit(new BlowDropped(Id));
    }

    void Rest() => Take(HeroOrder.None, MapPos.None, EntityId.None, MapPos.None);

    /// <summary>
    /// A hit; an idle hero turns on the unit that hit it.
    /// </summary>
    public override int Hurt(int damage, EntityId by, int byPlayer)
    {
        int taken = base.Hurt(damage, by, byPlayer);
        if (Alive && Order == HeroOrder.None && System.World.Settler(by) is LaneUnit { Alive: true } unit && unit.Team != Team)
            Take(HeroOrder.Attack, MapPos.None, by, Cell);
        return taken;
    }
}
