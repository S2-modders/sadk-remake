using Core.Game;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// The class of a wave's soldiers: the good <c>league.minion</c> names it.
/// </summary>
[SlotImplementation(LeagueNames.MinionClass)]
public sealed class WaveSoldierClass : ISettlerClass
{
    public Settler Create(in SettlerInit init) => new WaveSoldier(init);
}

/// <summary>
/// A soldier of a wave. It walks its team's way along the lane and attacks what it meets: the nearest enemy lane unit in its
/// sight, then the enemy's tower, then the headquarters (<see cref="LaneSystem.AimOf"/>). One that fights at close quarters walks
/// to a free place beside its target, one with a bow until the target is in its range (<see cref="LaneWalker.CloseIn"/>).
/// <para>
/// A blow takes <see cref="AttackTicks"/> ticks and lands <see cref="Windup"/> ticks after its start, when the weapon hits: the
/// soldier hands it to the lane (<see cref="LaneSystem.Strike"/>), which deals the damage after all settlers had their tick, so of
/// two soldiers who strike each other down in the same tick both fall, whichever comes first in the list.
/// </para>
/// </summary>
public sealed class WaveSoldier(SettlerInit init) : LaneWalker(init)
{
    /// <summary>
    /// Walking: along the lane or towards a target.
    /// </summary>
    public static readonly ModState Walking = new("league.walking");

    /// <summary>
    /// In a blow or a shot.
    /// </summary>
    public static readonly ModState Striking = new("league.striking");

    // the ticks it stands before it looks for a path again when it found none
    static int RestTicks => 10;

    // how near to its place at a way point it turns to the next one, in fine steps
    const int TurnsBefore = 3;

    /// <summary>
    /// What it is (<see cref="LeagueSoldierDef"/>).
    /// </summary>
    [Saved] public RegistryEntry? Definition;

    /// <summary>
    /// The damage of its blow, its reach, its sight and the ticks of a blow: its kind's when it left, its own from then on.
    /// </summary>
    [Saved] public int Damage, Range = 1, Sight, AttackTicks = 1;

    /// <summary>
    /// The number of its wave and its place in it, which keeps the wave's soldiers off each other's cells on the way.
    /// </summary>
    [Saved] public int Wave, Place;

    /// <summary>
    /// The way point it walks to next, counted from its own end of the lane (<see cref="LaneSystem.WayOf"/>).
    /// </summary>
    [Saved] public int Way;

    /// <summary>
    /// The unit or building it attacks; none on the way.
    /// </summary>
    [Saved] public EntityId Target = EntityId.None;

    [Saved] int restUntilTick;

    // the blow under way has landed: the rest of its ticks the soldier draws the weapon back
    [Saved] bool landed;

    protected override int StandingState => SettlerStates.Ready;

    protected override int WalkingState => Walking;

    /// <summary>
    /// The ticks from a blow's start until it lands (<see cref="LeagueSoldierDef.HitTicks"/>); without a number of its kind's the first hit
    /// time of the soldier it is drawn as (<c>gp_addHitTime</c>, the moment his clip strikes).
    /// </summary>
    public int Windup => Math.Clamp(Definition?.Definition is LeagueSoldierDef { HitTicks: > 0 } def ? def.HitTicks
        : (Look?.Definition as GoodDef)?.Soldier.HitTimes is { Count: > 0 } hits ? hits[0] : AttackTicks / 3, 1, Math.Max(1, AttackTicks));

    protected override void UpdateState(int state)
    {
        if (state == Striking)
        {
            if (!landed && !Lane.Stands(Target)) Drop();
            else if (!landed && Timer.Elapsed >= Windup)
            {
                landed = true;
                Lane.Strike(this, Target, Lane.Spread(Damage), Range);
            }
            if (IsActing) return;
            State = SettlerStates.Ready;
        }
        else if (IsActing) return;
        if (Lane.Winner >= 0) Halt();
        else if (Lane.AimOf(this) is { } aim) Attack(aim);
        else March();
    }

    // strikes a target in reach, else walks up to it
    void Attack(LaneAim aim)
    {
        Aim(aim.Id);
        if (System.World.Tick < restUntilTick) return;
        switch (CloseIn(aim, Range))
        {
            case Closing.Stands:
                Strike();
                break;
            case Closing.NoWay:
                Rest();
                break;
        }
    }

    void Strike()
    {
        landed = false;
        int now = System.World.Tick;
        System.World.Emit(new BlowBegins(Id, Target, now + Windup, now + AttackTicks));
        Act(ActionKinds.Work, AttackTicks, Striking);
    }

    // the one it strikes at is gone: the blow is not carried through
    void Drop()
    {
        EndAct();
        System.World.Emit(new BlowDropped(Id));
    }

    // on along the lane, in its wave's file; at its end it stands until the lane gives it a target
    void March()
    {
        Aim(EntityId.None);
        var way = Lane.WayOf(Team);
        Way = Lane.NextWay(Team, Way, Cell);
        // round the way point without a stop
        while (Way < way.Count && HexGrid.Distance(Stop, Lane.InFile(way[Way], Place)) <= TurnsBefore) Way++;
        if (Way >= way.Count)
        {
            Halt();
            return;
        }
        if (System.World.Tick < restUntilTick) return;
        if (Toward(Lane.InFile(way[Way], Place)) || Toward(HexGrid.SampleVertex(way[Way]))) return;
        Way++;
        Rest();
    }

    void Rest()
    {
        Halt();
        restUntilTick = System.World.Tick + RestTicks;
    }

    void Aim(EntityId target)
    {
        if (Target == target) return;
        Target = target;
        MarkRenderInputs();
    }

    /// <summary>
    /// Announced, then down by the base game's dying path (<see cref="Settler.Kill"/>), so it is seen to fall. It leaves the
    /// settlers' list in their next tick, which makes a death safe inside another settler's tick.
    /// </summary>
    protected override void Die(EntityId by, int byPlayer)
    {
        System.World.Emit(new LaneUnitDied(Id, Owner, IsHero, by, byPlayer, Cell));
        Kill();
    }

    /// <summary>
    /// What it faces in a fight.
    /// </summary>
    public override FinePos? OpponentPosition =>
        !Target.IsValid ? null : System.ById(Target)?.FinePos ?? System.World.Building(Target)?.FinePos;

    public override bool RenderInputsFollowMovement => base.RenderInputsFollowMovement || Target.IsValid;
}
