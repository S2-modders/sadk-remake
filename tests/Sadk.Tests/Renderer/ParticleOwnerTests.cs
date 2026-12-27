using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// Who starts a particle effect, where, and when it ends, without a scene tree (docs/remake/renderer.md §16.1; sadk-resurrected
/// docs/sim/particles.md §3.13): a strike, the movies on figures and ships, a spawn point.
/// </summary>
public sealed class ParticleOwnerTests
{
    // figures and ships by id: where they are, and the bones they have
    sealed class Figures : ICharacterPlaces
    {
        public readonly Dictionary<long, Transform3D> At = new();
        public readonly HashSet<long> Undrawn = new();

        public int BoneIndex(long id, string bone) => At.ContainsKey(id) && bone == "Bip01 Spine" ? 3 : -1;
        public int? LinkBone(long id) => null;

        public bool TryAttachment(long id, int bone, out Transform3D world)
        {
            world = default;
            if (Undrawn.Contains(id) || !At.TryGetValue(id, out var at)) return false;
            world = bone == 3 ? at.Translated(new Vector3(0, 2, 0)) : at;
            return true;
        }

        public bool IsDrawn(long id) => At.ContainsKey(id) && !Undrawn.Contains(id);
        public bool IsExplored(long id) => true;
        public Vector3? Position(long id) => At.TryGetValue(id, out var at) ? at.Origin : null;

        public bool TryTop(long id, out Vector3 top)
        {
            top = default;
            return false;
        }

        public CharacterRecord? Get(long id) => null;
        public IEnumerable<CharacterRecord> Records => [];
    }

