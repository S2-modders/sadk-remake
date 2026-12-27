using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The particles of every live emitter, drawn in the display pass (<see cref="DisplayPass"/>; docs/remake/renderer.md §16.2):
/// the emitters far to near, in each one the particles far to near, so that smoke covers the fire behind it and fire shines over
/// the smoke behind it (<c>ParticleManager::CullAndSortEmitters</c> S 004e0660, <c>RenderAll</c> S 004dfdc0; particles.md §3.9).
/// [original-bug] The original puts the emitters into twenty buckets by distance, scaled by the frame before, draws the buckets
/// far to near and the emitters inside one near to far; here all of them are drawn far to near. As there, an emitter is sorted by
/// its box of the update before.
/// <para>
/// Sorted first, every emitter has its place in the draw's buffer, and the threads that update the emitters write them straight
/// there; the main thread hands the filled part over once. A particle that does not show leaves an instance of zeros, which draws
/// nothing.
/// </para>
/// <para>
/// One shader draws every pass of <c>particle_shader.fx</c>, so all particles are one draw, or a few large ones, however fire and
/// smoke alternate; a pass a mod gives a shader of its own is drawn apart, in its place. An emitter is updated and drawn while the
/// box around it is in the camera's or the mirror's view and not wholly beyond the fog, where nothing of it is left
/// (<see cref="ParticleBodies"/>); the emitters are shared out among the threads of a <see cref="FrameLoop"/>. The order is the main
/// camera's in the mirror too. Another view of the world (<see cref="DisplayPass.Attach"/>: the selection's picture) has its own
/// camera's particles in its own camera's order, as the original draws it (<c>Scene::RenderPreviewTexture</c> S 00681300).
/// </para>
/// </summary>
public sealed class ParticleField
{
    /// <summary>
    /// The most particles of one draw.
    /// </summary>
    const int MostInDraw = 4096;

    // below so many particles in view the threads take longer to come than the work does
    const int WorthSharing = 1500;

    readonly DisplayPass display;
    readonly ParticleEffects effects;
    readonly FrameLoop loop = new();
    readonly Action<int> update;
    readonly FrustumPlanes frustum = new();
    readonly Rid mesh;
    readonly Draws main;
    readonly EmitterTable table = new();
    // the effects' materials with this field's table: a copy of each, and which one draws a pass (invalid: none)
    readonly Dictionary<ShaderMaterial, ShaderMaterial> materials = new();
    readonly Dictionary<int, Rid> materialOf = new();
    readonly List<(DisplayView View, Draws Draws)> views = new();
    readonly List<(float Distance, int Piece)> order = new();
    // one for each thread of the loop; null while a thread has it
    readonly ParticleScratch?[] scratches = new ParticleScratch[ParallelWork.MaxThreads + 1];
    // the emitters in view this frame
    Piece[] pieces = new Piece[64];
    int inView;
    Vector3 eye;
    // whether a row of the table was written this frame; whether threads have the emitters
    bool described, shared;
    // the frame that is begun and not handed over
    (IReadOnlyList<EffectEmitter> Live, double Now, float Gone)? frame;

    struct Piece
    {
        public EffectEmitter Emitter;
        public ParticleBodies Bodies;
        public Transform3D At;
        public Rid Material;
        public float Elapsed;
        public bool Emits;
        // where its instances go, and its row in the table
        public Draw Draw;
        public int From, Row;
    }

    public ParticleField(DisplayPass display, ParticleEffects effects)
    {
        this.display = display;
        this.effects = effects;
        update = UpdateOne;
        for (int i = 0; i < scratches.Length; i++) scratches[i] = new ParticleScratch();
        mesh = MakeFan();
        main = new Draws((index, material) => display.Add(mesh, material, DrawOrder.DisplayParticles + index, RenderLayers.Particles, everyView: false, ParticleBodies.Stride));
        // the pipelines are made while the world loads, not at the first fire
        foreach (int pass in effects.Looks.Passes) MaterialOf(pass);
        foreach (var material in materials.Values) display.Warm(mesh, material.GetRid(), RenderLayers.Particles);
        display.Finishing += Finish;
    }

