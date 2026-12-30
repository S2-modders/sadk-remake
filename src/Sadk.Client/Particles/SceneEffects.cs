using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The scene's effect callbacks in a match (sadk-resurrected docs/sim/particles.md §3.13; docs/remake/renderer.md §16): the
/// world's events of the published tick records start the original's effects through the renderer's particles
/// (<see cref="IParticles"/>), on the places of its buildings and characters (<see cref="IBuildingPlaces"/>,
/// <see cref="ICharacterPlaces"/>).
/// <list type="bullet">
/// <item><description><see cref="SacrificeState"/> (callback slots +0xa0..+0xb4, <c>S2CG::Scene</c> S 00681850..S 00681930): the
/// sacrifice building plays one movie at a time (<c>SacrificeBuilding +0x218</c>): the definition's <c>gfxName</c> while a
/// sacrifice runs, <c>sacrificeResearchGfx</c> while a research runs, <c>sacrificeWaitForGoodsGfx</c> while an order collects
/// its goods; the end of each stops it. (These names and the others here are the entries of <see cref="Looks"/>.)</description></item>
/// <item><description><see cref="SacrificeEffectApplied"/> (slots +0xb8..+0xc4): the definition's <c>buffGfxName</c> on the
/// subject: a movie on the sinking ship and the healed soldier (<see cref="CarriedMovies"/>) and on the revealed building, a
/// particle one-shot of that name at a revealed harbour's cell when the viewing player has explored it.</description></item>
/// <item><description><see cref="StrikeLanded"/> (slot +0x30, <c>Scene::OnFightStrike</c> S 00683530): <c>HitDamage</c> at the
/// struck soldier, spraying towards the striker, or towards the cell the projectile came from.</description></item>
/// <item><description><see cref="SpawnTriggered"/> (slot +0xdc, <c>Scene::OnSpawnTriggered</c> S 00682100): the spawn point type's
/// particle effect at the point's cell (<see cref="SpawnPointEffects"/>).</description></item>
/// <item><description><see cref="EffectShown"/> [the remake's own]: the particle effect a map's script or a mod names, on a cell the
/// viewing player has explored.</description></item>
/// <item><description>The building buffs of <c>Building::Update</c> S 006abcf0 (<see cref="BuildingBuffs"/>): each building's
/// tests as the simulation made them against the owners' modifier tables, from its render inputs
/// (<see cref="BuildingRenderInputsChanged"/>), applied once per frame with the frame's last record.</description></item>
/// </list>
/// The projectiles' effects are the projectile layer's (<see cref="Projectiles.ProjectileLayer"/>).
/// Everything comes with the tick records (docs/remake/sim-boundary.md §4.4); the effects read nothing of the world but the
/// explored state of a cell, which <see cref="Explored"/> answers from the grid mirror.
/// </summary>
public sealed class SceneEffects
{
    sealed class Site(int buffs)
    {
        public bool Scaffold, Upgrading;
        // the building's buff tests as the records last gave them (BuildingRenderInputs.Buffs)
        public BuildingBuffState Tests;
        public readonly IEffectHandle?[] Buffs = new IEffectHandle?[buffs];
    }

    /// <summary>
    /// The effects of the match's building buffs by their places (<see cref="BuildingBuffs.EffectsOf"/>; the bits of
    /// <see cref="BuildingBuffState"/>).
    /// </summary>
    public required string[] BuffEffects { get; init; }

    /// <summary>
    /// What each callback plays (<c>visuals/scene-effects.xml</c>).
    /// </summary>
    public SceneEffectLooks Looks { get; init; } = SceneEffectLooks.Original;

    readonly MapRenderer renderer;
    readonly MapGeometry geometry;
    readonly double tickSeconds;
    readonly CarriedMovies? carried;
    readonly FogOfWar.IFogOfWar? fog;
    readonly SpawnPointEffects spawns;
    readonly Dictionary<long, IMovieHandle> sacrificeMovies = new();
    readonly Dictionary<long, SacrificeDef> running = new();
    readonly Dictionary<long, Site> sites = new();
    int movies, strikes, buffs;

