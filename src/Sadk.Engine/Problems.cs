namespace Sadk.Engine;

/// <summary>
/// Where engine code that has no log of its own tells a problem it went on past: a part that threw and was left out
/// (docs/design-principles.md: a part that throws is logged and left out, the rest goes on). The game sends the lines to
/// its log (<see cref="Sink"/>); without a game they go to the standard error stream. Any thread may report.
/// </summary>
[ModApi(Since = "0.5")]
public static class Problems
{
    static Action<string> sink = Console.Error.WriteLine;

    /// <summary>
    /// What takes the lines; set once by the host program at its start.
    /// </summary>
    public static Action<string> Sink
    {
        get => Volatile.Read(ref sink);
        set => Volatile.Write(ref sink, value ?? Console.Error.WriteLine);
    }

    /// <summary>
    /// Reports a problem as one line.
    /// </summary>
    public static void Report(string line) => Sink(line);

    /// <summary>
    /// Reports what a part threw: who, what it was doing, and the exception with its stack.
    /// </summary>
    public static void Report(string what, Exception e) => Sink($"{what}: {e}");
}