    // the table's texture was made anew: it has grown
    void HandOutTable()
    {
        foreach (var material in materials.Values) material.SetShaderParameter("emitters", table.Texture);
    }

    Rid MaterialOf(int pass)
    {
        if (materialOf.TryGetValue(pass, out var known)) return known;
        Rid made = default;
        if (effects.DisplayMaterial(pass) is { } shared)
        {
            if (!materials.TryGetValue(shared, out var own))
            {
                materials[shared] = own = (ShaderMaterial)shared.Duplicate();
                own.SetShaderParameter("emitters", table.Texture);
            }
            made = own.GetRid();
        }
        return materialOf[pass] = made;
    }

    /// <summary>
    /// The mesh of one particle, the caller's to free: the quad as a fan of the five corners the near plane can leave of it
    /// (<c>shaders/particles/display.gdshaderinc</c>).
    /// </summary>
    public static Rid MakeFan()
    {
        var mesh = RenderingServer.MeshCreate();
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector2[] { new(0, 0), new(1, 0), new(2, 0), new(3, 0), new(4, 0) };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2, 0, 2, 3, 0, 3, 4 };
        MeshSurfaces.Add(mesh, RenderingServer.PrimitiveType.Triangles, arrays, RenderingServer.ArrayFormat.FlagUse2DVertices);
        return mesh;
    }

    /// <summary>
    /// The emitters, particles and draws of the last frame.
    /// </summary>
    public (int Emitters, int Particles, int Draws) Drawn { get; private set; }

    /// <summary>
    /// The frame's particles at the presentation time <paramref name="now"/>, handed over when the pass finishes
    /// (<see cref="DisplayPass.Finishing"/>): many emitters are updated beside the main thread's other work until then.
    /// <paramref name="gone"/> is the distance from which the fog leaves nothing of a particle (0: no fog).
    /// </summary>
    public void Frame(IReadOnlyList<EffectEmitter> live, double now, Camera3D camera, MirrorView? mirror, float gone)
    {
        // (the frame before was not drawn)
        Finish();
        eye = camera.GlobalPosition;
        Gather(live, now, camera, mirror is { Draws: true } m ? m.PlaneY : null, gone);
        Lay(main);
        int room = 0;
        for (int i = 0; i < inView; i++) room += pieces[i].Bodies.Most;
        shared = room >= WorthSharing;
        if (shared) loop.Start(inView, update);
        else
            for (int i = 0; i < inView; i++) UpdateOne(i);
        frame = (live, now, gone);
    }

    // The threads are done, and the draws have what they wrote.
    [HotPath]
    void Finish()
    {
        if (frame is not { } f) return;
        frame = null;
        if (shared) loop.Finish();
        Drawn = HandOver(main);
        if (display.Views.Count > 0 || views.Count > 0) Others(f.Live, f.Now, f.Gone);
        if (described && table.Upload()) HandOutTable();
        described = false;
        // no emitter is kept alive by the frame it was drawn in
        Array.Clear(pieces, 0, inView);
    }

    // the emitters whose particles the camera, or the mirror about `plane`, can see
    [HotPath]
    void Gather(IReadOnlyList<EffectEmitter> live, double now, Camera3D camera, float? plane, float gone)
    {
        inView = 0;
        var planes = frustum.Read(camera);
        int row = 0;
        for (int i = 0; i < live.Count; i++)
        {
            var e = live[i];
            if (!e.Displayed || e.Setup is not { } setup) continue;
            // the same row in every view of the frame, whichever of them see it
            int first = row;
            row += setup.Animated ? EmitterTable.RowsFor(e.Definition!.NumFrames) : 1;
            if (!e.IsVisibleInTree() || MaterialOf(setup.Pass) is not { IsValid: true } material) continue;
            var at = e.GlobalTransform;
            at = new Transform3D(EffectEmitter.RotationOf(at.Basis), at.Origin);
            // where its particles can be, turned with it, and where the ones in flight were: a moving emitter leaves them behind
            var lo = new Vector3(setup.BoundsMin.X, setup.BoundsMin.Y, setup.BoundsMin.Z);
            var hi = new Vector3(setup.BoundsMax.X, setup.BoundsMax.Y, setup.BoundsMax.Z);
            var box = at * new Aabb(lo, hi - lo);
            if (e.Bodies is { } flying) box = box.Merge(flying.Reach);
            if (gone > 0 && Distance(box, eye) >= gone) continue;
            // the mirror's camera sees the same ground and what stands above it: a taller box is in view
            if (plane is { } y) box = box.Merge(new Aabb(new Vector3(box.Position.X, 2 * y - box.End.Y, box.Position.Z), box.Size));
            if (!MirrorRequests.InFrustum(planes, box)) continue;
            if (inView == pieces.Length) Array.Resize(ref pieces, inView * 2);
            pieces[inView++] = new Piece
            {
                Emitter = e, At = at, Row = first, Material = material, Elapsed = (float)(now - e.StartedAt), Emits = e.Emits,
                Bodies = e.Bodies ?? Start(e, setup, at),
            };
        }
        table.Room(row);
    }

    // once per emitter, when it first comes into view
    static ParticleBodies Start(EffectEmitter e, EmitterSetup setup, in Transform3D at) => e.Bodies = new ParticleBodies(e.Definition!, setup, at);

    static float Distance(in Aabb box, Vector3 to) => (to - to.Clamp(box.Position, box.End)).Length();

    // the emitters far to near, each with its place in a draw
    [HotPath]
    void Lay(Draws draws)
    {
        order.Clear();
        for (int i = 0; i < inView; i++) order.Add((pieces[i].Bodies.Box.GetCenter().DistanceSquaredTo(eye), i));
        order.Sort(static (a, b) => b.Distance.CompareTo(a.Distance));
        draws.Begin();
        for (int i = 0; i < order.Count; i++)
        {
            ref var p = ref pieces[order[i].Piece];
            (p.Draw, p.From) = draws.Take(p.Bodies.Most, p.Material);
        }
        draws.Made();
    }

    // on any thread
    [HotPath]
    void UpdateOne(int i)
    {
        ref readonly var p = ref pieces[i];
        int slot = 0;
        ParticleScratch? scratch;
        while ((scratch = Interlocked.Exchange(ref scratches[slot], null)) is null) slot = (slot + 1) % scratches.Length;
        try
        {
            p.Bodies.Update(p.Elapsed, p.Emits, p.At, scratch);
            Write(p, scratch, p.Emitter.Order);
        }
        finally { Volatile.Write(ref scratches[slot], scratch); }
    }

    [HotPath]
    void Write(in Piece p, ParticleScratch scratch, ParticleOrder sorted)
    {
        var into = p.Draw.Floats.AsSpan(p.From * ParticleBodies.Stride, p.Bodies.Most * ParticleBodies.Stride);
        p.Bodies.Write(scratch, into, eye, sorted, p.Row);
        into[(scratch.Shown.Length * ParticleBodies.Stride)..].Clear();
    }

    [HotPath]
    (int Emitters, int Particles, int Draws) HandOver(Draws draws)
    {
        int emitters = 0, particles = 0;
        for (int i = 0; i < inView; i++)
        {
            ref readonly var p = ref pieces[i];
            if (p.Bodies.Count == 0) continue;
            p.Bodies.Describe(table, p.Row);
            described = true;
            emitters++;
            particles += p.Bodies.Count;
            p.Draw.Cover(p.Bodies.Reach);
        }
        return (emitters, particles, draws.End());
    }

    // The attached views the frame draws, each with what its camera sees. An emitter the main view has updated in this frame
    // stays as it is, and all of them are sorted anew: these pictures are drawn once, not every frame.
    void Others(IReadOnlyList<EffectEmitter> live, double now, float gone)
    {
        for (int i = views.Count - 1; i >= 0; i--)
            if (!display.Views.Contains(views[i].View)) views.RemoveAt(i);
        foreach (var view in display.Views)
        {
            if (!view.Drawing || (view.Camera.CullMask & RenderLayers.Particles) == 0) continue;
            int known = views.FindIndex(v => v.View == view);
            if (known < 0)
            {
                known = views.Count;
                views.Add((view, new Draws((index, material) => view.Add(mesh, material, index, ParticleBodies.Stride))));
            }
            var draws = views[known].Draws;
            eye = view.Camera.GlobalPosition;
            Array.Clear(pieces, 0, inView);
            Gather(live, now, view.Camera, null, gone);
            var scratch = scratches[0]!;
            for (int i = 0; i < inView; i++)
            {
                ref readonly var p = ref pieces[i];
                if (p.Bodies.UpdatedAt != p.Elapsed) p.Bodies.Update(p.Elapsed, p.Emits, p.At, scratch);
            }
            Lay(draws);
            for (int i = 0; i < inView; i++)
            {
                pieces[i].Bodies.Again(scratch);
                Write(pieces[i], scratch, new ParticleOrder());
            }
            HandOver(draws);
        }
    }

    /// <summary>
    /// Takes the draws away.
    /// </summary>
    public void Free()
    {
        Finish();
        display.Finishing -= Finish;
        main.Free();
        foreach (var (view, draws) in views)
            if (display.Views.Contains(view)) draws.Free();
        views.Clear();
        RenderingServer.FreeRid(mesh);
        foreach (var material in materials.Values) material.Dispose();
        table.Dispose();
    }

    const int FirstRoom = 64;

    // one draw: the instances of some emitters, one behind the other
    sealed class Draw(DisplayItem item, Rid material)
    {
        public readonly DisplayItem Item = item;
        public Rid Material = material;
        // the instances
        public int Count;
        // as much as the item has room for: doubled when it is full, halved when a quarter would do
        public float[] Floats = new float[FirstRoom * ParticleBodies.Stride];
        Aabb[] where = new Aabb[16];
        int boxes;

        public void Begin(Rid with)
        {
            Count = boxes = 0;
            if (Material != with) Item.SetMaterial(Material = with);
        }

        [HotPath]
        public void Cover(in Aabb box)
        {
            if (boxes == where.Length) Array.Resize(ref where, boxes * 2);
            where[boxes++] = box;
        }

        [HotPath]
        public void HandOver()
        {
            Item.Cover(where.AsSpan(0, boxes));
            Item.Set(Floats, boxes == 0 ? 0 : Count);
        }

        // before anything is written into it
        public void Room()
        {
            int room = Floats.Length / ParticleBodies.Stride, wanted = room;
            while (wanted < Count) wanted *= 2;
            while (wanted > FirstRoom && Count <= wanted / 4) wanted /= 2;
            if (wanted != room) Floats = new float[wanted * ParticleBodies.Stride];
        }
    }

    // The items of one view: as many emitters in one as have the same material, in the order they come.
    sealed class Draws(Func<int, Rid, DisplayItem> make)
    {
        readonly List<Draw> all = new();
        int used;

        public void Begin() => used = 0;

        /// <summary>
        /// Room for <paramref name="most"/> instances behind the last ones; <see cref="Draw.Floats"/> has it after <see cref="Made"/>.
        /// </summary>
        [HotPath]
        public (Draw Draw, int From) Take(int most, Rid material)
        {
            var draw = used > 0 ? all[used - 1] : null;
            if (draw is null || draw.Material != material || draw.Count + most > MostInDraw)
            {
                if (used == all.Count) Add(material);
                draw = all[used++];
                draw.Begin(material);
            }
            int from = draw.Count;
            draw.Count += most;
            return (draw, from);
        }

        void Add(Rid material) => all.Add(new Draw(make(used, material), material));

        /// <summary>
        /// Every place is taken: the buffers get their size.
        /// </summary>
        [HotPath]
        public void Made()
        {
            for (int i = 0; i < used; i++) all[i].Room();
        }

        [HotPath]
        public int End()
        {
            for (int i = 0; i < used; i++) all[i].HandOver();
            for (int i = used; i < all.Count; i++) all[i].Item.Clear();
            return used;
        }

        public void Free()
        {
            foreach (var d in all) d.Item.Free();
            all.Clear();
        }
    }
}
