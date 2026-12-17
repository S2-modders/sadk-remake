using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Godot;

// Issue #3 probe: a constant tone through Godot's own player (AudioStreamOggVorbis.LoadFromBuffer on a "Music" bus, as
// GodotSoundOutput plays music) while the load is simulated by spinning threads, a long collection and a long frame.
// Every phase is logged with CLOCK_MONOTONIC (Stopwatch on Linux) so the recorder's gaps can be matched to it.
public partial class Probe : Node
{
    static readonly int N = System.Environment.ProcessorCount;
    static readonly int Cap = Math.Max(1, N - 2);
    StreamWriter log = null!;
    readonly List<(string Name, double Seconds, Action Begin, Action? Frame, Action? End)> phases = new();
    int phase = -1;
    double phaseStart;
    double t;
    volatile bool stop;
    readonly List<Task> running = new();
    object? held;
    ParallelOptions opts = new();
    ConcurrentExclusiveSchedulerPair? pair;

    void Log(string what)
    {
        long ns = Stopwatch.GetTimestamp() * (1_000_000_000L / Stopwatch.Frequency);
        log.WriteLine($"EVT {ns} {what}");
        log.Flush();
        GD.Print($"EVT {ns} {what}");
    }

    static void Spin(double ms)
    {
        long until = Stopwatch.GetTimestamp() + (long)(ms * Stopwatch.Frequency / 1000);
        double x = 1;
        while (Stopwatch.GetTimestamp() < until) x = Math.Sqrt(x + 1.5);
        if (x < 0) GD.Print("");
    }

    // a loader: a Task.Run worker that lays one parallel batch after the other (StreetLayer's layWork, the terrain workers)
    Task Loader(Func<ParallelOptions> options) => Task.Run(() =>
    {
        while (!stop) Parallel.For(0, 64, options(), _ => { Spin(2); Interlocked.Increment(ref items); });
    });

    // the world build: one thread busy for three seconds, allocating as a build does
    Action WorldBuild = () =>
    {
        var garbage = new List<byte[]>();
        // a real build ends by itself: three seconds of work, waiting for nobody
        var built = Stopwatch.StartNew();
        while (!(Volatile.Read(ref stopFlag)) && built.Elapsed.TotalSeconds < 3)
        {
            Spin(1);
            garbage.Add(new byte[256]);
            if (garbage.Count > 10000) garbage.Clear();
        }
    };
    static bool stopFlag;

    void StartLoad(string mode)
    {
        stop = false;
        stopFlag = false;
        if (mode == "unlimited") opts = new ParallelOptions();
        else if (mode == "perloop") opts = new ParallelOptions { MaxDegreeOfParallelism = Cap };
        else
        {
            pair = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, Cap);
            opts = new ParallelOptions { MaxDegreeOfParallelism = Cap, TaskScheduler = pair.ConcurrentScheduler };
        }
        items = 0; frames = 0;
        int loaders = int.TryParse(System.Environment.GetEnvironmentVariable("LOADERS"), out var l) ? l : 2;
        for (int k = 0; k < loaders; k++) running.Add(Loader(() => opts));
        running.Add(mode == "shared"
            ? Task.Factory.StartNew(WorldBuild, CancellationToken.None, TaskCreationOptions.HideScheduler, pair!.ConcurrentScheduler)
            : Task.Run(WorldBuild));
    }

    void LoadFrame() { Parallel.For(0, 4 * N, opts, _ => Spin(3)); frames++; }
    static long items; int frames;

    void EndLoad()
    {
        stop = true;
        stopFlag = true;
        Task.WaitAll(running.ToArray());
        running.Clear();
        Log($"throughput loader-items {items} main-frames {frames}");
    }

    public override void _Ready()
    {
        var path = OS.GetEnvironment("PROBE_LOG");
        log = new StreamWriter(path.Length > 0 ? path : "probe-events.log");
        Log($"cores {N} cap {Cap} gc-server {System.Runtime.GCSettings.IsServerGC} latency {System.Runtime.GCSettings.LatencyMode} mix-rate {AudioServer.GetMixRate()} output-latency {AudioServer.GetOutputLatency():0.000} driver {AudioServer.GetDriverName()}");
        AudioServer.AddBus();
        int bus = AudioServer.BusCount - 1;
        AudioServer.SetBusName(bus, "Music");
        AudioServer.SetBusSend(bus, "Master");
        var tone = OS.GetEnvironment("PROBE_TONE");
        var bytes = File.ReadAllBytes(tone.Length > 0 ? tone : ProjectSettings.GlobalizePath("res://tone.ogg"));
        var stream = AudioStreamOggVorbis.LoadFromBuffer(bytes);
        stream.Loop = true;
        var player = new AudioStreamPlayer { Stream = stream, Bus = "Music" };
        AddChild(player);
        player.Play();
        Log("play");

        void Load(string mode, double s) => phases.Add(($"load-{mode}", s, () => StartLoad(mode), LoadFrame, EndLoad));
        void Idle(double s) => phases.Add(("idle", s, () => { }, null, null));
        Idle(3);
        Load("unlimited", 6);
        Idle(2);
        Load("perloop", 6);
        Idle(2);
        Load("shared", 6);
        Idle(2);
        phases.Add(("gc", 1, () =>
        {
            // a graph of small objects as a loaded match holds, then the full blocking collection of a load's end
            var graph = new object[4_000_000];
            for (int i = 0; i < graph.Length; i++) graph[i] = new object[] { i, new byte[24] };
            held = graph;
            var sw = Stopwatch.StartNew();
            Log("gc-begin");
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            Log($"gc-end {sw.Elapsed.TotalMilliseconds:0.0} ms");
            held = null;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            Log($"gc2-end");
        }, null, null));
        Idle(2);
        phases.Add(("stall", 1, () => { Log("stall-begin"); Thread.Sleep(300); Log("stall-end"); }, null, null));
        Idle(3);
    }

    public override void _Process(double delta)
    {
        t += delta;
        if (phase >= 0 && t - phaseStart >= phases[phase].Seconds)
        {
            phases[phase].End?.Invoke();
            Log($"end {phases[phase].Name}");
            phase++;
            if (phase >= phases.Count) { Log("quit"); log.Flush(); GetTree().Quit(); return; }
            phaseStart = t;
            Log($"begin {phases[phase].Name}");
            phases[phase].Begin();
            return;
        }
        if (phase < 0)
        {
            phase = 0;
            phaseStart = t;
            Log($"begin {phases[0].Name}");
            phases[0].Begin();
            return;
        }
        if (phases[phase].Frame is { } f)
        {
            var sw = Stopwatch.StartNew();
            f();
            if (sw.Elapsed.TotalMilliseconds > 50) Log($"long-frame {sw.Elapsed.TotalMilliseconds:0.0} ms");
        }
    }
}
