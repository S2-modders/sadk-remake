namespace Sadk.Presentation.Rendering;

/// <summary>
/// The threads the presentation's background work takes together while a map loads and a match runs: the parallel loops (the
/// terrain's normals and bakes, the shore field, the ground occlusion, the terrain's level of detail, the streets' lays) and
/// the world's build (<see cref="Run{T}"/>). They share one scheduler that runs at most <see cref="MaxThreads"/> of their
/// tasks at once, every core but two: the two left are for the threads that must keep running, the main thread's frame and
/// Godot's audio mixing thread, which decodes the streamed music (issue #3).
/// <para>
/// The limit holds for all of them together, not per loop: two loops that overlap share the same <see cref="MaxThreads"/>.
/// A thread that starts a loop does not run its bodies itself; it waits while the scheduler's threads do. A loop started
/// inside a task of the scheduler (a loop nested in a loop) runs its bodies inline on that task's thread, so nesting cannot
/// deadlock. What can: a task of the scheduler that blocks on work queued behind it on the same scheduler without waiting
/// for that task itself (an <c>await</c> continuation of code that captured the scheduler); <see cref="Run{T}"/> hides the
/// scheduler from the work it runs for that reason. Not limited: Godot's own worker pool (shader compilation, the terrain's
/// group tasks of <c>GodotTerrainWorkers</c>), the editor's and the converter's loops, and the <see cref="FrameLoop"/>.
/// </para>
/// </summary>
public static class ParallelWork
{
    /// <summary>
    /// The threads the presentation's background work takes at once: <see cref="Environment.ProcessorCount"/> − 2, at least 1.
    /// </summary>
    public static int MaxThreads { get; } = Math.Max(1, Environment.ProcessorCount - 2);

    /// <summary>
    /// The one scheduler of all of it: the concurrent half of a <see cref="ConcurrentExclusiveSchedulerPair"/> over the thread
    /// pool, limited to <see cref="MaxThreads"/>.
    /// </summary>
    public static TaskScheduler Scheduler { get; } =
        new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, MaxThreads).ConcurrentScheduler;

    /// <summary>
    /// The options every <see cref="Parallel.For(int, int, ParallelOptions, Action{int})"/> of the presentation passes: one
    /// shared instance on <see cref="Scheduler"/>, so a loop allocates nothing for them.
    /// </summary>
    public static ParallelOptions Options { get; } = new() { TaskScheduler = Scheduler };

    /// <summary>
    /// A long piece of work on <see cref="Scheduler"/> (the world's build): it holds one of the <see cref="MaxThreads"/> while
    /// it runs. The scheduler is hidden from the work (<see cref="TaskCreationOptions.HideScheduler"/>): code inside it that
    /// starts tasks or loops of its own without naming a scheduler, or awaits and then blocks (the map script's compilation
    /// blocks on Roslyn's analysers), gets the thread pool's, so nothing of it queues behind the slot the work itself holds.
    /// With one thread (<see cref="MaxThreads"/> = 1, two or three cores) the presentation's loops wait while it runs.
    /// </summary>
    public static Task<T> Run<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.DenyChildAttach | TaskCreationOptions.HideScheduler, Scheduler);
}

/// <summary>
/// A parallel loop inside a frame: the caller runs the body itself together with the thread pool's threads that come to help, and
/// returns when all of it is done. For work of a fraction of a millisecond up to a few, every frame: it allocates nothing, and
/// it never waits for a helper that has not begun, so on a busy machine the caller just does more of it. (The loops of
/// <see cref="ParallelWork"/> allocate their tasks and leave the caller waiting.) The caller can also start the loop early in the
/// frame (<see cref="Start"/>), do something else and come back for the result (<see cref="Finish"/>). One loop runs at a time, and
/// its body must not start it again. What the body throws reaches the caller, wherever it was thrown.
/// </summary>
public sealed class FrameLoop
{
    // helpers inside the running loop; far below zero while none may come in
    const int Closed = int.MinValue / 2;

    readonly Helper[] helpers;
    Action<int>? body;
    int count, next, inside = Closed;
    Exception? failed;

    // queued to the pool at most once at a time; one that comes late helps the loop that runs then, or leaves
    sealed class Helper(FrameLoop loop) : IThreadPoolWorkItem
    {
        public int Queued;

        public void Execute()
        {
            Volatile.Write(ref Queued, 0);
            for (int seen = Volatile.Read(ref loop.inside); seen >= 0;)
            {
                int now = Interlocked.CompareExchange(ref loop.inside, seen + 1, seen);
                if (now == seen)
                {
                    try { loop.Work(); }
                    catch (Exception e) { loop.failed = e; }
                    Interlocked.Decrement(ref loop.inside);
                    return;
                }
                seen = now;
            }
        }
    }

    public FrameLoop()
    {
        helpers = new Helper[ParallelWork.MaxThreads - 1];
        for (int i = 0; i < helpers.Length; i++) helpers[i] = new Helper(this);
    }

    /// <summary>
    /// Runs <paramref name="body"/> for 0 .. <paramref name="count"/> - 1, each once, in no order. (A delegate kept in a field: a
    /// lambda with a closure would be made anew every frame.)
    /// </summary>
    public void Run(int count, Action<int> body)
    {
        Start(count, body, 1);
        Finish();
    }

    /// <summary>
    /// The helpers begin with <paramref name="body"/> for 0 .. <paramref name="count"/> - 1 while the caller goes on;
    /// <see cref="Finish"/> has to follow. <paramref name="spared"/> pieces are left for the caller to begin with.
    /// </summary>
    [Sadk.Engine.HotPath]
    public void Start(int count, Action<int> body, int spared = 0)
    {
        (this.count, this.body, next, failed) = (count, body, 0, null);
        Volatile.Write(ref inside, 0);
        int wanted = Math.Min(helpers.Length, count - spared);
        for (int i = 0; i < wanted; i++)
            if (Interlocked.Exchange(ref helpers[i].Queued, 1) == 0) ThreadPool.UnsafeQueueUserWorkItem(helpers[i], preferLocal: false);
    }

    /// <summary>
    /// The caller does what is left of the loop that was started, and returns when all of it is done.
    /// </summary>
    [Sadk.Engine.HotPath]
    public void Finish()
    {
        try { Work(); }
        finally
        {
            // nobody comes in any more; the ones inside are at their last piece
            Interlocked.Add(ref inside, Closed);
            var wait = new SpinWait();
            while (Volatile.Read(ref inside) != Closed) wait.SpinOnce(sleep1Threshold: -1);
            this.body = null;
        }
        if (failed is null) return;
        var e = failed;
        failed = null;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e);
    }

    void Work()
    {
        var run = body!;
        int end = count;
        for (int i; (i = Interlocked.Increment(ref next) - 1) < end;) run(i);
    }
}
