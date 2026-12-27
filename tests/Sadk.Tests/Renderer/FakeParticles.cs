using Core.Game.Rendering.FogOfWar;
using Core.Game.Rendering.Particles;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The renderer's particles for the rules that start and stop them, without a scene tree: what was started, where, and how it was
/// let go.
/// </summary>
sealed class FakeParticles : IParticles
{
    public sealed class Effect(string name, Transform3D at) : IEffectHandle
    {
        public string Name => name;
        public Transform3D At { get; private set; } = at;
        public bool Alive => true;
        public bool Emits { get; private set; } = true;
        // how the owner let it go: null while held, else Stop's immediate
        public bool? LetGo;

        public void SetEmitting(bool on, double now) => Emits = on;
        public void TurnTo(Transform3D to) => At = to;
    }

    public sealed class Movie(string name, Func<string?, Transform3D> place) : IMovieHandle
    {
        public string Name => name;
        public Transform3D Place(string? link) => place(link);
        public bool Done { get; set; }
        public bool Shown { get; private set; } = true;
        public bool Stopped;

        public void SetShown(bool shown) => Shown = shown;
    }

    public readonly List<Effect> Effects = new();
    public readonly List<Movie> Movies = new();
    public bool Refuses;

    public IEffectHandle? Start(string effect, Node3D? owner, Vector3 position, double? startedAt = null) =>
        Start(effect, owner, new Transform3D(Basis.Identity, position), startedAt);

    public IEffectHandle? Start(string effect, Node3D? owner, Transform3D at, double? startedAt = null)
    {
        if (Refuses) return null;
        var e = new Effect(effect, at);
        Effects.Add(e);
        return e;
    }

    public IEffectHandle? OneShot(string effect, Vector3 world) => OneShot(effect, new Transform3D(Basis.Identity, world));

    public IEffectHandle? OneShot(string effect, Transform3D at)
    {
        var e = Start(effect, null, at);
        Stop(e, immediate: false);
        return e;
    }

    public void Follow(IEffectHandle? e, Func<double, Vector3> where) { }

    public void Stop(IEffectHandle? e, bool immediate)
    {
        if (e is Effect effect) effect.LetGo = immediate;
    }

    public IMovieHandle? Play(string? movie, Node3D? owner, Func<string?, Transform3D> place, double? startTime = null)
    {
        if (movie is null or "unknown") return null;
        var m = new Movie(movie, place);
        Movies.Add(m);
        return m;
    }

    public void StopMovie(IMovieHandle? play) => ((Movie)play!).Stopped = true;
}

/// <summary>
/// A fog of war that shows the listed 4 × 4 blocks.
/// </summary>
sealed class FakeFog : IFogOfWar
{
    public readonly HashSet<(int, int)> Blocks = new();
    public bool HasViewer => true;
    public bool Active => true;
    public bool IsExplored(int x, int y) => ShowsBlockOf(x, y);
    public bool ShowsCell(int x, int y) => ShowsBlockOf(x, y);
    public bool ShowsBlockOf(int x, int y) => Blocks.Contains((x / 4, y / 4));
}
