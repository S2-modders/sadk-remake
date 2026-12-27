using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Goods;
using Core.Game.Rendering.Objects;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Projectiles;

/// <summary>
/// core.game's projectiles (docs/remake/renderer.md §16.3, the map layer <c>core.game.projectiles</c>, order 660, after the
/// buildings and characters whose bones it reads; <c>S2CG::ProjectileTable</c> S 0088d9ac and <c>S2CG::Projectile</c>): every
/// arrow, bolt and stone in flight and the stones in the catapults' arms, one instance each in a MultiMesh per model
/// (<see cref="ProjectileBatch"/>), as its type's data says (<see cref="ProjectileLooks"/>). Fed with the tick records
/// (<see cref="Apply"/>) and by the building layer's catapults (<see cref="IProjectiles"/>).
/// <list type="bullet">
/// <item><description>A shot (<see cref="ProjectileAdded"/>, <c>Scene::OnProjectileSourceSet</c> S 00681780) flies at once from the
/// shooter's link bone (<see cref="ICharacterPlaces.TryLinkPoint"/>) for its flight ticks. The shot of a building in whose arm a
/// projectile of its type lies takes that one, which flies when the arm lets go (<see cref="Release"/>) for the ticks left
/// until the logic lands it: the shot is on its way in the logic while the arm still rises.</description></item>
/// <item><description>In flight it follows its arc (<see cref="ProjectileFlight"/>), pointing along it or tumbling, with its
/// <c>flightPFX</c> on its place.</description></item>
/// <item><description>At its end (<see cref="ProjectileEnded"/>, <c>Scene::OnShipFxEnded</c> S 0067f340) its <c>impactPFX</c> and
/// <c>impactSound</c> are played at the target point (<c>Projectile::OnImpact</c> S 006a3af0) and it goes. The original asks for
/// the type 1 there; the shipped data gives no other type an impact, so the data says it
/// (<see cref="ProjectileLook.ImpactEffect"/>).</description></item>
/// <item><description>Beyond the original: a shot already on its way when a match is loaded is drawn from the arm or shooter for
/// the ticks left (the original draws no stone whose arm did not hold one), a building without an arm shoots from the middle of
/// its box, the stone of a catapult that falls after its shot and before the arm lets go still flies (S 006d5d00 removes it;
/// <see cref="Drop"/>), and an arm holds one projectile at most, where the original leaves one behind for good each time a
/// catapult out of ammunition turns back [original-bug] S 006d6510.</description></item>
/// </list>
/// </summary>
public sealed class ProjectileLayer : IMapLayer, IProjectiles
{
    /// <summary>
    /// The original's effect of the projectiles (<c>MeshRenderer</c>, S 006a3720).
    /// </summary>
    public const string Fx = "mesh_shader.fx";

    // S2CG::Projectile, 0xb0 bytes
    sealed class Projectile
    {
        public required int Type;
        public required ProjectileLook Look;
        public ProjectileBatch? Batch;
        // the building whose arm holds it until it flies (its owner link), 0 none
        public long Arm;
        // the logic projectile it belongs to
        public ProjectileAdded? Shot;
        public bool Released, Launched;
        public Vector3 Tumble;
        public Transform3D World = Transform3D.Identity;
        public ProjectileFlight Flight;
        public double LaunchedAt;
        public IEffectHandle? Trail;
    }

    readonly List<Projectile> all = new();
    readonly Dictionary<long, Projectile> byShot = new(), byArm = new();
    readonly List<Projectile> released = new();
    readonly Dictionary<(string Mesh, string? Texture), ProjectileBatch?> batches = new();
    readonly HashSet<int> without = new();
    MapRenderer? renderer;
    MapGeometry? geometry;
    ProjectileLooks? looks;
    ItemVisuals? visuals;
    IParticles? particles;
    IBuildingPlaces? buildings;
    ICharacterPlaces? characters;
    Audio.WorldSounds? sounds;
    // the original's process-wide stream of the tumbling (S 0088d9a0)
    ParticleRandom random = new(ProjectileFlight.TumbleSeed);
    int shot, landed;

    public string Name => MapLayers.Projectiles;

    /// <summary>
    /// The projectiles drawn now, in flight and in the arms.
    /// </summary>
    public int Count => all.Count;

    /// <summary>
    /// The projectiles lying in an arm.
    /// </summary>
    public int Held => byArm.Count;

    public void ProvideServices(RenderServices services) => services.Provide<IProjectiles>(this);

    public void Show(MapRenderer r, MapData map)
    {
        var rc = r.Context;
        renderer = r;
        geometry = map.Geometry;
        looks = ProjectileLooks.Of(rc);
        visuals = new ItemVisuals(rc, ShaderMap.Of(rc), Fx, ObjectPass.Opaque, "projectile");
        random = new ParticleRandom(ProjectileFlight.TumbleSeed);
        particles = r.Services.Get<IParticles>();
        buildings = r.Services.Get<IBuildingPlaces>();
        characters = r.Services.Get<ICharacterPlaces>();
        sounds = Audio.WorldSounds.Of(rc);
    }

