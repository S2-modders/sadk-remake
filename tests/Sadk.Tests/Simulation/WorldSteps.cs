using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Ticks of a world without a session around it.
/// </summary>
static class WorldSteps
{
    /// <summary>
    /// <paramref name="n"/> ticks, their events dropped; ends after the tick at which <paramref name="until"/> holds.
    /// </summary>
    public static void Step(this World world, int n = 1, Func<bool>? until = null)
    {
        for (int i = 0; i < n; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
            if (until?.Invoke() == true) return;
        }
    }

    /// <summary>
    /// <paramref name="n"/> ticks, their events left for the test to take.
    /// </summary>
    public static void StepKeeping(this World world, int n = 1)
    {
        for (int i = 0; i < n; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
        }
    }

    /// <summary>
    /// <paramref name="n"/> ticks and their events.
    /// </summary>
    public static List<SimEvent> StepEvents(this World world, int n = 1)
    {
        var events = new List<SimEvent>();
        for (int i = 0; i < n; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            events.AddRange(world.TakeEvents());
        }
        return events;
    }
}
