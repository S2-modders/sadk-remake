using Godot;
using Sadk.Engine;
using Sadk.Formats.Container;
using Sadk.Formats.Effects;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// One particle as it is drawn this frame: where it is, how large, its curved colour (not yet limited) and its place in its
/// cycle (<c>Particle</c> +0x10 .. +0x30, sadk-resurrected docs/sim/particles.md §2.6).
/// </summary>
public struct ShownParticle
{
    public Vector3 Position, Velocity;
    public Vector4 Colour;
    public float Size, Life;

    /// <summary>
    /// Which of the emitter's drawn particles it is: the same from its birth on.
    /// </summary>
    public int Number;
}

/// <summary>
/// The particles of one emitter on the processor: the original's own update (<c>ParticleEmitter::Restart</c> S 004f04b0,
/// <c>ParticleEmitter::Update</c> S 004f0790, <c>Particle::Update</c> S 004f16c0 with <c>Spawn</c> S 004f1660 and
/// <c>ApplyCurves</c> S 004f1960; particles.md §3.3 to §3.7), which the display pass draws from
/// (<see cref="ParticleField"/>): it needs the particles far to near, and Godot sorts no particles outside its 3D pass. Emitters
/// are independent of one another, so they are updated on several threads at once, each by one.
/// <para>
/// Nothing is integrated: an emitter that was not updated while it was out of view catches up in one step. Its random draws are
/// the original's generator, seeded as it seeds it; as in the original the later draws depend on how often it was updated.
/// Positions and directions are Godot's (z negated); the definition's vectors are the original's.
/// </para>
/// </summary>
public sealed class ParticleBodies
{
    // the parameter block's generator seed, the low half of its vtable pointer (S 004f2d50)
    const uint FirstSeed = 0x53a0;

    struct Body
    {
        public float SpawnTime, Ttl, StartSize;
        public Vector3 Start, Velocity;
        public Vector4 Colour;
        public int Number;              // -1: not drawn at this detail
        public bool Spawned;
    }

    readonly PfxFile def;
    readonly EmitterSetup setup;
    readonly ParticleCurves.Reader velocity, size, colour, opacity;
    readonly Body[] bodies;
    ParkMiller random = new(FirstSeed);

    /// <summary>
    /// How many are visible (<c>visibleCount</c> +0x34).
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// The most it can show.
    /// </summary>
    public int Most => setup.Amount;

    /// <summary>
    /// The box of the last update (<c>bounds</c> +0xa4): the emitter's position and every visible particle's cube.
    /// </summary>
    public Aabb Box { get; private set; }

    /// <summary>
    /// The box of the update before the last (the volume pass's).
    /// </summary>
    public Aabb BoxBefore { get; private set; }

    /// <summary>
    /// What the visible particles cover: the box, larger where a quad on the ground turned across the axes reaches out of its
    /// particle's cube.
    /// </summary>
    public Aabb Reach { get; private set; }

    /// <summary>
    /// The seconds after the start of the last <see cref="Update"/>.
    /// </summary>
    public float UpdatedAt { get; private set; } = -1;

    /// <summary>
    /// Restarts the emitter (<c>Restart</c> S 004f04b0) and seeds its later draws with the start's place
    /// (<c>Reseed(randomSeed + trunc(x + y + z))</c> S 004f2c90, called after it by <c>Particles::StartByIndex</c> S 006964c0).
    /// A lower detail (<see cref="EmitterSetup.PoolIndex"/>) draws a part of the pool; the draws are made for all of it, so
    /// the drawn ones are the same at every detail.
    /// </summary>
    public ParticleBodies(PfxFile def, EmitterSetup setup, Transform3D at)
    {
        this.def = def;
        this.setup = setup;
        (velocity, size, colour, opacity) = (new(def.Curves[ParticleCurves.Velocity]), new(def.Curves[ParticleCurves.Size]),
            new(def.Curves[ParticleCurves.Colour]), new(def.Curves[ParticleCurves.Opacity]));
        bodies = new Body[setup.Pool];
        for (int i = 0; i < bodies.Length; i++) bodies[i].Number = -1;
        for (int i = 0; i < setup.Amount; i++) bodies[setup.PoolIndex(i)].Number = i;
        float stagger = def.Spawn;
        for (int n = 0; n < bodies.Length; n++)
        {
            ref var b = ref bodies[n];
            // Particle::Spawn S 004f1660: ttl, delay, position, velocity, colour, size
            b.Ttl = MathF.Max(Draw(def.Ttl, def.TtlVar), 0.1f);
            b.SpawnTime = MathF.Max(Draw(def.Spawn, def.SpawnVar), 0) + stagger;
            b.Start = DrawPosition(at);
            b.Velocity = DrawVelocity(at.Basis);
            b.Colour = DrawColour();
            b.StartSize = Draw(def.Size, def.SizeVar);
            b.Spawned = true;
            stagger += def.Spawn;
        }
        Box = BoxBefore = Reach = new Aabb(at.Origin, Vector3.Zero);
        var o = at.Origin;
        random = new ParkMiller(unchecked(FirstSeed + (uint)(int)(o.X + o.Y - o.Z)));
    }

