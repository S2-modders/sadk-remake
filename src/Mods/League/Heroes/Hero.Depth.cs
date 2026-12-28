using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// The hero's recall (<c>HeroSystem.Recall.cs</c>).
/// </summary>
public sealed partial class Hero
{
    /// <summary>
    /// The tick its recall brings it home at; 0 for none under way.
    /// </summary>
    [Saved] public int HomeAtTick;

    /// <summary>
    /// Whether it stands still for its recall.
    /// </summary>
    public bool Recalling => HomeAtTick > 0;

    /// <summary>
    /// A step under way ends, then it stands: what a hero in its recall does in place of <see cref="Drive"/>.
    /// </summary>
    internal void Hold() => Halt();
}
