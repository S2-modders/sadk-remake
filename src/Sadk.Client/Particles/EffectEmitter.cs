using Godot;
using Sadk.Formats.Effects;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// One started effect (<c>ai::render::ParticleEmitter</c> with its owner handle <c>S2CG::Particles</c>, sadk-resurrected
/// docs/sim/particles.md §2.2, §2.8; docs/remake/renderer.md §16): a node at the emitter's place, under its owner. The particle
/// layer makes, stops and frees emitters (<see cref="ParticleLayer"/>). What draws its particles is one of two:
/// <list type="bullet">
/// <item><description>the display pass (<see cref="Displayed"/>): <see cref="ParticleField"/> updates its
/// <see cref="Bodies"/>, and draws them, while it is in view;</description></item>
/// <item><description>where the renderer has no display pass, or the effect's pass no shader for it, a Godot particle system
/// under this node whose process shader makes the same update from the time since the start: Godot emits the pool once, processes
/// and draws it only while the emitter's box is in some camera's view, sorts the blended ones far to near and pauses them with
/// the game.</description></item>
/// </list>
/// </summary>
public sealed partial class EffectEmitter : Node3D, IEffectHandle
{
    // a curve the definition does not give: constant 1 (read only)
    static readonly PfxCurve FlatCurve = new(0, [1f]);

    /// <summary>
    /// Godot's emission cycle, far longer than any match: the pool is emitted once at the start and the process shader
    /// drives every particle after that.
    /// </summary>
    const double OneEmission = 86400;

    /// <summary>
    /// The effect's name as its file spells it.
    /// </summary>
    [Export] public string Effect { get; set; } = "";

    /// <summary>
    /// The presentation time of the start (<see cref="PresentationClock.Game"/>).
    /// </summary>
    [Export] public double StartedAt { get; set; }

    /// <summary>
    /// Whether particles are still born (<c>ParticleEmitter +0xa1</c>, the owner's <c>SetEmitterLooping</c>).
    /// </summary>
    [Export] public bool Emits { get; set; } = true;

    /// <inheritdoc/>
    public bool Alive => IsInstanceValid(this);

    /// <summary>
    /// The presentation time from which nothing is shown any more: the layer then frees the emitter if its owner let it go
    /// (<see cref="Attached"/> false), else parks it; infinity while it runs on (an endless effect that still emits).
    /// </summary>
    [Export] public double EndsAt { get; set; } = double.PositiveInfinity;

    /// <summary>
    /// Its owner holds it (<c>ParticleEmitter +0xc4</c>, the attachment, with <c>autoDelete</c> -1; particles.md §3.8): from
    /// the start until <see cref="ParticleLayer.Stop"/> lets it go. The layer frees only an emitter that was let go, so a
    /// held handle stays valid however long its effect pauses or has run out.
    /// </summary>
    [Export] public bool Attached { get; set; }

    /// <summary>
    /// Held while nothing of it shows (paused, or a finite effect run out): hidden, so Godot neither processes nor draws it,
    /// until it emits again.
    /// </summary>
    [Export] public bool Parked { get; set; }

    /// <summary>
    /// Hidden with what it runs on (<c>Particles::SetVisible</c> S 006964a0, the emitter's flag <c>+0xa0</c>): it runs on
    /// unseen, as an emitter out of view does.
    /// </summary>
    [Export] public bool Hidden { get; set; }

    /// <summary>
    /// Left out of the picture by the detail level's bound (<see cref="EmitterBudget"/>), until the view has room for it.
    /// </summary>
    [Export] public bool LeftOut { get; set; }

    /// <summary>
    /// The node it was started under; null without one, and once that node let it go (<see cref="ParticleLayer.LetGo"/>).
    /// </summary>
    internal Node3D? OwnerNode { get; set; }

    /// <summary>
    /// The particles drawn, of <see cref="Pool"/>.
    /// </summary>
    [Export] public int Drawn { get; set; }

    /// <inheritdoc cref="Drawn"/>
    [Export] public int Pool { get; set; }

    /// <summary>
    /// The effect's setup at the detail it was started with.
    /// </summary>
    public EmitterSetup? Setup { get; private set; }

    /// <summary>
    /// Whether the display pass draws it (<see cref="ParticleField"/>), not a Godot particle system.
    /// </summary>
    public bool Displayed { get; private set; }

