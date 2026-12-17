namespace Sadk.Presentation.Rendering;

/// <summary>
/// How many threads the presentation's parallel loops (the terrain's normals and bakes, the shore field, the ground occlusion,
/// the streets' lays) take at once: every core but two, at least one. The two left are for the threads that must keep running
/// while a map loads: the main thread's frame and Godot's audio mixing thread, which decodes the streamed music; with every core
/// busy, the mixer is not scheduled in time and the music stutters (issue #3).
/// </summary>
public static class ParallelWork
{
    /// <summary>
    /// The threads a parallel loop of the presentation may take: <see cref="Environment.ProcessorCount"/> − 2, at least 1.
    /// </summary>
    public static int MaxThreads { get; } = Math.Max(1, Environment.ProcessorCount - 2);

    /// <summary>
    /// The options every <see cref="Parallel.For(int, int, ParallelOptions, Action{int})"/> of the presentation passes: one
    /// shared instance, so a loop allocates nothing for them.
    /// </summary>
    public static ParallelOptions Options { get; } = new() { MaxDegreeOfParallelism = MaxThreads };
}