    /// <param name="renderer">the renderer showing the map, whose services (renderer.md §2.2) show the effects</param>
    /// <param name="geometry">the shown map's geometry</param>
    /// <param name="tickSeconds">the tick length (the back-dating of a movie, time info +8)</param>
    public SceneEffects(MapRenderer renderer, MapGeometry geometry, double tickSeconds)
    {
        this.renderer = renderer;
        this.geometry = geometry;
        this.tickSeconds = tickSeconds;
        // made once the map is shown, when the layers have offered their services
        Particles = renderer.Services.Get<IParticles>();
        Buildings = renderer.Services.Get<IBuildingPlaces>();
        Characters = renderer.Services.Get<ICharacterPlaces>();
        fog = renderer.Services.Get<FogOfWar.IFogOfWar>();
        spawns = new SpawnPointEffects(Particles, geometry.CellCenter, cell => fog?.ShowsCell(cell.X, cell.Y) != false);
        if (Particles is { } particles && Characters is { } characters) carried = new CarriedMovies(particles, characters, OwnerShown);
    }

    /// <summary>
    /// Whether the viewing player has explored a cell, from the grid mirror the records' patches keep (a revealed harbour's
    /// effect plays only on an explored cell); unset: nowhere.
    /// </summary>
    public Func<MapPos, bool>? Explored { get; set; }

    IParticles? Particles { get; }
    IBuildingPlaces? Buildings { get; }
    ICharacterPlaces? Characters { get; }

    /// <summary>
    /// The events of one published record, in order, then the building buffs (with the frame's last record, <see cref="TickRecord.MoreFollow"/>).
    /// </summary>
    public void Apply(TickRecord record)
    {
        foreach (var e in record.Events.Span)
        {
            Apply(e, record.Tick);
            spawns.Apply(e);
        }
        // the buffs and the movies' owners as the frame's ticks left them: once per frame, with its last record
        if (record.Tick < 0 || record.MoreFollow) return;
        UpdateBuffs();
        carried?.Update();
    }

    void Apply(SimEvent e, int tick)
    {
        switch (e)
        {
            case BuildingAdded a when a.Type?.Definition is BuildingDef:
                Forget(a.Id.Value);
                sites[a.Id.Value] = new Site(BuffEffects.Length) { Scaffold = a.RemainingA > 0 || a.RemainingB > 0 };
                break;
            case ConstructionChanged c when sites.TryGetValue(c.Id.Value, out var s):
                s.Scaffold = c.RemainingA > 0 || c.RemainingB > 0;
                break;
            case BuildingCompleted c when sites.TryGetValue(c.Id.Value, out var s):
                s.Scaffold = false;
                break;
            case UpgradeStarted u when sites.TryGetValue(u.Id.Value, out var s):
                s.Upgrading = true;
                break;
            case UpgradeCancelled u when sites.TryGetValue(u.Id.Value, out var s):
                s.Upgrading = false;
                break;
            case BuildingRenderInputsChanged i when sites.TryGetValue(i.Building.Value, out var s):
                s.Tests = i.Inputs.Buffs;
                break;
            case EntityRemoved r when r.Kind == EntityKind.Building:
                Forget(r.Id.Value);
                break;
            case EntityRemoved r:
                carried?.OwnerGone(r.Id.Value);
                break;
            case SacrificeState s:
                OnSacrificeState(s);
                break;
            case SacrificeEffectApplied a:
                OnSacrificeEffect(a);
                break;
            case StrikeLanded k:
                OnStrike(k);
                break;
            case EffectShown shown:
                if (Explored?.Invoke(shown.Cell) == true) Particles?.OneShot(shown.Effect, geometry.CellCenter(shown.Cell));
                break;
        }
    }

    // the logic building is gone: no test and no sacrifice callback reaches its render object any more (the original's lookup by
    // logic object, BuildingRenderer::BeginDemolition S 006a18e0 erases the entry). Its buffs and its movie are members of that
    // object and run on while it sinks (Building::Update S 006abcf0 returns once demolishProgress is 0 or more), until its
    // destructor (S 006ab040) ends them: the building layer lets go of the node then (IParticles.LetGo)
    void Forget(long id)
    {
        sites.Remove(id);
        sacrificeMovies.Remove(id);
    }

    // ── sacrifices (S 00681850, S 00681890, S 006818d0, S 00681900, S 00681930) ─────────────────────────────────────────────