    public void Clear()
    {
        foreach (var b in batches.Values) b?.Free();
        batches.Clear();
        visuals?.Free();
        visuals = null;
        all.Clear();
        byShot.Clear();
        byArm.Clear();
        released.Clear();
        without.Clear();
        renderer = null;
        geometry = null;
        particles = null;
        buildings = null;
        characters = null;
        sounds = null;
        shot = landed = 0;
    }

    /// <summary>
    /// Every type's model, texture and material, built now, while the match loads (<c>LoadProjectilesXml</c> S 006a4440 loads them
    /// with the scene); without it a type's is built when the first of it is shot. Yields each type's name; nothing without a
    /// shown map.
    /// </summary>
    public IEnumerable<string> Prepare()
    {
        if (looks is null) yield break;
        foreach (var look in looks.Types.Values)
        {
            BatchOf(look);
            yield return look.Name;
        }
        foreach (var v in visuals!.Resolved) renderer!.Warmup.Add(v.Mesh, RenderLayers.Objects, batched: true, v.Surfaces);
    }

    // ── the records ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The projectiles of one published record: the shots and landings in their order, then what the arms let go in this tick
    /// (<c>Scene::SyncLogicTick</c> S 00680550 updates the buildings after the logic's callbacks).
    /// </summary>
    /// <param name="record">the record</param>
    /// <param name="now">the world's tick now, for the record of a world just built, which carries none of its own</param>
    public void Apply(TickRecord record, int now)
    {
        if (renderer is null) return;
        int tick = record.Tick >= 0 ? record.Tick : now;
        foreach (var e in record.Events.Span)
            switch (e)
            {
                case ProjectileAdded p:
                    Shoot(p, tick);
                    break;
                case ProjectileEnded p:
                    Land(p);
                    break;
            }
        foreach (var p in released)
            // a shot's elapsed ticks count from its own tick, in which the military steps after the settlers who shot: it lands
            // one tick before its impact tick (Projectile::Launch S 006a3a40: flightTicks − elapsedTicks)
            if (!p.Launched && p.Shot is { } s) Launch(p, p.World.Origin, s.ImpactTick - 1 - tick);
        released.Clear();
    }

    // Scene::OnProjectileSourceSet S 00681780
    void Shoot(ProjectileAdded p, int tick)
    {
        if (byShot.ContainsKey(p.Id.Value)) return;
        shot++;
        if (p.Source.IsValid && byArm.TryGetValue(p.Source.Value, out var held) && held.Shot is null && held.Type == p.ProjectileType)
        {
            held.Shot = p;
            byShot[p.Id.Value] = held;
            return;
        }
        if (Make(p.ProjectileType) is not { } made) return;
        made.Shot = p;
        byShot[p.Id.Value] = made;
        // flightTicks − elapsedTicks: none elapsed at the shot, those of the save after a load
        Launch(made, SourcePoint(p), p.ImpactTick - tick);
    }

    // Projectile::Launch S 006a3a40
    void Launch(Projectile p, Vector3 start, int ticks)
    {
        if (p.Arm != 0) byArm.Remove(p.Arm);
        p.Arm = 0;
        p.Launched = true;
        p.LaunchedAt = renderer!.Clock.Game;
        p.Flight = ProjectileFlight.Launch(start, TargetPoint(p.Shot!, start), ticks, p.Look.Gravity, p.Tumble);
        p.World = p.Flight.Pose(0);
        if (p.Look.FlightEffect is not { } effect || particles is null) return;
        p.Trail = particles.Start(effect, null, start);
        var flight = p.Flight;
        double at = p.LaunchedAt;
        particles.Follow(p.Trail, now => flight.At((float)(now - at)));
    }

    // Scene::OnShipFxEnded S 0067f340, Projectile::OnImpact S 006a3af0: the target point is taken again, from where it started
    // (one still in the arm: from there); the effect once, the sound, the trail let go of
    void Land(ProjectileEnded ended)
    {
        if (!byShot.Remove(ended.Id.Value, out var p)) return;
        landed++;
        if (p.Look.ImpactEffect is not null || p.Look.ImpactSound is not null)
        {
            var at = TargetPoint(p.Shot!, p.Launched ? p.Flight.Start : p.World.Origin);
            if (p.Look.ImpactEffect is { } impact) particles?.OneShot(impact, at);
            if (sounds is { } s) s.Play(s.IdOf(p.Look.ImpactSound), at);
        }
        Remove(p);
    }

    void Remove(Projectile p)
    {
        if (p.Arm != 0) byArm.Remove(p.Arm);
        released.Remove(p);
        particles?.Stop(p.Trail, immediate: true);
        all.Remove(p);
    }