    /// <summary>
    /// The frame (<c>ParticleEmitter::Update</c> S 004f0790): <paramref name="elapsed"/> seconds after the start, with the
    /// emitter's place and rotation of now, <paramref name="emitting"/> its switch (+0xa1). The visible particles are left in
    /// <paramref name="scratch"/>, in pool order.
    /// </summary>
    [HotPath]
    public void Update(float elapsed, bool emitting, in Transform3D at, ParticleScratch scratch)
    {
        var shown = scratch.Room(Most);
        int count = 0;
        float largest = 0;
        Vector3 lo = at.Origin, hi = at.Origin;
        for (int n = 0; n < bodies.Length; n++)
        {
            ref var b = ref bodies[n];
            if (!Step(ref b, elapsed, emitting, at, out float t) || b.Number < 0) continue;
            ref var s = ref shown[count++];
            Show(b, t, out s);
            float half = MathF.Abs(s.Size) * 0.5f;
            largest = MathF.Max(largest, half);
            // (Vector3.Min and Max of Godot go through Math's, which sort out signs and NaN; these compile to one instruction)
            lo = new Vector3(MathF.Min(lo.X, s.Position.X - half), MathF.Min(lo.Y, s.Position.Y - half), MathF.Min(lo.Z, s.Position.Z - half));
            hi = new Vector3(MathF.Max(hi.X, s.Position.X + half), MathF.Max(hi.Y, s.Position.Y + half), MathF.Max(hi.Z, s.Position.Z + half));
        }
        scratch.Count = Count = count;
        BoxBefore = Box;
        Box = new Aabb(lo, hi - lo);
        Reach = setup.Billboard ? Box : Box.Grow(largest * (MathF.Sqrt(2) - 1));
        UpdatedAt = elapsed;
    }

    /// <summary>
    /// The particles of the last <see cref="Update"/> once more, for another camera's picture of the same moment.
    /// </summary>
    public void Again(ParticleScratch scratch)
    {
        var shown = scratch.Room(Most);
        int count = 0;
        foreach (ref readonly var b in bodies.AsSpan())
        {
            // (what the update left in flight stands inside its cycle; the others wait for a later one)
            float age = UpdatedAt - b.SpawnTime;
            if (b.Number < 0 || age < 0 || (int)(age / b.Ttl) > 0 || def.MaxLoops > 0 && (int)(b.SpawnTime / b.Ttl) >= def.MaxLoops) continue;
            Show(b, age / b.Ttl, out shown[count++]);
        }
        scratch.Count = count;
    }

    // ApplyCurves S 004f1960: the position is the curved velocity of this instant times the age, no integral
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    void Show(in Body b, float t, out ShownParticle s)
    {
        s.Velocity = b.Velocity * velocity.At(t);
        s.Size = b.StartSize * size.At(t);
        float c = colour.At(t);
        s.Colour = new Vector4(b.Colour.X * c, b.Colour.Y * c, b.Colour.Z * c, b.Colour.W * opacity.At(t));
        s.Position = b.Start + s.Velocity * (t * b.Ttl);
        s.Life = t;
        s.Number = b.Number;
    }

    // the shift of the Decal builder S 004f3b80: half a texel of the original's 512 pixel atlas
    const float HalfTexel = 0.5f / 512;

    /// <summary>
    /// Fills the emitter's rows from <paramref name="row"/> on, after its <see cref="Update"/>.
    /// </summary>
    [HotPath]
    public void Describe(EmitterTable table, int row)
    {
        // the texture of the builders (particles.md §3.10): the flip-book's frames lie to the right of the first
        float half = setup.HalfTexel ? HalfTexel : 0;
        // VOLUME_MIN and VOLUME_EX: the box of the update before (RenderAll sets them before it updates the emitter)
        table.Set(row, setup.Animated ? def.NumFrames : 1, new Vector4(def.TexMin.X + half, def.TexMin.Y + half, def.TexMax.X + half, def.TexMax.Y + half),
            def.TexMax.X - def.TexMin.X, setup.Pass, !setup.Billboard, BoxBefore.Position.Y, MathF.Max(BoxBefore.Size.Y, 0.001f));
    }

    /// <summary>
    /// The floats of one written particle: an instance without <c>COLOR</c> and <c>INSTANCE_CUSTOM</c>.
    /// </summary>
    public const int Stride = DisplayItem.PlainStride;

