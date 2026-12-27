using System.Diagnostics;
using System.Globalization;
using Godot;
using Sadk.Presentation.Diagnostics;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// What the particles cost in the display pass and in the 3D scene (<see cref="DisplayProofMode"/>, part <c>cost</c>): fields of
/// building fires and black smoke, in a release export (docs/remake/renderer.md §16.2).
/// </summary>
public sealed partial class DisplayProof
{
    async Task Cost()
    {
        NoStage();
        Plain();
        Shine(Look.Plain);
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Godot.Engine.MaxFps = 0;
        renderer.Camera.LookAtFromPosition(new Vector3(0, 60, 60), Vector3.Zero, Vector3.Up);
        Line("fires + smokes | way | emitters, particles, draws | particles on the main thread, median ms: begin, finish (worst); bytes a frame | frame ms | viewport cpu ms | gpu ms");
        foreach (var (fires, smokes) in new[] { (0, 0), (10, 10), (40, 20), (170, 0), (170, 120), (192, 192) })
        {
            await Measure(fires, smokes, true);
            // a match has more to do in a frame than its particles: the threads work beside it
            await Measure(fires, smokes, true, meanwhile: 3);
            await Measure(fires, smokes, false);
        }
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Enabled);
        Front();
    }

    async Task Measure(int fires, int smokes, bool inDisplay, double meanwhile = 0)
    {
        if (renderer.Display is not { } display) return;
        var viewport = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
        // the field hands its particles over right before the picture is drawn: what lies between is timed too
        long began = 0, allocatedBefore = 0;
        double finish = 0;
        long allocated = 0;
        void Finishing() => (began, allocatedBefore) = (Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread());
        void Finished() => (finish, allocated) = (Stopwatch.GetElapsedTime(began).TotalMilliseconds, allocated + GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
        display.Finishing += Finishing;
        var field = inDisplay ? new ParticleField(display, effects) : null;
        display.Finishing += Finished;
        var live = Fires(fires, smokes, inDisplay);
        var (frame, own, end, cpu, gpu) = (new List<double>(), new List<double>(), new List<double>(), new List<double>(), new List<double>());
        long bytes = 0;
        double t = 0;
        long last = Stopwatch.GetTimestamp();
        for (int f = 0; f < 700; f++)
        {
            long now = Stopwatch.GetTimestamp();
            double passed = (now - last) / (double)Stopwatch.Frequency;
            last = now;
            // the pool is full after a few seconds, however fast the frames are
            t += f < 500 ? 1 / 60.0 : passed;
            RenderGlobals.Set("sadk_time", (float)t);
            long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            field?.Frame(live, t, renderer.Camera, null, 0);
            double took = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (meanwhile > 0)
                for (long until = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(until).TotalMilliseconds < meanwhile;) Thread.SpinWait(50);
            await Frames(1);
            if (f < 520) continue;
            frame.Add(passed * 1000);
            own.Add(took);
            end.Add(finish);
            bytes += allocated;
            cpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport));
            gpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport));
        }
        var drawn = field?.Drawn ?? (live.Count, live.Sum(e => e.Drawn), live.Count);
        Line(string.Create(CultureInfo.InvariantCulture, $"{fires} + {smokes} | {(!inDisplay ? "3D scene" : meanwhile > 0 ? $"display pass, {meanwhile} ms of other work" : "display pass")} | {drawn.Emitters}, {drawn.Particles}, {drawn.Draws} | {Median(own):0.00}, {Median(end):0.00} ({own[^1] + end[^1]:0.00}), {bytes / own.Count} | {Median(frame):0.00} | {Median(cpu):0.00} | {Median(gpu):0.00}"));
        field?.Free();
        display.Finishing -= Finishing;
        display.Finishing -= Finished;
        NoLayers();
        await Frames(3);

        static double Median(List<double> of)
        {
            of.Sort();
            return of[of.Count / 2];
        }
    }

    // a field of building fires with black smoke over the first ones
    List<EffectEmitter> Fires(int fires, int smokes, bool inDisplay)
    {
        var live = new List<EffectEmitter>();
        for (int i = 0; i < Math.Max(fires, smokes); i++)
        {
            var at = new Vector3((i % 20 - 10) * 4, 0, (i / 20 - 5) * 4);
            if (i < fires) Make("BuildingFire", at);
            if (i < smokes) Make("BlackSmoke", at + Vector3.Up * 6);
        }
        return live;

        void Make(string name, Vector3 at)
        {
            if (effects.Get(name) is not { } fx) return;
            var e = new EffectEmitter { Position = at };
            scene.AddChild(e);
            e.Configure(fx, EmitterSetup.For(fx.Definition, 1), inDisplay ? null : effects.ProcessShader, (uint)live.Count, 0);
            live.Add(e);
        }
    }
}
