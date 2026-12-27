using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Effects;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// One effect ready to start: its definition, its name as the folder spells it, the setup at full detail and what every
/// emitter of it shares (the draw pass's quad with its material). The process material is each emitter's own (its start
/// time).
/// </summary>
public sealed class ParticleEffect
{
    public required string Name { get; init; }
    public required PfxFile Definition { get; init; }
    public required EmitterSetup Setup { get; init; }

    /// <summary>
    /// The quad every particle is drawn with, carrying the pass's material (shared by the effect's emitters).
    /// </summary>
    public required QuadMesh Quad { get; init; }
}

/// <summary>
/// The effects of the loaded mod set (<c>EffectScriptMgr</c>, sadk-resurrected docs/sim/particles.md §3.2): the name table
/// of every effect file in the folder <c>visuals/particles.xml</c> names (<c>ScanEffectNames</c> S 00686af0: by base name,
/// looked up without regard to case, <c>FindEffectIndex</c> S 00685f00), each loaded once through the asset cache
/// (<c>.pfx.json</c> from the conversion or a mod's <c>.pfx</c>), and the draw material of its pass. The original loads the
/// file again for every start; the parsed definition is shared here, which changes nothing. A name that is missing or
/// does not load is reported once and starts nothing.
/// </summary>
public sealed class ParticleEffects
{
    /// <summary>
    /// The presentation document's logical path (<see cref="ParticleLooks"/>).
    /// </summary>
    public const string DocumentPath = "visuals/particles.xml";

    readonly IReadOnlyDictionary<string, string> files;
    readonly Dictionary<string, ParticleEffect?> loaded = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Shader?> shaders = new(StringComparer.Ordinal);
    readonly Dictionary<int, ShaderMaterial?> displayMaterials = new();
    ParticleLooks? shipped;
    readonly HashSet<string> reported = new(StringComparer.Ordinal);
    readonly RenderContext rc;
    readonly Texture2D? atlas, sphereNormal;

    public ParticleLooks Looks { get; }

    /// <summary>
    /// The effect movies (<see cref="EffectMovies.File"/>).
    /// </summary>
    public EffectMovies Movies { get; }

    /// <summary>
    /// What could not be loaded, each once, in the game's log too.
    /// </summary>
    public List<string> Log { get; } = new();

    /// <summary>
    /// The effect names the folder holds.
    /// </summary>
    public IEnumerable<string> Names => files.Keys.Order(StringComparer.OrdinalIgnoreCase);

    public ParticleEffects(RenderContext rc)
    {
        this.rc = rc;
        Looks = ParticleLooks.Parse(rc.Document(DocumentPath));
        foreach (string problem in Looks.Problems) Report(problem);
        Movies = EffectMovies.Parse(rc.Document(EffectMovies.File));
        files = FilesIn(rc.Vfs, Looks.EffectFolder);
        if (files.Count == 0) Report($"no effect file in {Looks.EffectFolder}: no particle effect is drawn");
        atlas = rc.Texture(Looks.Atlas);
        sphereNormal = string.IsNullOrEmpty(Looks.SphereNormal) ? null : rc.Texture(Looks.SphereNormal);
    }

