using Godot;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// core.game's particle layer (docs/remake/renderer.md §16; sadk-resurrected docs/sim/particles.md): it starts effects for
/// their owners (the building layer's fires, demolitions and work clips, the characters' animation events, the scene's
/// one-shots), keeps what is in view within the bound of the detail setting (<see cref="EmitterBudget"/>), and frees an emitter once
/// its owner let it go (<see cref="Stop"/>) and nothing of it shows any more (<c>ParticleManager::CullAndSortEmitters</c> S 004e0660 deletes only
/// emitters an owner let go, when they show no particle; particles.md §3.8). An emitter its owner still holds is never
/// freed: paused or run out, it is parked (<see cref="EffectEmitter.Parked"/>) until it emits again, so the owner's handle
/// stays valid. An emitter lives under its owner's node when it has one (it moves and hides with it) until that node lets it go
/// (<see cref="LetGo"/>), else under the layer's <c>Particles</c> node.
/// <code><![CDATA[
/// var fire = particles.Start("BuildingFire", buildingNode, firePoint);   // an owned, endless effect
/// particles.Stop(fire, immediate: true);                                // fades out and frees itself
/// particles.OneShot("DemolitionDust", worldPos);                        // runs out on its own
/// ]]></code>
/// </summary>
public sealed class ParticleLayer : IMapLayer, IParticles
{
    readonly List<EffectEmitter> live = new();
    readonly List<MoviePlay> movies = new();
    readonly List<(EffectEmitter Emitter, Func<double, Vector3> Where)> followers = new();
    readonly EmitterBudget budget = new();
    readonly FrustumPlanes frustum = new();
    readonly List<(float Distance, int Particles, EffectEmitter Emitter)> inView = new();
    MapRenderer? renderer;
    // the shown renderer's clock (WorldRenderer.Clock): the emitters' and movies' times
    IPresentationClock clock = new PresentationClock();
    ParticleEffects? effects;
    // draws the emitters in the display pass; null where the renderer has none
    ParticleField? field;
    ParticleDetail detail = ParticleDetail.Faithful;
    uint seeds;
    int started;

    public string Name => "core.game.particles";

    /// <summary>
    /// The node of the emitters without an owner node, under the renderer's pausable <see cref="WorldRenderer.Animated"/>.
    /// </summary>
    public Node3D? Root { get; private set; }

    /// <summary>
    /// The effects of the mod set, once a map is shown.
    /// </summary>
    public ParticleEffects? Effects => effects;

    /// <summary>
    /// The live emitters.
    /// </summary>
    public IReadOnlyList<EffectEmitter> Emitters => live;

    /// <summary>
    /// The bound in force and what it left out of the last frame's picture.
    /// </summary>
    public EmitterBudget Budget => budget;

    /// <summary>
    /// The detail effects start with: the setting <c>&lt;Particles detail&gt;</c> when a map is shown and whenever it changes.
    /// </summary>
    public ParticleDetail Detail
    {
        get => detail;
        set
        {
            detail = value;
            budget.Particles = effects?.Looks.Budget(value).Particles ?? 0;
            // off hides what runs; the owners' next starts are refused until it is on again
            foreach (var e in live) ShowOrHide(e);
        }
    }

    // an emitter shows unless the detail is off, nothing of it is left, what it runs on is hidden or the bound leaves it out
    void ShowOrHide(EffectEmitter e) => e.Visible = detail != ParticleDetail.Off && !e.Parked && !e.Hidden && !e.LeftOut;

    /// <summary>
    /// The movies' keyframe sounds (<c>EffectMovieElement::Start</c> S 006c6bc0); the shown map's mod set through the run's audio
    /// unless set before.
    /// </summary>
    public Audio.WorldSounds? Sounds { get; set; }

    bool ownSounds;

