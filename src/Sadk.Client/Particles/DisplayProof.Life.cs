using Godot;
using Sadk.Formats.Effects;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The particles of the 3D scene's way beside the original's update (<see cref="DisplayProofMode"/>, part <c>life</c>;
/// docs/remake/renderer.md §16).
/// </summary>
public sealed partial class DisplayProof
{
    // the presentation clock's wrap in the shaders (ClockDriver)
    const double Hour = 3600;

    // one emitter of the proof: what is done to it, by the seconds since the common start
    sealed record Course(string Name, int MaxLoops, params (double At, Action<EffectEmitter, double> Do)[] Steps)
    {
        public required EffectEmitter Scene { get; init; }
        public required EffectEmitter Reference { get; init; }
        public int Done, Frames, Wrong, Shown;
    }

    /// <summary>
    /// Emitters whose particles run from left to right without any chance in them, so that where one stands is how old it is:
    /// drawn as Godot particles, read back from the screen and compared in every frame with <see cref="ParticleBodies"/>, the
    /// original's update, given the same clock and the same switches. They run over the change of an hour, are switched off and on
    /// within a life and after a rest, start switched off, end after two cycles, and are looked at again an hour later.
    /// </summary>
    async Task Life()
    {
        NoStage();
        Plain();
        Shine(Look.Plain);
        Solid(Grounds[0], Vector2.Zero, new Vector2(120, 70), 0);
        var clock = PresentationClock.Current;
        // two seconds before the change of an hour
        ToHour(-2);
        double start = clock.Game;
        var scratch = new ParticleScratch();
        static void On(EffectEmitter e, double now) => e.SetEmitting(true, now);
        static void Off(EffectEmitter e, double now) => e.SetEmitting(false, now);
        Course[] courses =
        [
            Make(0, "runs on", 0),
            Make(1, "off and on within a life", 0, (1.6, Off), (2.1, On)),
            Make(2, "started switched off", 0, (0, Off), (1.3, On)),
            Make(3, "off, hidden, on after a rest", 0, (1.2, Off), (2.4, static (e, _) => e.Visible = false),
                (3.1, static (e, now) => { e.Visible = true; On(e, now); })),
            Make(4, "two cycles", 2),
            Make(5, "off over the hour, on in the next one", 0, (1.5, Off), (5, On)),
        ];
        await For(5);
        Report("over the change of an hour");
        ToHour(3);
        await For(2);
        Report("an hour later");

        Course Make(int row, string name, int maxLoops, params (double, Action<EffectEmitter, double>)[] steps)
        {
            var def = new PfxFile
            {
                MaxLoops = maxLoops, Vel = new System.Numerics.Vector3(60, 0, 0), Size = 3, Ttl = 1, Spawn = 0.25f, Color = new System.Numerics.Vector4(0.5f, 0, 0, 1),
                Renderer = PfxRenderer.TexAnim, TexMax = System.Numerics.Vector2.One, ParticleCount = 3, PassIndex = 3,
            };
            for (int c = 0; c < 4; c++) def.Curves[c] = new PfxCurve(0, [1]);
            var setup = EmitterSetup.For(def);
            var fx = new ParticleEffect { Name = name, Definition = def, Setup = setup, Quad = new QuadMesh { Size = Vector2.One, Material = Material(3, false) } };
            return new Course(name, maxLoops, steps) { Scene = One(effects.ProcessShader), Reference = One(null) };

            EffectEmitter One(Shader? shader)
            {
                var e = new EffectEmitter { Position = new Vector3(-30, (row - (Rows - 1) / 2f) * Cell, FirstZ) };
                scene.AddChild(e);
                e.Configure(fx, setup, shader, 1, start);
                return e;
            }
        }

        async Task For(double seconds)
        {
            Image? last = null;
            for (double until = clock.Game + seconds; clock.Game < until;)
            {
                foreach (var c in courses)
                    for (; c.Done < c.Steps.Length && clock.Game - start >= c.Steps[c.Done].At; c.Done++)
                    {
                        c.Steps[c.Done].Do(c.Scene, clock.Game);
                        c.Steps[c.Done].Do(c.Reference, clock.Game);
                    }
                await Frames(1);
                last = Read(GetViewport());
                foreach (var c in courses) Check(c, last);
            }
            if (last is not null) Save(last, "life");
        }

        void Check(Course c, Image picture)
        {
            var e = c.Reference;
            scratch.Room(3);
            scratch.Count = 0;
            if (e.Visible)
            {
                e.Bodies ??= new ParticleBodies(e.Definition!, e.Setup!, e.GlobalTransform);
                e.Bodies.Update((float)(clock.Game - e.StartedAt), e.Emits, e.GlobalTransform, scratch);
            }
            c.Frames++;
            c.Shown += scratch.Count;
            // a line of the picture through the row: lit where a particle stands, and nowhere else (a unit to its sides open);
            // measured against the wall beside it, as the Compatibility renderer shows both darker
            float wall = Red(-36);
            for (float x = -33; x <= 33; x += 0.5f)
            {
                float nearest = float.MaxValue;
                foreach (ref readonly var s in scratch.Shown) nearest = MathF.Min(nearest, MathF.Abs(s.Position.X - x));
                if (nearest is > 1 and < 2.5f) continue;
                if (Red(x) > wall + 0.1f == nearest < 2) continue;
                c.Wrong++;
                break;
            }

            float Red(float x) => picture.GetPixelv((Vector2I)renderer.Camera.UnprojectPosition(new Vector3(x, e.Position.Y, FirstZ))).R;
        }

        void Report(string when)
        {
            Line($"{when} | frames | particles shown | frames unlike the original's update");
            foreach (var c in courses)
            {
                Line($"{c.Name} | {c.Frames} | {c.Shown} | {c.Wrong}");
                if (c.Wrong > 0) Fail($"{c.Name}, {when}: {c.Wrong} of {c.Frames} pictures show other particles than the original's update");
                (c.Frames, c.Shown, c.Wrong) = (0, 0, 0);
            }
        }

        // the clock moved on to `seconds` after the next whole hour
        void ToHour(double seconds) =>
            clock.Advance((Math.Floor((clock.Game - seconds) / Hour) + 1) * Hour + seconds - clock.Game, Time.GetTicksUsec() / 1e6, false);
    }
}
