using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// What <see cref="IStepSpeedRule"/> is asked: a settler beginning a step (<c>Rough::BeginStep</c> S 00773a40 between cells,
/// <c>Fine::BeginStep</c> S 00773ec0 between fine positions).
/// </summary>
/// <param name="Player">the walker's owner</param>
/// <param name="Tribe">the owner's tribe (null for none)</param>
/// <param name="Settler">the walker's kind (from his profession's good)</param>
/// <param name="Profession">the walker's profession (his settler good)</param>
/// <param name="Fine">a fine step (inside a building's or a flag's surroundings), else a step between cells</param>
/// <param name="SlopeFactor">the slope factor the original gives the step (<c>SlopeRules.CellStepFactor</c> S 0052e250 /
/// <c>FineStepFactor</c>: 1.0 on flat ground and on water, 0.8 / 0.6 / 0.4 by the slope class)</param>
/// <param name="Speed">the walker's base speed (<c>cfg SettlerSpeed</c> times the owner's sacrifice factor of his kind,
/// S 00663310), float32</param>
/// <param name="OwnStreet">for a street carrier whose step starts on a cell of his own street (its two flags' cells among them),
/// that street's type (land, upgraded, water); null otherwise</param>
[ModApi]
public readonly record struct StepSpeedQuery(int Player, TribeDef? Tribe, SettlerType Settler, RegistryEntry Profession, bool Fine,
    float SlopeFactor, float Speed, StreetType? OwnStreet)
{
    /// <summary>
    /// The walker himself, for a rule whose answer hangs on what one settler is or holds: a mod's settler class with a pace of its own
    /// (<c>query.Walker is Runner { Pace: var pace }</c>), a wounded soldier. Read only: a rule changes nothing in it, and what it reads
    /// of a mod's class is saved with the settler (<c>[Saved]</c>), so the answer is the same on every machine and after a load. Null
    /// when the question is asked for no settler (a query a test or a tool makes).
    /// </summary>
    [ModApi(Since = "0.5")]
    public ISettlerView? Walker { get; init; }
}

/// <summary>
/// The answer of <see cref="IStepSpeedRule"/>: the step's slope factor and speed. The step rate is computed from them in the
/// original's float32 order (<see cref="Kernels.StepRate.Cell"/>: <c>1 / (distance / (factor × speed))</c>).
/// </summary>
[ModApi]
public readonly record struct StepSpeed(float SlopeFactor, float Speed);

/// <summary>
/// <c>movement.stepSpeed</c>: how fast a settler takes a step. The base game's (core.game, <see cref="OriginalStepSpeed"/>):
/// the original's slope factor and speed unchanged. A mod speeds up the carriers of upgraded streets of one tribe, or lets
/// them ignore the slope (<see cref="StepSpeedQuery.OwnStreet"/>, <c>net.streetUpgrade</c>), or gives its own settlers a pace
/// each (<see cref="StepSpeedQuery.Walker"/>):
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class RunnersPace(IStepSpeedRule below) : StepSpeedLayer(below)
/// {
///     public override StepSpeed Step(in StepSpeedQuery query)
///     {
///         var step = base.Step(query);
///         return query.Walker is Runner runner ? step with { Speed = step.Speed * runner.Percent / 100f } : step;
///     }
/// }
/// ]]></code>
/// It is asked at the start of every step, so a change of pace shows from the next step on.
/// </summary>
[ModApi]
[Slot("movement.stepSpeed")]
public interface IStepSpeedRule
{
    /// <summary>
    /// The step's slope factor and speed (the query's own two when nothing applies).
    /// </summary>
    StepSpeed Step(in StepSpeedQuery query);
}

/// <summary>
/// core.game's <c>movement.stepSpeed</c> (<see cref="IStepSpeedRule"/>): the original's slope factor and speed
/// (S 00773a40, S 00773ec0).
/// </summary>
[SlotImplementation]
public sealed class OriginalStepSpeed : IStepSpeedRule
{
    public StepSpeed Step(in StepSpeedQuery query) => new(query.SlopeFactor, query.Speed);
}
