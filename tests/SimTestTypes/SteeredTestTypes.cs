using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A settler class of a mod's own that is steered, shoots and is removed in the tick (SteeredSettlerTests), as a mod of owner "test"
// brings it.

/// <summary>
/// The class of the good <see cref="Good"/>.
/// </summary>
[SlotImplementation(Name)]
public sealed class RunnerClass : ISettlerClass
{
    public const string Name = "test.runner", Good = "test.runner";

    public Settler Create(in SettlerInit init) => new Runner(init);

    public bool LeavesBuilding => false;
}

/// <summary>
/// Runs to <see cref="Goal"/> and stands there; what else it does is a test's <see cref="Do"/>, once, in its own update.
/// </summary>
public sealed class Runner(SettlerInit init) : SteeredSettler(init)
{
    public static readonly ModState Running = new("test.running"), Waving = new("test.waving");

    [Saved] public FinePos Goal = new(-1, -1);

    /// <summary>
    /// Its pace in percent of a settler's (<see cref="RunnersPace"/>).
    /// </summary>
    [Saved] public int Percent = 100;

    /// <summary>
    /// The updates it had, and the corners it turned at.
    /// </summary>
    [Saved] public int Updates, Turns;

    public Action<Runner>? Do { get; set; }

    public bool Walks => IsWalking;

    public void Wave(int ticks) => Act(ActionKinds.Work, ticks, Waving);

    public void StopWaving() => EndAct();

    public bool Steer(FinePos place) => SteerTo(place, Running);

    public bool Rest() => Halt(SettlerStates.Ready);

    protected override void UpdateState(int state)
    {
        Updates++;
        if (Do is { } now)
        {
            Do = null;
            now(this);
            return;
        }
        if (IsActing) return;
        if (Goal.X < 0) return;
        if (FinePos == Goal && !IsWalking) State = SettlerStates.Ready;
        else SteerTo(Goal, Running);
    }

    protected override void OnTurned(FinePos from, FinePos to) => Turns++;
}

/// <summary>
/// The pace of one settler, read from the walker of the question.
/// </summary>
[SlotImplementation]
public sealed class RunnersPace(IStepSpeedRule below) : StepSpeedLayer(below)
{
    public override StepSpeed Step(in StepSpeedQuery query)
    {
        var step = base.Step(query);
        return query.Walker is Runner runner ? step with { Speed = step.Speed * runner.Percent / 100f } : step;
    }
}

/// <summary>
/// The end of a runner's shot: whoever it hits is removed, whatever it is.
/// </summary>
[SlotImplementation(Name)]
public sealed class RunnersShotEnd : ProjectileEndKind
{
    public const string Name = "test.runnersShot";

    public override int Id => 6;

    public override bool Land(MilitarySystem military, Projectile projectile) =>
        military.World.Settler(projectile.Target.Settler) is { } hit && hit.Remove();
}
