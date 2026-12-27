namespace Sadk.Tests;

/// <summary>
/// What a piece of code allocates, for the tests of the hot paths ("once warm it allocates nothing").
/// <para>
/// <c>GC.GetAllocatedBytesForCurrentThread</c> also counts what the runtime itself allocates on the thread that happens to run: a
/// method compiled again, a table of its casts or generic lookups grown (2,120 and 7,560 bytes were seen, once in many full runs).
/// So the code runs before it is measured, and a pass that allocated is measured again, up to three in all: what the code allocates
/// it allocates in every pass, the runtime's own part comes once. The least pass counts.
/// </para>
/// </summary>
static class Allocation
{
    const int Passes = 3;

    /// <summary>
    /// The bytes one run of <paramref name="pass"/> allocates on this thread. The pass is run up to four times, so it must leave
    /// behind what it can start from again.
    /// </summary>
    /// <param name="pass">what is measured, a loop over the calls where one call is too little to see</param>
    /// <param name="warm">the runs before the first measured one, for buffers that grow to their size</param>
    public static long Of(Action pass, int warm = 1)
    {
        for (int i = 0; i < warm; i++) pass();
        long least = long.MaxValue;
        for (int i = 0; i < Passes && least != 0; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            pass();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return least;
    }

    /// <summary>
    /// The bytes one of <paramref name="calls"/> calls allocates, on average over a pass of them.
    /// </summary>
    public static long PerCall(int calls, Action call) => Of(() =>
    {
        for (int i = 0; i < calls; i++) call();
    }) / calls;
}

public sealed class AllocationTests
{
    [Fact]
    public void WhatEveryPassAllocatesIsFoundAndWhatOnePassAllocatesIsNot()
    {
        object? kept = null;
        int runs = 0;
        Assert.InRange(Allocation.Of(() => kept = new byte[1000]), 1000, 1100);
        // the runtime's part: the second measured pass allocates nothing
        Assert.Equal(0, Allocation.Of(() => { if (++runs == 2) kept = new byte[1000]; }));
        Assert.Equal(3, runs);
        // a pass that allocates more now and then still counts what it always allocates
        runs = 0;
        Assert.InRange(Allocation.Of(() => kept = new byte[++runs == 2 ? 9000 : 1000]), 1000, 1100);
        Assert.InRange(Allocation.PerCall(10, () => kept = new byte[1000]), 1000, 1100);
        GC.KeepAlive(kept);
    }
}