    /// <summary>
    /// The effect's definition.
    /// </summary>
    internal PfxFile? Definition { get; private set; }

    /// <summary>
    /// The particles the display pass draws; made when the emitter first comes into view.
    /// </summary>
    internal ParticleBodies? Bodies { get; set; }

    /// <summary>
    /// Their order in the main view.
    /// </summary>
    internal ParticleOrder Order { get; } = new();

    /// <summary>
    /// Raised once when the emitter leaves the tree (freed by the layer or with its owner's node).
    /// </summary>
    internal Action<EffectEmitter>? Gone;

    ShaderMaterial? process;
    // the seconds after the start at which it was last switched off, and how often it was switched on again
    float offFrom;
    int resumes;

    /// <summary>
    /// Sets the emitter up for one start of an effect (<c>Particles::StartByIndex</c> S 006964c0): the definition's values
    /// as the process shader's uniforms, the drawn share of the pool, the box, the shared quad of the effect's pass. Without a
    /// process shader the display pass draws it.
    /// </summary>
    internal void Configure(ParticleEffect fx, EmitterSetup setup, Shader? processShader, uint seed, double now)
    {
        Setup = setup;
        Effect = fx.Name;
        StartedAt = now;
        Drawn = setup.Amount;
        Pool = setup.Pool;
        var d = Definition = fx.Definition;
        Displayed = processShader is null;
        if (Displayed) return;
        process = new ShaderMaterial { Shader = processShader };
        SetUniform(Names.StartTime, PresentationClock.ShaderSeconds(now));
        SetUniform(Names.StartHours, PresentationClock.ShaderHours(now));
        SetUniform(Names.Pool, setup.Pool);
        SetUniform(Names.Amount, setup.Amount);
        SetUniform(Names.MaxLoops, d.MaxLoops);
        SetUniform(Names.Seed, (int)(seed & 0x7fffffff));
        SetUniform(Names.Billboard, setup.Billboard);
        SetUniform(Names.Pos, V(d.Pos)); SetUniform(Names.PosVar, V(d.PosVar));
        SetUniform(Names.Vel, V(d.Vel)); SetUniform(Names.VelVar, V(d.VelVar));
        SetUniform(Names.Size, d.Size); SetUniform(Names.SizeVar, d.SizeVar);
        SetUniform(Names.Ttl, d.Ttl); SetUniform(Names.TtlVar, d.TtlVar);
        SetUniform(Names.Spawn, d.Spawn); SetUniform(Names.SpawnVar, d.SpawnVar);
        SetUniform(Names.Color, V4(d.Color)); SetUniform(Names.ColorVar, V4(d.ColorVar));
        Span<int> types = stackalloc int[4];
        Span<int> offsets = stackalloc int[4];
        for (int c = 0; c < 4; c++)
        {
            var curve = d.Curves[c] ?? FlatCurve;
            types[c] = curve.Type is >= 0 and <= 6 ? curve.Type : 0;
            offsets[c] = curve.Offset;
            float P(int i) => i < curve.Values.Length ? curve.Values[i] : 0;
            SetUniform(Names.CurveA[c], new Vector4(P(0), P(1), P(2), P(3)));
            SetUniform(Names.CurveB[c], new Vector2(P(4), P(5)));
        }
        SetUniform(Names.CurveType, new Vector4I(types[0], types[1], types[2], types[3]));
        SetUniform(Names.CurveOffset, new Vector4I(offsets[0], offsets[1], offsets[2], offsets[3]));

        var lo = new Vector3(setup.BoundsMin.X, setup.BoundsMin.Y, setup.BoundsMin.Z);
        var hi = new Vector3(setup.BoundsMax.X, setup.BoundsMax.Y, setup.BoundsMax.Z);
        AddChild(new GpuParticles3D
        {
            Name = "Particles",
            Amount = Math.Max(1, setup.Amount), Lifetime = OneEmission, OneShot = false, Explosiveness = 1, Randomness = 0,
            FixedFps = 0, Interpolate = false, LocalCoords = false, ProcessMaterial = process, DrawPasses = 1, DrawPass1 = fx.Quad,
            // the additive sparkles need no order; the blended passes are drawn far to near (ParticleEmitter::Update S 004f0790)
            DrawOrder = setup.Pass == 3 ? GpuParticles3D.DrawOrderEnum.Index : GpuParticles3D.DrawOrderEnum.ViewDepth,
            VisibilityAabb = new Aabb(lo, hi - lo), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            GIMode = GeometryInstance3D.GIModeEnum.Disabled, Layers = RenderLayers.Particles, Emitting = true,
        });

        static Vector3 V(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
        static Vector4 V4(System.Numerics.Vector4 v) => new(v.X, v.Y, v.Z, v.W);
    }

    void SetUniform(StringName name, Variant value) => process?.SetShaderParameter(name, value);

    // the process shader's uniforms as Godot's StringName, made once: a string passed where Godot takes a StringName makes a new
    // one per call, a tracked object with a finalizer, and every effect start set some thirty of them
    static class Names
    {
        public static readonly StringName StartTime = "start_time", StartHours = "start_hours", Pool = "pool", Amount = "amount", MaxLoops = "max_loops",
            Seed = "seed", Billboard = "billboard", Pos = "pos", PosVar = "pos_var", Vel = "vel", VelVar = "vel_var", Size = "size",
            SizeVar = "size_var", Ttl = "ttl", TtlVar = "ttl_var", Spawn = "spawn", SpawnVar = "spawn_var", Color = "color",
            ColorVar = "color_var", CurveType = "curve_type", CurveOffset = "curve_offset", EmitFrom = "emit_from",
            EmitUntil = "emit_until", OffFrom = "off_from", Resumes = "resumes";

        // the four curves' uniforms, in the order of the definition's curves (velocity, size, colour, opacity)
        public static readonly StringName[] CurveA = { "vel_a", "size_a", "colour_a", "opacity_a" };
        public static readonly StringName[] CurveB = { "vel_b", "size_b", "colour_b", "opacity_b" };
    }

    /// <summary>
    /// Places the emitter at a transform in its parent's space (<c>ParticleEmitter::SetPosition</c> S 004f0730 and
    /// <c>SetRotation</c> S 004f0760): its origin, and its rotation without scale. The process shader turns each particle's
    /// start offset and velocity by the emitter's rotation of the moment its cycle begins (particles.md §3.3: the draws of
    /// <c>Particle::Update</c> S 004f16c0 go through <c>R(q)</c>), so a turn later on leaves the particles in flight alone.
    /// </summary>
    public void TurnTo(Transform3D at) => Transform = new Transform3D(RotationOf(at.Basis), at.Origin);

    /// <summary>
    /// Leaves the emitter where it is in the world while the node it was started under moves on (Godot's
    /// <see cref="Node3D.TopLevel"/>: the node's transform no longer reaches it, its visibility and its end still do).
    /// </summary>
    public void Anchor()
    {
        if (IsInsideTree()) TopLevel = true;
    }

    /// <summary>
    /// The rotation of a basis without its scale; the identity for a degenerate one.
    /// </summary>
    public static Basis RotationOf(Basis b) => MathF.Abs(b.Determinant()) > 1e-12f ? b.Orthonormalized() : Basis.Identity;

    public override void _ExitTree()
    {
        var g = Gone;
        Gone = null;
        g?.Invoke(this);
    }

    /// <summary>
    /// Switches the birth of particles (<c>Particles::SetEmitterLooping</c> S 00696480): off, particles in flight finish
    /// their cycle and no cycle begins; on again, cycles begin from now (<see cref="ParticleBodies.Resume"/>, the same in the
    /// process shader).
    /// </summary>
    public void SetEmitting(bool on, double now)
    {
        if (on == Emits) return;
        Emits = on;
        float elapsed = (float)(now - StartedAt);
        if (on)
        {
            EndsAt = Setup?.Lasts is { } l ? StartedAt + l : double.PositiveInfinity;
            // switched on in the frame it was switched off, it was never off for an update
            if (elapsed > offFrom)
            {
                SetUniform(Names.OffFrom, offFrom);
                SetUniform(Names.EmitFrom, elapsed);
                SetUniform(Names.Resumes, ++resumes);
                if (Displayed && IsInsideTree())
                {
                    var at = GlobalTransform;
                    Bodies ??= new ParticleBodies(Definition!, Setup!, new Transform3D(RotationOf(at.Basis), at.Origin));
                    Bodies.Resume(offFrom, elapsed);
                }
            }
            SetUniform(Names.EmitUntil, 1e30f);
        }
        else
        {
            SetUniform(Names.EmitUntil, elapsed);
            offFrom = elapsed;
            EndsAt = now + (Setup?.TtlMax ?? 0);
        }
    }
}