    public void ProvideServices(RenderServices services) => services.Provide<IParticles>(this);

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        clock = renderer.Clock;
        if (Sounds is null)
        {
            Sounds = Audio.WorldSounds.Of(renderer.Context);
            ownSounds = true;
        }
        effects = renderer.Context.Shared(() => new ParticleEffects(renderer.Context));
        field = renderer.Display is { } display ? new ParticleField(display, effects) : null;
        Root = new Node3D { Name = "Particles" };
        renderer.Animated.AddChild(Root);
        Detail = renderer.Settings.Particles;
    }

    public void Clear()
    {
        foreach (var m in movies.ToList()) StopMovie(m);
        movies.Clear();
        if (ownSounds)
        {
            Sounds = null;
            ownSounds = false;
        }
        followers.Clear();
        foreach (var e in live.ToList()) Free(e);
        live.Clear();
        field?.Free();
        field = null;
        if (Root is not null)
        {
            Root.GetParent()?.RemoveChild(Root);
            Root.QueueFree();
            Root = null;
        }
        renderer = null;
    }

    public void ApplySettings()
    {
        if (renderer is not null && renderer.Settings.Particles != detail) Detail = renderer.Settings.Particles;
    }

    /// <summary>
    /// Every frame: an emitter whose particles are all done goes when its owner let it go (a stopped fire, a finished
    /// one-shot) and is parked while its owner holds it (a paused speed effect, a carrier's boat at rest); a parked one whose
    /// owner made it emit again shows again (<see cref="EmitterLife.Next"/>).
    /// </summary>
    public void Frame(double delta)
    {
        double now = clock.Game;
        for (int i = movies.Count - 1; i >= 0; i--)
        {
            var m = movies[i];
            if (m.Owner is { } o && !GodotObject.IsInstanceValid(o))
            {
                StopMovie(m);                                   // its owner went: let go, and off the list already
                continue;
            }
            Advance(m, now);
            if (m.Follows) FollowLinks(m);
            if (m.Done) movies.RemoveAt(i);
        }
        for (int i = followers.Count - 1; i >= 0; i--)
        {
            var (e, where) = followers[i];
            if (!GodotObject.IsInstanceValid(e) || !e.Emits) followers.RemoveAt(i);
            else e.Position = where(now);
        }
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var e = live[i];
            switch (EmitterLife.Next(e.Attached, e.Parked, now >= e.EndsAt))
            {
                case EmitterFate.Free:
                    Free(e);
                    break;
                case EmitterFate.Park:
                    e.Parked = true;
                    ShowOrHide(e);
                    break;
                case EmitterFate.Wake:
                    e.Parked = false;
                    ShowOrHide(e);
                    break;
            }
        }
        if (renderer is not null) KeepWithin(renderer.Camera);
        if (renderer is not null) field?.Frame(live, now, renderer.Camera, renderer.Environment.Mirror, renderer.Environment.Fog?.End ?? 0);
    }

    // the detail level's bound: once the live emitters together exceed it, those in the camera's view are counted, and the ones
    // farthest from it that find no room are left out until they do. Without a bound, or within it, nothing is left out
    void KeepWithin(Camera3D camera)
    {
        long all = 0;
        if (budget.Bounded)
            foreach (var e in live)
                if (!e.Parked && !e.Hidden) all += e.Drawn;
        if (all <= budget.Particles)
        {
            if (budget.LeftOut == 0) return;
            foreach (var e in live)
                if (e.LeftOut)
                {
                    e.LeftOut = false;
                    ShowOrHide(e);
                }
            budget.LeftOut = 0;
            return;
        }
        var eye = camera.GlobalPosition;
        var planes = frustum.Read(camera);
        inView.Clear();
        foreach (var e in live)
        {
            if (e.Parked || e.Hidden || e.Setup is not { } setup) continue;
            // around the emitter however it is turned: only what is in view is counted, and only that can be left out
            float reach = MathF.Max(setup.BoundsMin.Length(), setup.BoundsMax.Length());
            var at = e.GlobalPosition;
            if (MirrorRequests.InFrustum(planes, new Aabb(at - new Vector3(reach, reach, reach), new Vector3(reach, reach, reach) * 2)))
                inView.Add((at.DistanceSquaredTo(eye), e.Drawn, e));
            else if (e.LeftOut)
            {
                e.LeftOut = false;
                ShowOrHide(e);
            }
        }
        inView.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        int particles = 0;
        budget.LeftOut = 0;
        foreach (var (_, count, e) in inView)
        {
            particles += count;
            bool leftOut = !budget.Shows(particles, count);
            if (leftOut) budget.LeftOut++;
            if (leftOut == e.LeftOut) continue;
            e.LeftOut = leftOut;
            ShowOrHide(e);
        }
    }

    /// <summary>
    /// Starts an effect (<c>Particles::StartByName</c> S 00696620 with <c>active</c> and <c>emitting</c> set): under
    /// <paramref name="owner"/> at <paramref name="position"/> in the owner's space, or without an owner at the world
    /// position, with the identity rotation in world space (the quaternion S 008828d4 the building's fires
    /// <c>UpdateFireEffects</c> S 006abbb0, its buffs <c>Building::Update</c> S 006abcf0 and the one-shots pass), whatever the
    /// owner's turn. Null when the effect is unknown or the detail is off.
    /// <paramref name="startedAt"/> is the presentation time the particles' timeline starts at (now by default; an animation
    /// event starts its effect at the event's scheduled time).
    /// </summary>
    public EffectEmitter? Start(string effect, Node3D? owner, Vector3 position, double? startedAt = null)
    {
        var turn = Basis.Identity;
        if (owner is not null && GodotObject.IsInstanceValid(owner))
            turn = EffectEmitter.RotationOf(owner.IsInsideTree() ? owner.GlobalBasis : owner.Basis).Inverse();
        return Start(effect, owner, new Transform3D(turn, position), startedAt);
    }

    /// <summary>
    /// Starts an effect placed and turned by <paramref name="at"/> in the owner's space (the world's without an owner): its
    /// origin is the emitter's position and its rotation, without scale, turns the particles' start offsets and velocities
    /// (<c>Particles::StartByName</c> S 00696620 with a position and a quaternion; <c>R(q)</c> of particles.md §3.3). An effect
    /// movie's keyframe (<c>EffectMovieElement::Start</c> S 006c6bc0) and an animation's particle event
    /// (<c>ParticleEvent::Start</c> S 006b05e0) start this way.
    /// </summary>
    public EffectEmitter? Start(string effect, Node3D? owner, Transform3D at, double? startedAt = null)
    {
        if (Root is null || effects is null || detail == ParticleDetail.Off) return null;
        if (effects.Get(effect) is not { } fx) return null;
        // the display pass draws it where there is one and the effect's pass has a shader for it, else Godot's particles
        bool displayed = field is not null && effects.DisplayMaterial(fx.Setup.Pass) is not null;
        var shader = displayed ? null : effects.ProcessShader;
        if (!displayed && shader is null) return null;
        var setup = EmitterSetup.For(fx.Definition, effects.Looks.Budget(detail).Share);
        double now = clock.Game;
        var e = new EffectEmitter { Name = $"{fx.Name} {++started}" };
        e.Configure(fx, setup, shader, NextSeed(), startedAt ?? now);
        if (setup.Lasts is { } lasts) e.EndsAt = e.StartedAt + lasts;
        e.Attached = true;
        e.TurnTo(at);
        e.Gone = Forget;
        e.OwnerNode = owner;
        live.Add(e);
        (owner ?? Root).AddChild(e);
        return e;
    }

    /// <summary>
    /// A one-shot at a world position that its owner lets go at once (<c>StartByName</c> then <c>Stop(false)</c>, as the
    /// demolition S 006ab840 and the scene's one-shots do): it runs out by itself when its effect has <c>maxLoops &gt; 0</c>;
    /// an endless effect started this way stops emitting at once, as in the original, whose temporary handle's destructor
    /// (<c>Particles::dtor</c> S 00696570) ends what <c>Stop(false)</c> left running.
    /// </summary>
    public EffectEmitter? OneShot(string effect, Vector3 world) => OneShot(effect, new Transform3D(Basis.Identity, world));

    /// <summary>
    /// <see cref="OneShot(string, Vector3)"/> placed and turned by <paramref name="at"/> in the world.
    /// </summary>
    public EffectEmitter? OneShot(string effect, Transform3D at)
    {
        var e = Start(effect, null, at);
        Release(e);
        return e;
    }

    /// <summary>
    /// A node effects were started under is about to be freed (<c>Building::dtor</c> S 006ab040, which ends the building's fires,
    /// clip events, movies and buffs through their handles' destructors): its movies stop (<see cref="StopMovie"/>), every emitter
    /// under it that is still held stops emitting, and each of them moves to the layer's own node where it is in the world, so
    /// what is in flight finishes (the original's particle manager owns the emitters, not the building). Under a hidden node
    /// nothing shows, so there they end at once.
    /// </summary>
    public void LetGo(Node3D owner)
    {
        if (Root is null) return;
        for (int i = movies.Count - 1; i >= 0; i--)
            if (movies[i].Owner is { } on && (on == owner || GodotObject.IsInstanceValid(on) && owner.IsAncestorOf(on))) StopMovie(movies[i]);
        bool shown = owner.IsVisibleInTree();
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var e = live[i];
            if (e.OwnerNode is not { } on || on != owner && !(GodotObject.IsInstanceValid(on) && owner.IsAncestorOf(on))) continue;
            if (e.Attached) Stop(e, immediate: true);
            e.OwnerNode = null;
            if (!shown || e.Parked)
            {
                Free(e);
                continue;
            }
            var at = e.GlobalTransform;
            // only moved, not gone
            e.Gone = null;
            e.GetParent()?.RemoveChild(e);
            e.TopLevel = false;
            Root.AddChild(e);
            e.GlobalTransform = at;
            e.Gone = Forget;
        }
    }

    /// <summary>
    /// Moves an emitter every frame to <paramref name="where"/> of the presentation time while it emits
    /// (<c>Particles::SetEmitterPositionAndColor</c> S 00696450 from its owner's update: a flying projectile's trail).
    /// </summary>
    public void Follow(EffectEmitter? e, Func<double, Vector3> where)
    {
        if (e is null) return;
        e.Position = where(clock.Game);
        followers.Add((e, where));
    }

    /// <summary>
    /// The movies playing.
    /// </summary>
    public IReadOnlyList<MoviePlay> Movies => movies;

    /// <summary>
    /// Plays an effect movie on an owner (<c>EffectList::AddEffect</c> S 006c6ac0 with the owner's model and matrix): its
    /// keyframes start and stop by the time since <paramref name="startTime"/> (<see cref="EffectMovieTiming"/>), each placed and
    /// turned by <paramref name="place"/> of its link, under <paramref name="owner"/> (or in world space without one). Null when the movie
    /// is unknown (an exact name, <c>FindEffectMovieByName</c> S 006858b0) or has no keyframes, or no map is shown. The first
    /// frame runs at once (<c>SacrificeBuilding::StartEffect</c> S 006ace00 updates the new list in the same call).
    /// </summary>
    public MoviePlay? Play(string? movie, Node3D? owner, Func<string?, Transform3D> place, double? startTime = null)
    {
        if (Root is null || effects?.Movies.Get(movie) is not { } m) return null;
        var play = new MoviePlay(m, owner, place, startTime ?? clock.Game) { ShownChanged = Show };
        movies.Add(play);
        Advance(play, clock.Game);
        return play;
    }

    // EffectList::SetVisible S 006c66d0
    void Show(MoviePlay play)
    {
        foreach (var e in play.Emitters)
            if (e is not null && GodotObject.IsInstanceValid(e)) Show(e, play.Shown);
    }

    void Show(EffectEmitter e, bool shown)
    {
        if (e.Hidden != shown) return;
        e.Hidden = !shown;
        ShowOrHide(e);
    }

    /// <summary>
    /// Stops a movie and drops it (<c>EffectList::StopAndClear</c> S 006c68a0, then its deletion): every keyframe's effect is
    /// let go (<c>Particles::Stop(false)</c>) and its handle destroyed (<c>Particles::dtor</c> S 00696570 stops the emitting), so an
    /// endless effect stops being born at once and its particles in flight finish, and an effect with <c>maxLoops &gt; 0</c> runs
    /// out its loops.
    /// </summary>
    public void StopMovie(MoviePlay? play)
    {
        if (play is null) return;
        for (int i = 0; i < play.States.Length; i++)
        {
            Release(play.Emitters[i]);
            play.Emitters[i] = null;
            StopSound(play, i);
            play.States[i] = MovieFxState.Stopped;
            play.Present[i] = false;
        }
        movies.Remove(play);
    }

    // EffectMovieElement::Start S 006c6bc0: the keyframe's sound (FindSoundIdByName) at the element's world position, the element
    // its source
    void StartSound(MoviePlay play, int i, EffectMovieFx fx)
    {
        if (fx.Sound is not { Length: > 0 } name || Sounds is not { } sounds) return;
        var source = new MovieSound(play, fx.Link, sounds.IdOf(name));
        play.Sounds[i] = source;
        sounds.Play(source.Sound, source.SoundPosition, source);
    }

    // EffectMovieElement::Stop S 006c6790: with a sound, the element stops being a source (its looping sound stops, a one-shot
    // plays on where it was)
    void StopSound(MoviePlay play, int i)
    {
        if (play.Sounds[i] is not { } source) return;
        play.Sounds[i] = null;
        if (source.Sound != -1) Sounds?.RemoveSource(source);
    }

    // EffectList::Update S 006c6d20: every keyframe, last to first
    void Advance(MoviePlay play, double now)
    {
        float elapsed = (float)(now - play.StartTime);
        for (int i = play.States.Length - 1; i >= 0; i--)
        {
            if (!play.Present[i]) continue;
            var fx = play.Movie.Keyframes[i];
            switch (EffectMovieTiming.Step(fx, play.States[i], elapsed))
            {
                case MovieFxStep.Start:
                    // particles at the link's position and rotation of now (GetWorldRotationAndPosition S 006c6a60), with the
                    // start time now (S 006c6bc0 passes *now)
                    if (fx.Particles is { } name)
                    {
                        var owner = play.Owner is { } o && GodotObject.IsInstanceValid(o) ? o : null;
                        if ((play.Emitters[i] = Start(name, owner, play.Place(fx.Link), now)) is { } e)
                        {
                            // only a figure's or a ship's effect follows its owner; a building's stays where it started
                            if (!play.Follows) e.Anchor();
                            Show(e, play.Shown);
                        }
                    }
                    StartSound(play, i, fx);
                    play.States[i] = MovieFxState.Running;
                    break;
                case MovieFxStep.Stop:
                    // Particles::Stop(false): an effect with maxLoops > 0 is let go to run out; an endless one stays until the
                    // element is deleted in the next update; the element's sound source goes
                    Stop(play.Emitters[i], immediate: false);
                    StopSound(play, i);
                    play.States[i] = MovieFxState.Stopped;
                    break;
                case MovieFxStep.Remove:
                    Release(play.Emitters[i]);
                    play.Emitters[i] = null;
                    play.Present[i] = false;
                    break;
            }
        }
    }

    // EffectList::UpdateEmitterTransforms S 006c6da0 (a character's or a ship's movie): every element's emitter that is still
    // attached to it (a running one, or a stopped endless one, which Stop(false) does not let go) moves to its link now and
    // turns to its rotation (SetEmitterPositionAndColor S 00696450: SetPosition, SetRotation)
    static void FollowLinks(MoviePlay play)
    {
        for (int i = play.States.Length - 1; i >= 0; i--)
        {
            if (!play.Present[i] || play.Emitters[i] is not { } e || !GodotObject.IsInstanceValid(e) || !e.Attached) continue;
            e.TurnTo(play.Place(play.Movie.Keyframes[i].Link));
        }
    }

    // the owner handle goes (Particles::Stop(false) then Particles::dtor S 00696570, which stops what is still attached as
    // Stop(true) does): an effect with maxLoops > 0 runs out by itself, an endless one stops emitting; both are let go
    void Release(EffectEmitter? e)
    {
        if (e is not null && GodotObject.IsInstanceValid(e)) Stop(e, immediate: e.Setup?.Lasts is null);
    }

    /// <summary>
    /// The owner lets go of an emitter (<c>Particles::Stop</c> S 00696400, particles.md §3.8). Immediate: no particle is born
    /// any more, it is let go, those in flight finish, then it is freed. Otherwise only an effect with <c>maxLoops &gt; 0</c> is
    /// let go to run out; an endless one stays with its owner and goes on emitting (its owner stops it at last with
    /// <paramref name="immediate"/>, as the handle's destructor S 00696570 does).
    /// </summary>
    public void Stop(EffectEmitter? e, bool immediate)
    {
        if (e is null || !GodotObject.IsInstanceValid(e)) return;
        if (immediate) e.SetEmitting(false, clock.Game);
        if (immediate || e.Setup?.Lasts is not null) e.Attached = false;
    }

    // the service hands out and takes its emitters and movies as handles
    IEffectHandle? IParticles.Start(string effect, Node3D? owner, Vector3 position, double? startedAt) => Start(effect, owner, position, startedAt);
    IEffectHandle? IParticles.Start(string effect, Node3D? owner, Transform3D at, double? startedAt) => Start(effect, owner, at, startedAt);
    IEffectHandle? IParticles.OneShot(string effect, Vector3 world) => OneShot(effect, world);
    IEffectHandle? IParticles.OneShot(string effect, Transform3D at) => OneShot(effect, at);
    void IParticles.Follow(IEffectHandle? e, Func<double, Vector3> where) => Follow(e as EffectEmitter, where);
    void IParticles.Stop(IEffectHandle? e, bool immediate) => Stop(e as EffectEmitter, immediate);
    IMovieHandle? IParticles.Play(string? movie, Node3D? owner, Func<string?, Transform3D> place, double? startTime) => Play(movie, owner, place, startTime);
    void IParticles.StopMovie(IMovieHandle? play) => StopMovie(play as MoviePlay);

    /// <summary>
    /// Takes an emitter away at once (<c>ParticleManager::RemoveEmitter</c> S 004dfd40: its owner went).
    /// </summary>
    public void Remove(EffectEmitter? e)
    {
        if (e is not null && GodotObject.IsInstanceValid(e)) Free(e);
    }

    void Free(EffectEmitter e)
    {
        if (GodotObject.IsInstanceValid(e))
        {
            e.GetParent()?.RemoveChild(e);           // leaves the tree: Forget
            e.QueueFree();
        }
        else Forget(e);
    }

    void Forget(EffectEmitter e) => live.Remove(e);

    // a different stream per emitter (the original reseeds with the start position, particles.md §3.4)
    uint NextSeed() => unchecked(++seeds * 0x9e3779b9u);

    public void Report(List<string> lines)
    {
        if (effects is null) return;
        int particles = live.Where(e => !e.Parked).Sum(e => e.Drawn), parked = live.Count(e => e.Parked);
        if (movies.Count > 0) lines.Add($"effect movies: {string.Join(", ", movies.GroupBy(m => m.Movie.Name).Select(g => $"{g.Key} {g.Count()}"))}");
        lines.Add($"particles: {live.Count} emitters with {particles} particles, {parked} parked ({detail}; {started} started, "
                  + (budget.Bounded ? $"at most {budget.Particles} particles in view, {budget.LeftOut} emitters left out" : "no bound") + $"); {effects.Names.Count()} effect files");
        if (field is { Drawn: var d }) lines.Add($"  display pass: {d.Emitters} emitters with {d.Particles} particles in {d.Draws} draws in the last frame");
        foreach (var g in live.GroupBy(e => e.Effect).OrderBy(g => g.Key, StringComparer.Ordinal))
            lines.Add($"  {g.Key}: {g.Count()} emitters, {g.Where(e => !e.Parked).Sum(e => e.Drawn)} particles, {g.Count(e => e.Parked)} parked");
        foreach (var l in effects.Log) lines.Add("  " + l);
    }
}