    // ── the arms (IProjectiles) ──────────────────────────────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public void Hold(long building, int type)
    {
        if (byArm.ContainsKey(building) || Make(type) is not { } p) return;
        p.Arm = building;
        byArm[building] = p;
        if (buildings?.TryShotPoint(building, out var at) == true) p.World = at;
    }

    /// <inheritdoc/>
    public void Release(long building)
    {
        if (byArm.TryGetValue(building, out var p) && p.Shot is not null && !p.Released)
        {
            p.Released = true;
            released.Add(p);
        }
    }

    /// <inheritdoc/>
    public void Drop(long building)
    {
        if (!byArm.TryGetValue(building, out var p)) return;
        if (p.Shot is null) Remove(p);
        else Release(building);
    }

    // ProjectileTable::AddProjectile S 006a3d90, Projectile::ctor S 006a3720
    Projectile? Make(int type)
    {
        if (renderer is null || looks is null) return null;
        var look = looks.Of(type, out bool own);
        if (!own && without.Add(type))
            visuals!.Report($"projectile type {type} has no look in {ProjectileLooks.DocumentPath}: "
                            + (look is null ? "not drawn" : $"drawn as {look.Name} (<Default>)"));
        if (look is null) return null;
        var p = new Projectile { Type = type, Look = look, Batch = BatchOf(look), Tumble = ProjectileFlight.Tumbling(random, look.Rotation) };
        all.Add(p);
        return p;
    }

    ProjectileBatch? BatchOf(ProjectileLook look)
    {
        if (look.Mesh is not { } mesh) return null;
        if (batches.TryGetValue((mesh, look.Texture), out var b)) return b;
        return batches[(mesh, look.Texture)] = visuals!.Model(mesh, look.Texture) is { } v ? new ProjectileBatch(v) : null;
    }

    // ── places ───────────────────────────────────────────────────────────────────────────────────────────────────────

    // where a shot leaves from: the arm of its building (a match loaded while the stone flew) or the middle of its box, the
    // shooter's link bone (CCharacter vftable slot 0x24 S 006c7a10: the link bone's matrix on the character's), else the fine
    // position the shot was announced with (the shooter is gone)
    Vector3 SourcePoint(ProjectileAdded p)
    {
        if (p.Source.IsValid)
        {
            long id = p.Source.Value;
            if (buildings is { } b)
            {
                if (b.TryShotPoint(id, out var arm)) return arm.Origin;
                if (b.PickBounds(id) is { } box) return box.GetCenter();
            }
            if (characters is { } c)
            {
                if (c.TryLinkPoint(id, out var hand)) return hand.Origin;
                if (c.Position(id) is { } at) return at;
            }
        }
        return geometry!.Vertex(p.FinePos.X, p.FinePos.Y);
    }

    // Projectile::GetTargetWorldPos S 006a3890: a building's box (its vftable slot 2, S 006ab270) or a character's
    // (CharacterAnimation +0x18) by ComputeImpactPoint, else the cell
    Vector3 TargetPoint(ProjectileAdded p, Vector3 start)
    {
        if (p.Target.IsValid)
        {
            long id = p.Target.Value;
            if (buildings?.PickBounds(id) is { } house) return ProjectileFlight.ImpactPoint(house, start);
            if (characters?.WorldBounds(id) is { } figure) return ProjectileFlight.ImpactPoint(figure, start);
            if (characters?.Position(id) is { } at) return at;
        }
        return geometry!.CellCenter(p.TargetCell);
    }

    // ── per frame ────────────────────────────────────────────────────────────────────────────────────────────────────

    // Projectile::Update S 006a3400: one not launched on its owner's link, any other along its arc
    public void Frame(double delta)
    {
        if (renderer is not { } r) return;
        Draw(r.Clock.Game);
        var casts = ShadowCasters.Mask(r.Settings.ShadowQuality) != 0 ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        var scenario = r.GetWorld3D().Scenario;
        foreach (var b in batches.Values) b?.End(scenario, casts);
    }

    [Sadk.Engine.HotPath]
    void Draw(double now)
    {
        foreach (var b in batches.Values) b?.Begin();
        foreach (var p in all)
        {
            if (p.Launched) p.World = p.Flight.Pose((float)(now - p.LaunchedAt));
            else if (buildings?.TryShotPoint(p.Arm, out var at) == true) p.World = at;
            p.Batch?.Add(p.World);
        }
    }

    public void Report(List<string> lines)
    {
        if (looks is null) return;
        lines.Add($"projectiles: {all.Count} drawn, {byArm.Count} of them in an arm; {shot} shot, {landed} landed; {looks.Types.Count} types, {batches.Count} models");
        foreach (var l in looks.Problems) lines.Add("  " + l);
        if (visuals is { } v)
            foreach (var l in v.Log) lines.Add("  " + l);
    }
}
