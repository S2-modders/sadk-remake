namespace Sadk.Presentation.Rendering;

/// <summary>
/// The threads the client's loading work takes at once: every core but two, at least one, for all of it together. The
/// presentation's parallel loops (the terrain's normals and bakes, the shore field, the ground occlusion, the streets' lays)
/// and the world's build (<c>MatchMode</c>) all run on one limited <see cref="Scheduler"/>, so loops that overlap (a worker's
/// batch beside the main thread's) share the budget instead of each taking it whole. The two cores left are for the threads
/// that must keep running while a map loads: the main thread's frame and Godot's audio mixing thread (issue #3).
/// <para>
/// No wait on this scheduler can close a cycle: a loop called from one of its own threads (a loop inside a loop's body) runs on
/// that thread, which the scheduler lets inline; a loop called from any other thread (the main thread, a <c>Task.Run</c>
/// worker) only waits for the scheduler's threads, and nothing that runs on them waits for those callers. The world's build
/// waits inside itself (Roslyn compiling a map's C# script: <c>GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult()</c>), so
/// it runs with <see cref="TaskCreationOptions.HideScheduler"/>: what it starts goes to the thread pool, never into this queue
/// behind the slot it holds itself (with one slot, a deadlock).
/// </para>
/// <para>
/// The cost: a loop's caller that is not one of the scheduler's threads does not take part in its loop (the scheduler does
/// not inline a foreign thread's work), and the world's build holds one slot while it runs; the loops it overlaps share what
/// is left (performance.md §1).
/// </para>
/// </summary>
public static class ParallelWork
{
    /// <summary>
    /// The threads the loading work takes together: <see cref="Environment.ProcessorCount"/> − 2, at least 1.
    /// </summary>
    public static int MaxThreads { get; } = Math.Max(1, Environment.ProcessorCount - 2);

    static readonly ConcurrentExclusiveSchedulerPair Pair = new(TaskScheduler.Default, MaxThreads);

    /// <summary>
    /// The one limited scheduler of the loading work: at most <see cref="MaxThreads"/> of its tasks run at once, on the thread
    /// pool's threads.
    /// </summary>
    public static TaskScheduler Scheduler => Pair.ConcurrentScheduler;

    /// <summary>
    /// The options every <see cref="Parallel.For(int, int, ParallelOptions, Action{int})"/> of the presentation passes: one
    /// shared instance on <see cref="Scheduler"/>, so a loop allocates nothing for them.
    /// </summary>
    public static ParallelOptions Options { get; } = new() { MaxDegreeOfParallelism = MaxThreads, TaskScheduler = Pair.ConcurrentScheduler };

    /// <summary>
    /// A long piece of work (the world's build) on <see cref="Scheduler"/>, holding one of its slots while it runs. The work's
    /// own tasks and continuations go to the thread pool (<see cref="TaskCreationOptions.HideScheduler"/>), so a blocking wait
    /// inside it cannot wait for a slot it holds itself.
    /// </summary>
    public static Task<T> Run<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.HideScheduler, Scheduler);
}