    /// <summary>
    /// Writes a particle as <c>shaders/particles/display.gdshaderinc</c> reads it: its place, its alpha, the size or, on the ground,
    /// the quad's v axis, the colour as the D3DCOLOR pack S 004a8380 leaves it, three bytes in a number, and the row of its emitter in
    /// <see cref="EmitterTable"/> with the frame shown.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void Put(Span<Vector4> into, Vector3 position, float bx, float bz, in Vector4 colour, int row, int frame)
    {
        into[1] = new Vector4(bx, bz, Byte(colour.X) << 16 | Byte(colour.Y) << 8 | Byte(colour.Z), row * EmitterTable.Frames + frame);
        into[0] = new Vector4(position.X, position.Y, position.Z, colour.W);

        static int Byte(float c) => (int)(MathF.Min(MathF.Max(c, 0), 1) * 255 + 0.5f);
    }

    /// <summary>
    /// The visible particles in <paramref name="scratch"/> as <c>shaders/particles/display.gdshaderinc</c> reads them,
    /// <see cref="Stride"/> floats each, far to near from <paramref name="eye"/> in <paramref name="order"/>, which the caller keeps
    /// for the camera; <paramref name="row"/> is the emitter's in the table. The original sorts every emitter; what is only added
    /// (pass 3) comes out the same in any order and stays in its own.
    /// </summary>
    [HotPath]
    public void Write(ParticleScratch scratch, Span<float> into, Vector3 eye, ParticleOrder order, int row)
    {
        var shown = scratch.Shown;
        var all = System.Runtime.InteropServices.MemoryMarshal.Cast<float, Vector4>(into);
        var sorted = setup.Pass == 3 ? default : order.Sort(scratch, Most, eye);
        for (int i = 0; i < shown.Length; i++)
        {
            ref readonly var p = ref shown[setup.Pass == 3 ? i : sorted[i]];
            float bx = p.Size, bz = 0;
            if (!setup.Billboard)
            {
                // BuildDirectionalVertices S 004f43d0: d the horizontal direction of the motion, the original's (0, 0, 1) at rest
                float h = MathF.Sqrt(p.Velocity.X * p.Velocity.X + p.Velocity.Z * p.Velocity.Z);
                (bx, bz) = h > 0 ? (p.Velocity.X / h * p.Size, p.Velocity.Z / h * p.Size) : (0, -p.Size);
            }
            Put(all.Slice(i * 2, 2), p.Position, bx, bz, p.Colour, row, setup.Animated ? (int)((def.NumFrames - 1) * p.Life + 0.5f) : 0);
        }
    }

    /// <summary>
    /// The emitter is switched on at <paramref name="elapsed"/> after it was off from <paramref name="off"/> on without an
    /// update (the particle layer parks one that shows nothing, and a parked one is not updated): what the updates in view would
    /// have done meanwhile. A particle not born when it was switched off is pushed back by whole lives until its birth lies a
    /// life ahead or more (S 004f16c0: an emitter started off gives its first particles one to two lives after it is switched
    /// on), one whose cycle ended is born with its next. Without a gap it is what the next update would do.
    /// </summary>
    public void Resume(float off, float elapsed)
    {
        for (int n = 0; n < bodies.Length; n++)
        {
            ref var b = ref bodies[n];
            float age = elapsed - b.SpawnTime;
            if (b.SpawnTime > off)
            {
                if (age > -b.Ttl) b.SpawnTime += (MathF.Floor(age / b.Ttl) + 2) * b.Ttl;
            }
            else if (age >= b.Ttl) b.Spawned = false;
        }
    }

    // Particle::Update S 004f16c0; true while the particle shows, t its place in the cycle
    [HotPath]
    bool Step(ref Body b, float elapsed, bool emitting, in Transform3D at, out float t)
    {
        t = 0;
        float age = elapsed - b.SpawnTime;
        if (age < 0)
        {
            // not born: pushed back while the emitter is off; the start follows the emitter until the birth
            if (!emitting && age > -b.Ttl) b.SpawnTime += b.Ttl;
            b.Start = DrawPosition(at);
            b.Velocity = DrawVelocity(at.Basis);
            return false;
        }
        int loops = (int)(age / b.Ttl);
        if (def.MaxLoops > 0 && (int)(b.SpawnTime / b.Ttl) + loops >= def.MaxLoops) return false;
        if (loops > 0)
        {
            b.Start = DrawPosition(at);
            if (!emitting)
            {
                b.Spawned = false;
                return false;
            }
            b.Velocity = DrawVelocity(at.Basis);
            b.Colour = DrawColour();
            if (!b.Spawned)
            {
                b.Spawned = true;
                b.SpawnTime += (loops + 1) * b.Ttl;
                b.Start = DrawPosition(at);
                return false;
            }
            b.SpawnTime += loops * b.Ttl;
        }
        t = age / b.Ttl - loops;
        return true;
    }

