using Godot;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// Items of the display pass that change while they are drawn, and what the pass leaves for the garbage collector
/// (<see cref="DisplayProofMode"/>, parts <c>moving</c> and <c>garbage</c>; docs/remake/renderer.md §16.2).
/// </summary>
public sealed partial class DisplayProof
{
    static readonly (string Name, Action<RenderSettings> Set)[] Temporal =
    [
        ("no anti-aliasing", _ => { }), ("TAA", s => s.Taa = true), ("no anti-aliasing again", _ => { }),
        ("FSR2 0.67", s => (s.Upscaler, s.RenderScale) = (Upscaler.Fsr2, 0.67f)), ("MSAA 4x + TAA", s => (s.Msaa, s.Taa) = (MsaaLevel.X4, true)),
        ("MSAA 4x", s => s.Msaa = MsaaLevel.X4),
    ];

    /// <summary>
    /// Two items over a dark wall, whose cells are lit in turn: one is set in every frame, with another number of instances each
    /// time, the other in every fifth and left alone in between, as the building icons are. Every picture has to show what was set
    /// last, with each setting, switched on while the items are drawn and set before they are made.
    /// </summary>
    async Task Moving()
    {
        if (renderer.Display is not { } display) return;
        NoStage();
        Solid(Grounds[0], Vector2.Zero, new Vector2(120, 70), 0);
        const int frames = 40, room = Columns * Rows;
        Line("config | items | frames | cells looked at | wrong, set in every frame | wrong, set in every fifth");
        foreach (bool anew in new[] { false, true })
            foreach (var (name, set) in Temporal)
            {
                Plain();
                set(settings);
                Shine(Look.Plain);
                if (anew) NoLayers();
                if (items.Count == 0)
                {
                    await Frames(3);
                    Make();
                    Make();
                }
                int[] wrong = [0, 0], turn = [0, 0];
                for (int f = 0; f < frames; f++)
                {
                    Light(0, f);
                    if (f % 5 == 0) Light(1, f / 5);
                    await Frames(1);
                    var picture = Read(GetViewport());
                    for (int c = 0; c < room; c++)
                    {
                        var got = picture.GetPixelv((Vector2I)renderer.Camera.UnprojectPosition(new Vector3(At(c).X, At(c).Y, FirstZ)));
                        // (the wall is 0.12 in red and 0.13 in blue)
                        if (got.R > 0.35f != Lit(c, turn[0])) wrong[0]++;
                        if (got.B > 0.35f != Lit(c, turn[1])) wrong[1]++;
                    }
                }
                Line($"{name} | {(anew ? "made with it" : "drawn before")} | {frames} | {frames * room} | {wrong[0]} | {wrong[1]}");
                if (wrong[0] + wrong[1] > 0) Fail($"{name}: a picture shows an item as it was before");

                void Light(int item, int to)
                {
                    turn[item] = to;
                    var floats = new float[room * ParticleBodies.Stride];
                    int count = 0;
                    for (int c = 0; c < room; c++)
                        if (Lit(c, to))
                            Floats(new Vector3(At(c).X, At(c).Y, FirstZ), Cell / 2, item == 0 ? new Vector4(0.5f, 0, 0, 1) : new Vector4(0, 0, 0.5f, 1), 3)
                                .CopyTo(floats, count++ * ParticleBodies.Stride);
                    items[item].Set(floats, count);
                }
            }
        Plain();
        settings.NotifyChanged();

        void Make()
        {
            var m = Material(3, true);
            kept.Add(m);
            items.Add(display.Add(fan, m.GetRid(), items.Count, RenderLayers.Particles, stride: ParticleBodies.Stride));
        }

        static Vector2 At(int cell) => new((cell % Columns - (Columns - 1) / 2f) * Cell, (cell / Columns - (Rows - 1) / 2f) * Cell);

        // every fourth cell and a few more, others from turn to turn
        static bool Lit(int cell, int turn) => (cell + turn) % 4 == 0 || cell < turn % 7;
    }

    /// <summary>
    /// The bytes the main thread makes in a frame, the waiting for it included: with nothing in the pass, with an item that stands
    /// still, and with the particles of a burning settlement, in each setting; and while the camera moves. The pass is allowed the
    /// objects Godot makes for the depth's effect, the particles nothing.
    /// </summary>
    async Task Garbage()
    {
        if (renderer.Display is not { } display) return;
        NoStage();
        const int mostForThePass = 1024, mostForTheParticles = 32;
        var from = renderer.Camera.Transform;
        Line("config | nothing drawn | an item that stands | 40 fires and 20 smokes | nothing drawn, the camera moving | fires and smokes, the camera moving (bytes a frame on the main thread)");
        foreach (var (name, set) in Temporal)
        {
            Plain();
            set(settings);
            Shine(Look.Plain);
            NoLayers();
            long nothing = await Bytes(null);
            Make();
            long standing = await Bytes(null);
            NoLayers();
            var field = new ParticleField(display, effects);
            var live = Fires(40, 20, true);
            long burning = await Bytes(t => field.Frame(live, t, renderer.Camera, null, 0));
            long turning = await Bytes(t =>
            {
                Turn(t);
                field.Frame(live, t, renderer.Camera, null, 0);
            });
            field.Free();
            NoLayers();
            long turningAlone = await Bytes(Turn);
            renderer.Camera.Transform = from;
            Line($"{name} | {nothing} | {standing} | {burning} | {turningAlone} | {turning}");
            if (standing - nothing > mostForThePass) Fail($"{name}: the pass makes {standing - nothing} bytes in a frame");
            if (burning - standing > mostForTheParticles) Fail($"{name}: the particles make {burning - standing} bytes in a frame");
        }
        Plain();
        settings.NotifyChanged();

        void Turn(double t) => renderer.Camera.Transform = from.RotatedLocal(Vector3.Up, 0.02f * (float)Math.Sin(t));

        void Make()
        {
            var m = Material(3, true);
            kept.Add(m);
            var item = display.Add(fan, m.GetRid(), 0, RenderLayers.Particles, stride: ParticleBodies.Stride);
            item.Set(Floats(new Vector3(0, 0, FirstZ), Cell, new Vector4(0.5f, 0, 0, 1), 3), 1);
            item.Cover([new Aabb(new Vector3(-Cell, -Cell, 0), new Vector3(2 * Cell, 2 * Cell, 1))]);
            items.Add(item);
        }

        // the middle frame's: a buffer that grows once is not a frame's
        async Task<long> Bytes(Action<double>? frame)
        {
            const int settle = 100, frames = 101;
            var bytes = new long[frames];
            for (int f = -settle; f < frames; f++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                frame?.Invoke((f + settle) / 60.0);
                await Frames(1);
                if (f >= 0) bytes[f] = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Array.Sort(bytes);
            return bytes[frames / 2];
        }
    }
}