    void OnSacrificeState(SacrificeState s)
    {
        long b = s.Building.Value;
        var def = s.Definition?.Definition as SacrificeDef;
        switch (s.State)
        {
            case SacrificeStateKind.Started:
                if (def is null) return;
                running[s.Sacrifice.Value] = def;
                // StartSacrificeEffect S 006acf10: back-dated by duration − remaining ticks, so a movie re-attached after a load
                // stays in phase; the event carries the ticks left when it was announced
                int remaining = s.RemainingTicks >= 0 ? s.RemainingTicks : def.Duration;
                PlayAtBuilding(b, Looks.Of(SceneEffectLooks.SacrificeStarted, def.GfxName), remaining, def.Duration);
                break;
            case SacrificeStateKind.ResearchStarted:
                if (def is null) return;
                // back-dated by the ticks the research has run, as the sacrifice's movie: from its first keyframe at the start, in
                // phase after a load. [original-bug] StartResearchEffect S 006acf70 passes (researchDuration − start,
                // researchDuration), which back-dates by the start tick itself: the ignite sound, a keyframe with a duration, is
                // past its end and never plays, and the fire's loop starts at once
                int left = s.RemainingTicks >= 0 ? s.RemainingTicks : def.ResearchDuration;
                PlayAtBuilding(b, Looks.Of(SceneEffectLooks.SacrificeResearched), left, def.ResearchDuration);
                break;
            case SacrificeStateKind.Ordered:
                PlayAtBuilding(b, Looks.Of(SceneEffectLooks.SacrificeOrdered), 0, 0);
                break;
            case SacrificeStateKind.Removed:
                running.Remove(s.Sacrifice.Value);
                StopAtBuilding(b);
                break;
            case SacrificeStateKind.ResearchEnded:
            case SacrificeStateKind.OrderEnded:
                StopAtBuilding(b);
                break;
        }
    }

    // SacrificeBuilding::StartEffect S 006ace00: the old movie stops, the new one starts back-dated
    void PlayAtBuilding(long building, string movie, int startTick, int endTick)
    {
        StopAtBuilding(building);
        if (movie.Length == 0 || Particles is not { } particles || Buildings is not { } layer || layer.Node(building) is not { } node) return;
        double start = EffectMovieTiming.StartTime(renderer.Clock.Game, startTick, endTick, tickSeconds);
        if (particles.Play(movie, node, link => layer.LinkTransform(building, link) ?? Transform3D.Identity, start) is { } play)
        {
            sacrificeMovies[building] = play;
            movies++;
        }
    }

    void StopAtBuilding(long building)
    {
        if (sacrificeMovies.Remove(building, out var m)) Particles?.StopMovie(m);
    }

    // slots +0xb8 (Scene::AddShipEffectInstance S 0067f3b0), +0xbc (OnSacrificeAppliedToSettler S 006819a0), +0xc0
    // (OnSacrificeAppliedToCell S 00681fd0), +0xc4 (OnBuildingRevealedBySacrifice S 00681960): the sacrifice definition's
    // buffGfxName (+0x3c)
    void OnSacrificeEffect(SacrificeEffectApplied a)
    {
        if (Particles is not { } particles) return;
        var def = running.GetValueOrDefault(a.Sacrifice.Value) ?? a.Definition?.Definition as SacrificeDef;
        if (def is null) return;
        string name = Looks.Of(a.Kind switch
        {
            SacrificeEffectKind.SinkShip => SceneEffectLooks.ShipSunk,
            SacrificeEffectKind.HealUnit => SceneEffectLooks.SoldierHealed,
            SacrificeEffectKind.RevealBuilding => SceneEffectLooks.BuildingRevealed,
            _ => SceneEffectLooks.HarbourRevealed,
        }, def.BuffGfxName);
        if (name.Length == 0) return;
        long id = a.Subject.Value;
        switch (a.Kind)
        {
            case SacrificeEffectKind.SinkShip:
            case SacrificeEffectKind.HealUnit:
                if (carried?.Play(name, id) == true) movies++;
                break;
            case SacrificeEffectKind.RevealBuilding:
                // Building::AddAttachment: a movie of its own beside the sacrifice movie
                if (Buildings is not { } layer || layer.Node(id) is not { } node) return;
                if (particles.Play(name, node, link => layer.LinkTransform(id, link) ?? Transform3D.Identity) is not null) movies++;
                break;
            case SacrificeEffectKind.RevealNavyObject:
                // a particle effect named like the movie (looked up without regard to case: "explore" is Explore.pfx), at the
                // cell, only when the viewing player has explored it
                if (a.Cell.IsNone || Explored?.Invoke(a.Cell) != true) return;
                particles.OneShot(name, geometry.CellCenter(a.Cell));
                break;
        }
    }

