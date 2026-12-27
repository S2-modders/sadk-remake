using System.Diagnostics;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Presentation.Rendering;
using Sadk.Formats.Effects;
using Sadk.Tests.Lua;
using Xunit.Abstractions;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The particles computed on the processor for the display pass (<see cref="ParticleBodies"/>; docs/remake/renderer.md §16.2;
/// the original's rules in sadk-resurrected docs/sim/particles.md §3.3 to §3.8), over the shipped effects.
/// </summary>
public sealed class ParticleBodiesTests(ITestOutputHelper output)
{
    const float Frame = 1 / 60f;

    static string Effects => Path.Combine(InstallationFactAttribute.Root, "data", "game", "scripts", "effects");
    static PfxFile Effect(string name) => PfxFile.Load(Path.Combine(Effects, name + ".pfx"));
    static ParticleBodies Bodies(PfxFile f, Transform3D at, float share = 1) => new(f, EmitterSetup.For(f, share), at);

    readonly ParticleScratch scratch = new();

    // what an emitter showed when it was updated last
    ShownParticle[] Shown(ParticleBodies b)
    {
        b.Again(scratch);
        return scratch.Shown.ToArray();
    }

    [InstallationFact]
    public void EveryParticleStaysInTheBoxItsEmitterIsCulledBy()
    {
        int seen = 0;
        foreach (var path in Directory.GetFiles(Effects, "*.pfx"))
        {
            var f = PfxFile.Load(path);
            var s = EmitterSetup.For(f);
            var b = Bodies(f, Transform3D.Identity);
            for (int i = 0; i < 240; i++)
            {
                b.Update(i * 0.05f, true, Transform3D.Identity, scratch);
                // the particles' own cubes: Box holds the emitter's place as well, as the original's bounds do
                foreach (var p in scratch.Shown)
                {
                    var half = Vector3.One * (MathF.Abs(p.Size) / 2);
                    var (lo, hi) = (p.Position - half, p.Position + half);
                    Assert.True(lo.X >= s.BoundsMin.X - 0.01f && lo.Y >= s.BoundsMin.Y - 0.01f && lo.Z >= s.BoundsMin.Z - 0.01f
                                && hi.X <= s.BoundsMax.X + 0.01f && hi.Y <= s.BoundsMax.Y + 0.01f && hi.Z <= s.BoundsMax.Z + 0.01f,
                        $"{Path.GetFileName(path)} at {i * 0.05f:0.00} s: {lo} .. {hi} outside {s.BoundsMin} .. {s.BoundsMax}");
                    seen++;
                }
            }
        }
        Assert.True(seen > 10000, $"only {seen} particles looked at");
    }

    [InstallationFact]
    public void AnEndlessEffectShowsItsWholePoolUntilItIsStopped()
    {
        // BuildingFire: 59 particles of 1.8 s, one every 0.015 s and more, without an end
        var b = Bodies(Effect("BuildingFire"), Transform3D.Identity);
        float t = 0;
        for (; t < 10; t += Frame) b.Update(t, true, Transform3D.Identity, scratch);
        Assert.Equal(59, b.Count);
        // off, the flying ones end their cycle and none starts another
        for (float end = t + 4; t < end; t += Frame) b.Update(t, false, Transform3D.Identity, scratch);
        Assert.Equal(0, b.Count);
        // on again, they come back (Particle::Update S 004f16c0: spawned, a cycle after the time that passed)
        for (float end = t + 4; t < end; t += Frame) b.Update(t, true, Transform3D.Identity, scratch);
        Assert.Equal(59, b.Count);
    }

    [InstallationFact]
    public void AnEffectOfOneLoopEnds()
    {
        var b = Bodies(Effect("DemolitionDust"), Transform3D.Identity);
        int most = 0;
        float t = 0;
        for (; t < 60; t += Frame)
        {
            b.Update(t, true, Transform3D.Identity, scratch);
            most = Math.Max(most, b.Count);
        }
        Assert.True(most > 25, $"{most} of 50 at once");
        Assert.Equal(0, b.Count);
    }

    [InstallationFact]
    public void TheSameStartAndFramesGiveTheSameParticlesAndAnotherPlaceOthers()
    {
        var f = Effect("WhiteSmoke");
        var here = new Transform3D(Basis.Identity, new Vector3(10, 2, -30));
        var (a, b, c) = (Bodies(f, here), Bodies(f, here), Bodies(f, here));
        for (int i = 0; i < 400; i++)
        {
            a.Update(i * Frame, true, here, scratch);
            b.Update(i * Frame, true, here, scratch);
        }
        Assert.NotEqual(0, a.Count);
        Assert.Equal(Shown(a), Shown(b));
        // half of the pool at the low detail: the same particles, every second one
        var half = Bodies(f, here, 0.5f);
        for (int i = 0; i < 400; i++) half.Update(i * Frame, true, here, scratch);
        Assert.True(half.Count > 0 && half.Count < a.Count);
        Assert.All(Shown(half), p => Assert.Contains(p with { Number = 0 }, Shown(a).Select(q => q with { Number = 0 })));
        // out of view for ten seconds: caught up in one step, as many as ever
        c.Update(0, true, here, scratch);
        c.Update(10, true, here, scratch);
        c.Update(10 + Frame, true, here, scratch);
        Assert.Equal(a.Count, c.Count);
    }

    /// <summary>
    /// An attached view draws the particles the main view was updated with (<see cref="ParticleBodies.Again"/>): the same ones, and
    /// asking changes nothing, for every effect, on, off and through its loops.
    /// </summary>
    [InstallationFact]
    public void AnotherViewShowsTheSameParticles()
    {
        int seen = 0;
        foreach (var path in Directory.GetFiles(Effects, "*.pfx"))
        {
            var b = Bodies(PfxFile.Load(path), Transform3D.Identity);
            for (int i = 0; i < 300; i++)
            {
                b.Update(i * 0.031f, i is < 120 or > 200, Transform3D.Identity, scratch);
                var shown = scratch.Shown.ToArray();
                Assert.Equal(b.Count, shown.Length);
                var again = Shown(b);
                Assert.Equal(again, Shown(b));
                // (a particle whose cycle ends with this very picture may fall on either side of it)
                Assert.InRange(again.Length, shown.Length - 1, shown.Length);
                foreach (var p in again)
                {
                    var same = shown.Single(q => q.Number == p.Number);
                    Assert.True(same.Position.DistanceTo(p.Position) < 0.01f && MathF.Abs(same.Size - p.Size) < 0.01f, $"{Path.GetFileName(path)}: {same.Position} and {p.Position}");
                }
                seen += again.Length;
            }
        }
        Assert.True(seen > 10000, $"only {seen} particles looked at");
    }

    // the original draws every particle far to near (ParticleEmitter::Update S 004f0790), whatever its order was a frame before
    [InstallationFact]
    public void TheParticlesAreWrittenFarToNearHoweverTheCameraMoves()
    {
        var f = Effect("BlackSmoke");
        var b = Bodies(f, Transform3D.Identity);
        var order = new ParticleOrder();
        var floats = new float[b.Most * ParticleBodies.Stride];
        int seen = 0;
        for (int i = 0; i < 600; i++)
        {
            b.Update(i * Frame, true, Transform3D.Identity, scratch);
            // a slow turn, and from time to time a jump to the other side
            float turn = i * 0.01f + (i % 100 == 0 ? MathF.PI : 0);
            var eye = new Vector3(40 * MathF.Cos(turn), 5 + 20 * MathF.Sin(turn * 3), 40 * MathF.Sin(turn));
            b.Write(scratch, floats, eye, order, 0);
            float before = float.PositiveInfinity;
            var places = new List<Vector3>();
            for (int k = 0; k < b.Count; k++)
            {
                var p = new Vector3(floats[k * ParticleBodies.Stride], floats[k * ParticleBodies.Stride + 1], floats[k * ParticleBodies.Stride + 2]);
                float d = p.DistanceSquaredTo(eye);
                Assert.True(d <= before, $"frame {i}: particle {k} at {d} behind one at {before}");
                before = d;
                places.Add(p);
            }
            Assert.Equal(scratch.Shown.ToArray().Select(p => p.Position).OrderBy(p => (p.X, p.Y, p.Z)), places.OrderBy(p => (p.X, p.Y, p.Z)));
            seen += b.Count;
        }
        Assert.True(seen > 10000, $"only {seen} particles looked at");
    }

    [InstallationFact]
    public void TheCurvesReadAsTheOriginalsEvaluationDoes()
    {
        foreach (var path in Directory.GetFiles(Effects, "*.pfx"))
        {
            var f = PfxFile.Load(path);
            foreach (var curve in f.Curves)
            {
                var reader = new ParticleCurves.Reader(curve);
                for (int i = 0; i <= 1000; i++)
                {
                    float t = i / 1000f, want = ParticleCurves.Eval(curve, t);
                    Assert.True(MathF.Abs(reader.At(t) - want) <= 1e-4f * MathF.Max(1, MathF.Abs(want)), $"{Path.GetFileName(path)}, type {curve.Type} at {t}: {reader.At(t)}, not {want}");
                }
            }
        }
    }

    /// <summary>
    /// An effect started switched off (BoatFX, a handle's SetEmitting(false) before its first frame): its first particles come
    /// one to two of their lives after it is switched on, and one that was off without an update for a while (parked, never in
    /// view: <see cref="ParticleBodies.Resume"/>) gives the same as one updated in every frame (S 004f16c0).
    /// </summary>
    [InstallationFact]
    public void SwitchedOnTheFirstParticlesComeAfterALifeWhetherItWasUpdatedMeanwhileOrNot()
    {
        foreach (var effect in new[] { "BoatFX", "SettlerSpeed", "ShipFX" }) StartedOff(Effect(effect), effect);
    }

    void StartedOff(PfxFile f, string effect)
    {
        float life = EmitterSetup.For(f).TtlMax;
        const float Dt = 1 / 32f;                                   // exact in float32: the frames of both add up to the same times
        float on = MathF.Ceiling(5.3f / Dt) * Dt;
        var (updated, parked) = (Bodies(f, Transform3D.Identity), Bodies(f, Transform3D.Identity));
        for (float t = 0; t < on; t += Dt)
        {
            updated.Update(t, false, Transform3D.Identity, scratch);
            Assert.Equal(0, updated.Count);
        }
        updated.Update(on, false, Transform3D.Identity, scratch);
        parked.Resume(0, on);
        float first = 0;
        int most = 0;
        for (float t = on; t < on + 6 * life; t += Dt)
        {
            updated.Update(t, true, Transform3D.Identity, scratch);
            parked.Update(t, true, Transform3D.Identity, scratch);
            if (parked.Count > 0 && first == 0) first = t - on;
            most = Math.Max(most, parked.Count);
            Assert.InRange(parked.Count, updated.Count - 1, updated.Count + 1);
        }
        output.WriteLine($"{effect}: life {f.Ttl - f.TtlVar:0.00} .. {life:0.00} s, first particle {first:0.00} s after it was switched on, {most} at most");
        Assert.True(most > 0, $"{effect}: never a particle");
        Assert.InRange(first, f.Ttl - f.TtlVar - Dt, 2 * life + Dt);
    }

    /// <summary>
    /// An effect that ran, was switched off and shown nothing any more (the particle layer parks it), then switched on: no
    /// particle appears in the middle of its flight, they come as with an emitter updated all along.
    /// </summary>
    [InstallationFact]
    public void AfterAPauseWithoutUpdatesNoParticleAppearsInMidFlight()
    {
        var f = Effect("SettlerSpeed");
        float life = EmitterSetup.For(f).TtlMax;
        const float Dt = 1 / 32f;
        var (updated, parked) = (Bodies(f, Transform3D.Identity), Bodies(f, Transform3D.Identity));
        float t = 0, off = MathF.Ceiling(4 * life / Dt) * Dt, sleep = off + MathF.Ceiling(2 * life / Dt) * Dt, on = sleep + 7;
        for (; t < sleep; t += Dt)
        {
            updated.Update(t, t < off, Transform3D.Identity, scratch);
            parked.Update(t, t < off, Transform3D.Identity, scratch);
        }
        Assert.Equal(0, parked.Count);
        for (; t < on; t += Dt) updated.Update(t, false, Transform3D.Identity, scratch);
        parked.Resume(off, on);
        updated.Update(on, true, Transform3D.Identity, scratch);
        parked.Update(on, true, Transform3D.Identity, scratch);
        Assert.Equal((0, 0), (updated.Count, parked.Count));
        for (t = on + Dt; t < on + 3 * life; t += Dt)
        {
            updated.Update(t, true, Transform3D.Identity, scratch);
            parked.Update(t, true, Transform3D.Identity, scratch);
        }
        Assert.Equal(updated.Count, parked.Count);
        Assert.True(parked.Count > 0);
    }

    // no limit is asserted: the figure for docs/remake/renderer.md §16.2 (Release)
    [InstallationFact]
    public void TheCostOfTenThousandParticlesIsReported()
    {
        var f = Effect("BuildingFire");
        var emitters = Enumerable.Range(0, 170).Select(i => Bodies(f, new Transform3D(Basis.Identity, new Vector3(i, 0, 0)))).ToArray();
        var into = new float[59 * ParticleBodies.Stride];
        var orders = emitters.Select(_ => new ParticleOrder()).ToArray();
        int particles = 0;
        void Run(int frames, float from)
        {
            for (int i = 0; i < frames; i++)
            {
                particles = 0;
                for (int k = 0; k < emitters.Length; k++)
                {
                    emitters[k].Update(from + i * Frame, true, Transform3D.Identity, scratch);
                    emitters[k].Write(scratch, into, new Vector3(0, 50, 50), orders[k], k);
                    particles += emitters[k].Count;
                }
            }
        }
        Run(400, 0);
        var sw = Stopwatch.StartNew();
        Run(300, 400 * Frame);
        output.WriteLine($"{emitters.Length} emitters, {particles} particles: {sw.Elapsed.TotalMilliseconds / 300:0.000} ms a frame, updated and written");
        Assert.Equal(170 * 59, particles);
    }
}