    static void AssertNear(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, 4);
        Assert.Equal(expected.Y, actual.Y, 4);
        Assert.Equal(expected.Z, actual.Z, 4);
    }

    // ── a strike (S 00683530) ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>HitDamage</c> starts at the struck soldier and sprays along its own +z of the original's axes (Godot's −z), which the turn
    /// points at the striker.
    /// </summary>
    [Theory]
    [InlineData(10, 0)]
    [InlineData(-10, 0)]
    [InlineData(0, 10)]
    [InlineData(0, -10)]
    [InlineData(3, -4)]
    public void AStrikeSpraysFromTheStruckTowardsTheStriker(float dx, float dz)
    {
        var struck = new Vector3(100, 7, -50);
        var at = SceneEffects.StrikePlace(struck, struck + new Vector3(dx, 0, dz));
        Assert.Equal(struck, at.Origin);
        AssertNear(new Vector3(dx, 0, dz).Normalized(), at.Basis * new Vector3(0, 0, -1));
        AssertNear(Vector3.Up, at.Basis * Vector3.Up);
    }

    [Fact]
    public void AStrikeFromTheStruckOnesOwnPlaceIsNotTurned() =>
        Assert.Equal(Basis.Identity, SceneEffects.StrikePlace(new Vector3(1, 2, 3), new Vector3(1, 2, 3)).Basis);

    // ── the movies on figures and ships ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AMovieFollowsItsOwnersLinkAndNeverLeavesForTheMapsOrigin()
    {
        var (particles, figures) = (new FakeParticles(), new Figures());
        figures.At[7] = new Transform3D(Basis.Identity, new Vector3(50, 1, -20));
        var carried = new CarriedMovies(particles, figures, _ => true);
        Assert.True(carried.Play("heal", 7));
        var movie = Assert.Single(particles.Movies);
        AssertNear(new Vector3(50, 3, -20), movie.Place("Bip01 Spine").Origin);
        // out of view it has no posed bones: its sample stands in
        figures.At[7] = new Transform3D(Basis.Identity, new Vector3(55, 1, -20));
        figures.Undrawn.Add(7);
        AssertNear(new Vector3(55, 1, -20), movie.Place("Bip01 Spine").Origin);
        // the figure is gone: the link stays where it was
        figures.At.Remove(7);
        AssertNear(new Vector3(55, 1, -20), movie.Place("Bip01 Spine").Origin);
    }

    [Fact]
    public void AMovieOnAShipThatIsGoneAtItsFirstFrameStandsWhereTheShipWas()
    {
        var (particles, figures) = (new FakeParticles(), new Figures());
        figures.At[9] = new Transform3D(Basis.Identity, new Vector3(80, -0.1f, -30));
        var carried = new CarriedMovies(particles, figures, _ => true);
        Assert.True(carried.Play("darkCloudsShip", 9));
        figures.At.Remove(9);
        AssertNear(new Vector3(80, -0.1f, -30), particles.Movies[0].Place(null).Origin);
    }

    [Fact]
    public void AMovieEndsWithItsOwner()
    {
        var (particles, figures) = (new FakeParticles(), new Figures());
        figures.At[9] = figures.At[10] = Transform3D.Identity;
        var carried = new CarriedMovies(particles, figures, _ => true);
        carried.Play("darkCloudsShip", 9);
        carried.Play("heal", 10);
        carried.OwnerGone(9);
        carried.OwnerGone(11);                                   // someone without a movie
        Assert.Equal((true, false), (particles.Movies[0].Stopped, particles.Movies[1].Stopped));
        // the other plays to its end and is forgotten
        particles.Movies[1].Done = true;
        carried.Update();
        Assert.Equal(0, carried.Count);
        Assert.False(particles.Movies[1].Stopped);
    }

    [Fact]
    public void AMovieHidesWhileItsOwnerIsUnexplored()
    {
        var (particles, figures) = (new FakeParticles(), new Figures());
        figures.At[9] = Transform3D.Identity;
        bool explored = false;
        var carried = new CarriedMovies(particles, figures, _ => explored);
        carried.Play("darkCloudsShip", 9);
        var movie = particles.Movies[0];
        Assert.False(movie.Shown);
        explored = true;
        carried.Update();
        Assert.True(movie.Shown);
        explored = false;
        carried.Update();
        Assert.False(movie.Shown);
        Assert.False(movie.Stopped);                             // it runs on unseen
    }

    [Fact]
    public void NoMovieOnAnUnknownFigureAndNoneOfAnUnknownName()
    {
        var (particles, figures) = (new FakeParticles(), new Figures());
        figures.At[9] = Transform3D.Identity;
        var carried = new CarriedMovies(particles, figures, _ => true);
        Assert.False(carried.Play("heal", 1));
        Assert.False(carried.Play("unknown", 9));
        Assert.Equal(0, carried.Count);
    }

    // ── a spawn point (S 00682100) ────────────────────────────────────────────────────────────────────────────────

    static Sadk.Engine.Registry.Registry NewRegistry(params (string Kind, string Key, Sadk.Engine.Registry.Def Def, int Id)[] entries)
    {
        var r = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(r, "engine");
        foreach (var e in entries) r.Define(e.Kind, e.Key, e.Def, "test", e.Id);
        return r;
    }

    [Fact]
    public void ASpawnPointPlaysItsTypesEffectOnceWhereTheGroundIsShown()
    {
        var registry = NewRegistry(
            (BaseKinds.SpawnPointType, "deer", new SpawnPointTypeDef { ParticleName = "AnimalSpawned" }, 1),
            (BaseKinds.SpawnPointType, "fish", new SpawnPointTypeDef(), 2));
        var deer = registry.GetById(BaseKinds.SpawnPointType, 1);
        var fish = registry.GetById(BaseKinds.SpawnPointType, 2);
        var particles = new FakeParticles();
        var fog = new FakeFog();
        var spawns = new SpawnPointEffects(particles, c => new Vector3(c.X, 0, -c.Y), c => fog.ShowsCell(c.X, c.Y));
        EntityAdded Point(int id, Sadk.Engine.Registry.RegistryEntry type, MapPos cell) =>
            new(new EntityId(id), EntityKind.SpawnPoint, type, -1, cell, cell.SampleVertex, AddReason.Placed);
        spawns.Apply(Point(1, deer, new MapPos(5, 6)));
        spawns.Apply(Point(2, fish, new MapPos(5, 6)));
        spawns.Apply(new SpawnTriggered(new EntityId(1)));       // under the fog: nothing
        Assert.Empty(particles.Effects);
        fog.Blocks.Add((1, 1));
        spawns.Apply(new SpawnTriggered(new EntityId(1)));
        spawns.Apply(new SpawnTriggered(new EntityId(2)));       // a type without an effect
        var e = Assert.Single(particles.Effects);
        Assert.Equal(("AnimalSpawned", new Vector3(5, 0, -6), Basis.Identity, false), (e.Name, e.At.Origin, e.At.Basis, e.LetGo));
        spawns.Apply(new EntityRemoved(new EntityId(1), EntityKind.SpawnPoint, deer, -1, new MapPos(5, 6), default, RemoveReason.Removed));
        spawns.Apply(new SpawnTriggered(new EntityId(1)));
        Assert.Equal((1, 1), (particles.Effects.Count, spawns.Started));
    }

    [Fact]
    public void EveryShippedAnimalSpawnPointSparkles()
    {
        if (!MatchKit.Available) return;
        var types = MatchKit.Registry.EntriesById(BaseKinds.SpawnPointType).Select(e => (SpawnPointTypeDef)e.Definition).ToList();
        Assert.Equal(12, types.Count);
        Assert.All(types, t => Assert.Equal("AnimalSpawned", t.ParticleName));
    }
}