    // a figure or ship whose ground the viewing player has explored (a ship has no logic cell in its record: the cell it is on)
    bool OwnerShown(long id) => Characters is not { } characters || characters.IsExplored(id)
        && (fog is null || characters.Position(id) is not { } p || geometry.CellAt(p.X, p.Z) is not { } c || fog.ShowsCell(c.X, c.Y));

    // ── fights (S 00683530) ───────────────────────────────────────────────────────────────────────────────────────────────

    // HitDamage at the struck settler's drawn position (CCharacterMgr's object of the subject, gfx +0x84 → +0x58), turned to
    // the event's vertex: the striker's (Fight::TryApplyStrike S 00779980) or the source cell's of a projectile
    // (MilitaryProjectile::Update S 00572fa0); started and let go at once
    void OnStrike(StrikeLanded k)
    {
        if (Looks.Of(SceneEffectLooks.Strike) is not { Length: > 0 } effect) return;
        if (Particles is not { } particles || !k.Target.IsValid || Characters?.Position(k.Target.Value) is not { } sampled) return;
        // drawn: the character's own transform this frame (bone -1), else its latest sample
        var at = Characters.TryAttachment(k.Target.Value, -1, out var drawn) ? drawn.Origin : sampled;
        if (particles.OneShot(effect, StrikePlace(at, geometry.Vertex(k.At.X, k.At.Y))) is not null) strikes++;
    }

    /// <summary>
    /// Where and how turned a strike's effect starts (S 00683530): at the struck settler <paramref name="struck"/>, by the yaw of
    /// the direction to <paramref name="from"/> (<see cref="CharacterTurn.Towards"/>, S 006eedc0), so the effect's +z in the
    /// original's axes, along which <c>HitDamage</c> sprays, points there. Both points in Godot's axes, in which a
    /// <c>RotationY(yaw)</c> of the original is a turn by −yaw. The direction is the 3D one, so a striker far above (a tower's
    /// archer) turns it a little aside, as in the original. A strike from the settler's own place is not turned.
    /// </summary>
    public static Transform3D StrikePlace(Vector3 struck, Vector3 from) =>
        new(new Basis(Vector3.Up, -(CharacterTurn.Towards(struck, from) ?? 0f)), struck);

    // ── building buffs (S 006abcf0) ───────────────────────────────────────────────────────────────────────────────────────

    void UpdateBuffs()
    {
        if (Particles is not { } particles || Buildings is not { } layer) return;
        foreach (var (id, s) in sites)
        {
            if (s.Scaffold || s.Upgrading || layer.Node(id) is not { } node) continue;
            var tests = s.Tests;
            for (int i = 0; i < s.Buffs.Length; i++)
            {
                // an empty effect: the buff's look says that nothing shows
                if (tests[i] is not { } runs || BuffEffects[i].Length == 0) continue;
                var e = s.Buffs[i];
                bool live = e is { Alive: true, Emits: true };
                if (runs && !live)
                {
                    // at the building's position when it starts, not moved with it (S 006abcf0 passes worldPos)
                    if ((s.Buffs[i] = particles.Start(BuffEffects[i], node, Vector3.Zero)) is not { } started) continue;
                    started.Anchor();
                    buffs++;
                }
                else if (!runs && e is not null)
                {
                    particles.Stop(e, immediate: true);
                    s.Buffs[i] = null;
                }
            }
        }
    }

    /// <summary>
    /// A line for the renderer's report.
    /// </summary>
    public string Summary => $"scene effects: {movies} movies, {strikes} strikes, {buffs} buffs, {spawns.Started} spawns started; {sacrificeMovies.Count} sacrifice movies and {carried?.Count ?? 0} on figures and ships playing";
}