    // the draws of S 004f3170 .. S 004f3770: base + var (2r - 1), one r per component; R(q) turns start and velocity
    float Unit() => random.Next() % 1000001 / 1000000f;
    float Draw(float mean, float spread) => mean + spread * (2 * Unit() - 1);
    Vector3 Draw(System.Numerics.Vector3 mean, System.Numerics.Vector3 spread)
    {
        float x = Draw(mean.X, spread.X), y = Draw(mean.Y, spread.Y), z = Draw(mean.Z, spread.Z);
        return new Vector3(x, y, -z);
    }

    Vector3 DrawPosition(in Transform3D at) => at * Draw(def.Pos, def.PosVar);
    Vector3 DrawVelocity(in Basis turn) => turn * Draw(def.Vel, def.VelVar);
    Vector4 DrawColour()
    {
        float r = Draw(def.Color.X, def.ColorVar.X), g = Draw(def.Color.Y, def.ColorVar.Y), b = Draw(def.Color.Z, def.ColorVar.Z);
        return new Vector4(r, g, b, Draw(def.Color.W, def.ColorVar.W));
    }
}

/// <summary>
/// What one thread works with while it updates an emitter and writes its particles: used for one emitter after another, so it
/// stays in the processor's cache however many particles there are.
/// </summary>
public sealed class ParticleScratch
{
    ShownParticle[] shown = [];

    // of ParticleOrder: by particle number, by place in the order
    internal int[] Place = [], Sorted = [];
    internal float[] Near = [], NearOf = [];

    /// <summary>
    /// The visible particles of the emitter updated last, in pool order.
    /// </summary>
    public Span<ShownParticle> Shown => shown.AsSpan(0, Count);

    internal int Count;

    internal Span<ShownParticle> Room(int most)
    {
        if (shown.Length < most)
        {
            most = Math.Max(most, 2 * shown.Length);
            (shown, Place, Sorted, Near, NearOf) = (new ShownParticle[most], new int[most], new int[most], new float[most], new float[most]);
        }
        return shown;
    }
}

/// <summary>
/// The order an emitter's particles are drawn in for one camera, far to near, kept from frame to frame: it changes little
/// between two pictures, so putting last frame's right costs next to nothing.
/// </summary>
public sealed class ParticleOrder
{
    // the numbers of the particles drawn (ShownParticle.Number), far to near
    int[] numbers = [];

    /// <summary>
    /// The places of the particles <paramref name="scratch"/> shows, far to near from <paramref name="eye"/>;
    /// <paramref name="most"/> is how many the emitter can show. Valid until the scratch is used again.
    /// </summary>
    [HotPath]
    public ReadOnlySpan<int> Sort(ParticleScratch scratch, int most, Vector3 eye)
    {
        if (numbers.Length != most) Make(most);
        var shown = scratch.Shown;
        // how near each one is (minus its squared distance), by its number and by its place in the order
        Span<float> near = scratch.Near.AsSpan(0, most), nearOf = scratch.NearOf.AsSpan(0, most);
        var place = scratch.Place.AsSpan(0, most);
        place.Fill(-1);
        // (the hidden ones go to the front, wherever they were)
        nearOf.Fill(float.MinValue);
        for (int i = 0; i < shown.Length; i++)
        {
            ref readonly var p = ref shown[i];
            place[p.Number] = i;
            nearOf[p.Number] = -p.Position.DistanceSquaredTo(eye);
        }
        for (int i = 0; i < most; i++) near[i] = nearOf[numbers[i]];
        int moves = 8 * most + 64;
        for (int i = 1; i < most; i++)
        {
            float key = near[i];
            if (near[i - 1] <= key) continue;
            int number = numbers[i], j = i;
            do
            {
                near[j] = near[j - 1];
                numbers[j] = numbers[j - 1];
                j--;
            }
            while (j > 0 && near[j - 1] > key);
            near[j] = key;
            numbers[j] = number;
            // another camera, or a start: nothing to keep
            if ((moves -= i - j) < 0)
            {
                near.Sort(numbers.AsSpan());
                break;
            }
        }
        int count = 0;
        var sorted = scratch.Sorted;
        foreach (int n in numbers)
            if (place[n] >= 0) sorted[count++] = place[n];
        return sorted.AsSpan(0, count);
    }

    void Make(int most)
    {
        numbers = new int[most];
        for (int i = 0; i < most; i++) numbers[i] = i;
    }
}