    /// <summary>
    /// The effect files of a folder (<see cref="ParticleLooks.EffectFolder"/>) by the names they are started with, whatever the case.
    /// </summary>
    public static IReadOnlyDictionary<string, string> FilesIn(VirtualFileSystem vfs, string folder)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string key = LogicalPath.Key(folder);
        if (key.Length > 0)
            foreach (var e in vfs.Enumerate(AssetKinds.Effect))
                if (LogicalPath.Key(LogicalPath.Directory(e.Path)) == key)
                    files.TryAdd(LogicalPath.FileName(LogicalPath.WithoutExtension(e.Path)), e.Path);
        return files;
    }

    /// <summary>
    /// The process shader, or null (reported).
    /// </summary>
    public Shader? ProcessShader => Shader(Looks.ProcessShader);

    /// <summary>
    /// The material of a pass in the display pass (<see cref="DisplayPass"/>), one for all passes with the same shader, or null
    /// when its particles stay in the 3D scene: the document names no shader for it there, or a mod changed only the shaders of
    /// the 3D scene (<see cref="DisplayShaders"/>; reported).
    /// </summary>
    public ShaderMaterial? DisplayMaterial(int pass)
    {
        if (displayMaterials.TryGetValue(pass, out var known)) return known;
        ShaderMaterial? m = null;
        shipped ??= ParticleLooks.Parse(DisplayShaders.Shipped(rc.Vfs, DocumentPath));
        var why = Looks.WhyInScene(pass, shipped, rc.Vfs);
        if (atlas is not null && why is null && Shader(Looks.DisplayShader(pass)!) is { } shader)
        {
            foreach (var other in displayMaterials.Values)
                if (other?.Shader == shader) m = other;
            if (m is null)
            {
                m = new ShaderMaterial { Shader = shader };
                m.SetShaderParameter("atlas", atlas);
                if (sphereNormal is not null) m.SetShaderParameter("sphere_normal", sphereNormal);
            }
        }
        else if (why is { Length: > 0 })
            Report($"particles of pass {pass} are drawn in the 3D scene, without the original's blending: {why} "
                   + "(<Pass display> in visuals/particles.xml names the shader of the display pass)");
        displayMaterials[pass] = m;
        return m;
    }

    /// <summary>
    /// An effect by name, or null (reported once) when the folder has no such file or it does not load.
    /// </summary>
    public ParticleEffect? Get(string name)
    {
        if (loaded.TryGetValue(name, out var fx)) return fx;
        loaded[name] = fx = Load(name);
        return fx;
    }

    ParticleEffect? Load(string name)
    {
        if (!files.TryGetValue(name, out var path)) { Report($"effect {name}: no such file in {Looks.EffectFolder}"); return null; }
        PfxFile def;
        try { def = rc.Assets.Load<PfxFile>(path, AssetKinds.Effect); }
        catch (AssetLoadException e) { Report($"effect {name}: {e.Message}"); return null; }
        var setup = EmitterSetup.For(def);
        if (setup.Pool == 0) { Report($"effect {name}: no particles"); return null; }
        if (atlas is null) { Report($"effect {name}: the atlas {Looks.Atlas} is missing"); return null; }
        if (Looks.PassShader(setup.Pass) is not { } shaderPath || Shader(shaderPath) is not { } shader)
        {
            Report($"effect {name}: pass {setup.Pass} has no shader in visuals/particles.xml");
            return null;
        }
        // the particles come after the whole map and the build overlay (RenderPostFxAndOverlay S 00680a00, DrawOrder)
        var m = new ShaderMaterial { Shader = shader, ResourceName = name, RenderPriority = DrawOrder.Particles };
        m.SetShaderParameter("atlas", atlas);
        if (sphereNormal is not null) m.SetShaderParameter("sphere_normal", sphereNormal);
        m.SetShaderParameter("tex_min", new Vector2(def.TexMin.X, def.TexMin.Y));
        m.SetShaderParameter("tex_max", new Vector2(def.TexMax.X, def.TexMax.Y));
        m.SetShaderParameter("num_frames", Math.Max(1, def.NumFrames));
        m.SetShaderParameter("animated", setup.Animated);
        m.SetShaderParameter("billboard", setup.Billboard);
        m.SetShaderParameter("half_texel", setup.HalfTexel);
        // the volume pass's box (VOLUME_MIN, VOLUME_EX, RenderAll S 004dfdc0): the setup's, its bottom above the emitter's
        // height, which the process shader hands each particle (pass_volume.gdshader)
        m.SetShaderParameter("volume_bounds_min_y", setup.BoundsMin.Y);
        m.SetShaderParameter("volume_ex_y", MathF.Max(setup.BoundsMax.Y - setup.BoundsMin.Y, 0.001f));
        var quad = new QuadMesh { Size = Vector2.One, Material = m };
        string spelled = LogicalPath.FileName(LogicalPath.WithoutExtension(path));
        return new ParticleEffect { Name = spelled, Definition = def, Setup = setup, Quad = quad };
    }

    internal Shader? Shader(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (shaders.TryGetValue(path, out var s)) return s;
        try { s = rc.Assets.Load<Shader>(path, AssetKinds.Shader); }
        catch (AssetLoadException e) { Report($"shader {path}: {e.Message}"); s = null; }
        shaders[path] = s;
        return s;
    }

    void Report(string line)
    {
        if (!reported.Add(line)) return;
        Log.Add(line);
        rc.LogProblems(line);
    }
}
