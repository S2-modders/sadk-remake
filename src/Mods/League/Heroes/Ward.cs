using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// The ward's settler class (<c>league.ward</c> in <c>defs/heroes.xml</c>).
/// </summary>
[SlotImplementation(LeagueNames.WardClass)]
public sealed class WardClass : ISettlerClass
{
    public Settler Create(in SettlerInit init) => new Ward(init);

    public bool LeavesBuilding => false;
}

/// <summary>
/// The marmot that keeps a watchful eye: it stands where it was put until its time is over, a second one is put down or an
/// enemy hero hits it. The enemy's soldiers and tower leave it alone.
/// </summary>
public sealed class Ward(SettlerInit init) : LaneUnit(init)
{
    /// <summary>
    /// It stands and watches.
    /// </summary>
    public static readonly ModState Watching = new("league.ward.watching");

    /// <summary>
    /// It goes home at this tick.
    /// </summary>
    [Saved] public int UntilTick;

    public override bool Targetable => false;

    protected override void UpdateState(int state)
    {
        if (state == SettlerStates.Ready) State = Watching;
    }

    /// <summary>
    /// Any hit of an enemy hero chases it off; nothing else touches it.
    /// </summary>
    public override int Hurt(int damage, EntityId by, int byPlayer)
    {
        if (!Alive || byPlayer == Owner || System.World.Settler(by) is not Hero) return 0;
        int taken = Life;
        Life = 0;
        UntilTick = System.World.Tick;   // the heroes' tick takes it away (a hit may come from anywhere, another settler's tick too)
        return taken;
    }
}
