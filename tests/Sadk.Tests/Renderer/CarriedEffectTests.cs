using System.Xml.Linq;
using Core.Game.Navy;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Particles;
using Core.Game.Sacrifices;
using Core.Game.Settlers.Kernels;
using Core.Game.Village.Kernels;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The effects figures and ships carry (docs/remake/renderer.md §16.1): the looks of the buffs (<see cref="BuffLooks"/>), a
/// soldier's effects frame by frame (<see cref="CharacterLayer.StepBuffs"/>, <c>CharacterSoldier::Update</c> S 006c7f80 and
/// <c>UpdateAttachedItem</c> S 006c7b50), a ship's (<see cref="ShipEffects"/>, <c>Ship::UpdateVisuals</c> S 006a5cc0).
/// </summary>
public sealed class CarriedEffectTests
{
    sealed class Handle(string effect, double? since) : IEffectHandle
    {
        public string Effect => effect;
        public double? Since => since;
        public bool Alive { get; set; } = true;
        public bool Emits { get; private set; } = true;
        public Transform3D At;

        public void SetEmitting(bool on, double now) => Emits = on;
        public void TurnTo(Transform3D at) => At = at;
    }

    sealed class FakeParticles : IParticles
    {
        public readonly List<Handle> Started = new(), Stopped = new();
        public IEnumerable<string> Running => Started.Except(Stopped).Select(h => h.Effect).Order(StringComparer.Ordinal);
        public Handle One(string effect) => Assert.Single(Started.Except(Stopped), h => h.Effect == effect);

        public IEffectHandle? Start(string effect, Node3D? owner, Vector3 position, double? startedAt = null) =>
            Start(effect, owner, new Transform3D(Basis.Identity, position), startedAt);

        public IEffectHandle? Start(string effect, Node3D? owner, Transform3D at, double? startedAt = null)
        {
            Assert.Null(owner);
            var h = new Handle(effect, startedAt) { At = at };
            Started.Add(h);
            return h;
        }

        public IEffectHandle? OneShot(string effect, Vector3 world) => Start(effect, null, world);
        public void Follow(IEffectHandle? e, Func<double, Vector3> where) { }
        public void Stop(IEffectHandle? e, bool immediate)
        {
            Assert.True(immediate);
            Stopped.Add((Handle)e!);
        }
        public IMovieHandle? Play(string? movie, Node3D? owner, Func<string?, Transform3D> place, double? startTime = null) => null;
        public void StopMovie(IMovieHandle? play) { }
    }

    // a figure whose bones the test places
    sealed class Bones : ICharacterPlaces
    {
        public readonly Dictionary<string, Transform3D> At = new();
        readonly List<string> names = new();

        public int BoneIndex(long id, string bone)
        {
            if (!At.ContainsKey(bone)) return -1;
            if (!names.Contains(bone)) names.Add(bone);
            return names.IndexOf(bone);
        }

        public bool TryAttachment(long id, int bone, out Transform3D world)
        {
            world = At[names[bone]];
            return true;
        }

        public int? LinkBone(long id) => null;
        public bool IsDrawn(long id) => true;
        public bool IsExplored(long id) => true;
        public Vector3? Position(long id) => null;
        public bool TryTop(long id, out Vector3 top) { top = default; return false; }
        public CharacterRecord? Get(long id) => null;
        public IEnumerable<CharacterRecord> Records => [];
    }

    static readonly BuffSet<ISettlerBuff> Settlers = BuffSet<ISettlerBuff>.Resolve(SimKit.Catalog(SimKit.CoreGame).Named, SettlerBuffNames.Registry, SettlerBuffNames.Base);
    static readonly BuffSet<IShipBuff> Ships = BuffSet<IShipBuff>.Resolve(SimKit.Catalog(SimKit.CoreGame).Named, ShipBuffNames.Registry, ShipBuffNames.Base);

    static Transform3D At(float x) => new(Basis.Identity, new Vector3(x, 0, 0));
    static CarriedBuffs Of(params int[] places) => new(places.Aggregate(0ul, (bits, p) => bits | 1ul << p));

    // ── the looks ──

    /// <summary>
    /// The base game's document says what the original's code does; a world without it draws the same and says so.
    /// </summary>
    [Fact]
    public void TheBaseGamesLooksAreTheOriginals()
    {
        var doc = XDocument.Load(Path.Combine(TestPaths.Repository, "src", "Base", "core.game", "assets", BuffLooks.Path));
        var looks = BuffLooks.Parse(doc);
        Assert.Empty(looks.Problems);
        Assert.Equal(BuffLooks.Original.ByBuff.OrderBy(k => k.Key), looks.ByBuff.OrderBy(k => k.Key));
        Assert.Equal((BuffLooks.Original.Wake, null), (looks.Wake, looks.Default));
        var missing = BuffLooks.Parse(null);
        Assert.Equal(looks.ByBuff.OrderBy(k => k.Key), missing.ByBuff.OrderBy(k => k.Key));
        Assert.Equal("ShipFX", missing.Wake);
        Assert.Single(missing.Problems);
        // S 006c7d90's bones, and the two that stand where the figure does
        var soldier = looks.For(Settlers);
        Assert.Equal(new[] { ("SoldierDamage", "Bip01 R Hand"), ("SoldierDefense", null), ("BlindSoldier", "Bip01 Head"), ("ArcherSpeed", (string?)null) },
            soldier.Select(l => (l!.Effect, l.Bone)));
        Assert.Equal(new[] { ("ShipSpeedUp", true), ("ShipSpeedDown", true) }, looks.For(Ships).Select(l => (l!.Effect, l.WhileMoving)));
    }

    [Fact]
    public void AModsDocumentReplacesALookAndLooksForItsOwnBuffs()
    {
        var looks = BuffLooks.Parse(XDocument.Parse("""
            <BuffLooks>
              <Look buff="settlers.buff.soldierDamage" effect="SoldierDamage" bone="Bip01 R Hand"/>
              <Look buff="settlers.buff.soldierDamage" effect="MyFlames" whileMoving="true"/>
              <Look buff="settlers.buff.soldierDefense" effect=""/>
              <Look buff="village.buff.territory" effect="MyBanner"/>
              <Look effect="Nobodys"/>
            </BuffLooks>
            """));
        Assert.Contains("without a buff", Assert.Single(looks.Problems));
        var reported = new List<string>();
        var soldier = looks.For(Settlers, reported.Add);
        Assert.Equal(new BuffLook(SettlerBuffNames.SoldierDamage) { Effect = "MyFlames", WhileMoving = true }, soldier[0]);
        // nothing shows: an empty effect on purpose, no look at all with a report
        Assert.Equal((null, null, null), (soldier[1], soldier[2], soldier[3]));
        Assert.Equal(2, reported.Count);
        Assert.Contains(reported, r => r.Contains(SettlerBuffNames.BlindSoldier, StringComparison.Ordinal));
        Assert.Equal("", looks.Wake);
        // a default takes the unnamed ones
        var all = BuffLooks.Parse(XDocument.Parse("""<BuffLooks><Default effect="Sparks" bone="Bip01 Head"/></BuffLooks>"""));
        Assert.All(all.For(Settlers, reported.Add), l => Assert.Equal(("Sparks", "Bip01 Head"), (l!.Effect, l.Bone)));
        Assert.Equal(2, reported.Count);
        // a building's buff: its look where it has one, else its own effect
        var buildings = BuildingBuffSet.Resolve(SimKit.Catalog(SimKit.CoreGame).Named);
        var effects = BuildingBuffs.EffectsOf(buildings, looks);
        var own = BuildingBuffs.EffectsOf(buildings);
        int territory = buildings.IndexOf(BuildingBuffNames.Territory);
        Assert.Equal("MyBanner", effects[territory]);
        Assert.All(Enumerable.Range(0, own.Length).Where(i => i != territory), i => Assert.Equal(own[i], effects[i]));
    }

    // ── a soldier ──

    [Fact]
    public void ASoldiersEffectsFollowItsBonesAndStopWhileItIsNotShown()
    {
        var particles = new FakeParticles();
        var hand = new Transform3D(new Basis(Vector3.Up, 1f), new Vector3(1, 2, 3));
        var bones = new Bones { At = { ["Bip01 R Hand"] = hand, ["Bip01 Head"] = At(9) } };
        var looks = BuffLooks.Original.For(Settlers);
        var fx = new CarriedEffect[looks.Length];
        void Frame(CarriedBuffs buffs, bool shown, float x, bool moving = false) =>
            CharacterLayer.StepBuffs(particles, bones, 7, fx, buffs, looks, shown, moving, At(x), 0);

        // nothing for a soldier inside, aboard or out of view
        Frame(Of(0, 1), shown: false, 0);
        Assert.Empty(particles.Started);
        // the hand's matrix for the one, the figure's place for the other; standing or walking alike
        Frame(Of(0, 1), shown: true, 5);
        Assert.Equal(new[] { "SoldierDamage", "SoldierDefense" }, particles.Running);
        Assert.Equal((hand, At(5)), (particles.One("SoldierDamage").At, particles.One("SoldierDefense").At));
        // they follow, and one more starts
        bones.At["Bip01 R Hand"] = At(1);
        Frame(Of(0, 1, 2), shown: true, 6, moving: true);
        Assert.Equal((At(1), At(6), At(9)), (particles.One("SoldierDamage").At, particles.One("SoldierDefense").At, particles.One("BlindSoldier").At));
        Assert.Equal(3, particles.Started.Count);
        Assert.All(particles.Started, h => Assert.True(h.Emits));
        // one ends, the others run on
        Frame(Of(0, 2), shown: true, 6);
        Assert.Equal(new[] { "BlindSoldier", "SoldierDamage" }, particles.Running);
        // hidden: all stop, and seen again they start anew
        Frame(Of(0, 2), shown: false, 6);
        Assert.Empty(particles.Running);
        Frame(Of(0, 2), shown: true, 6);
        Assert.Equal(new[] { "BlindSoldier", "SoldierDamage" }, particles.Running);
        Assert.Equal(5, particles.Started.Count);
    }

    [Fact]
    public void AFigureWithoutTheBoneCarriesTheEffectAtItsOwnPlace()
    {
        var particles = new FakeParticles();
        var looks = BuffLooks.Original.For(Settlers);
        var fx = new CarriedEffect[looks.Length];
        // the figure's lack is told as the effect starts, not with every frame, and not of a look that asks for no bone
        var lacking = new List<(long, string?)>();
        for (int frame = 0; frame < 3; frame++)
            CharacterLayer.StepBuffs(particles, new Bones(), 7, fx, Of(0, 1), looks, true, false, At(4), frame, (id, look) => lacking.Add((id, look.Bone)));
        Assert.Equal(At(4), particles.One("SoldierDamage").At);
        Assert.Equal((7L, "Bip01 R Hand"), Assert.Single(lacking));
    }

    // ── a ship ──

    [Fact]
    public void AShipsWakeEmitsUnderWayAndStartsAnewWhenTheShipIsSeenAgain()
    {
        var particles = new FakeParticles();
        ShipPlace? place = new ShipPlace(At(1), true);
        bool explored = true;
        var ships = new ShipEffects(_ => place, _ => explored) { Particles = particles, Wake = "ShipFX", Looks = BuffLooks.Original.For(Ships) };
        // a ship at rest has none
        ships.Update(1, moving: false, default, new MapPos(3, 3));
        ships.Frame(0);
        Assert.Empty(particles.Started);
        ships.Update(1, moving: true, default, new MapPos(3, 3));
        ships.Frame(1);
        var wake = particles.One("ShipFX");
        Assert.Equal((At(1), true), (wake.At, wake.Emits));
        // it follows, and rests with the ship without moving
        place = new ShipPlace(At(2), true);
        ships.Frame(2);
        Assert.Equal(At(2), wake.At);
        ships.Update(1, moving: false, default, new MapPos(3, 3));
        place = new ShipPlace(At(3), true);
        ships.Frame(3);
        Assert.Equal((At(2), false), (wake.At, wake.Emits));
        ships.Update(1, moving: true, default, new MapPos(3, 3));
        ships.Frame(4);
        Assert.Equal((At(3), true), (wake.At, wake.Emits));
        Assert.Single(particles.Started);
        // out of view, and on unexplored ground, it is let go
        place = new ShipPlace(At(4), false);
        ships.Frame(5);
        Assert.Empty(particles.Running);
        place = new ShipPlace(At(4), true);
        ships.Frame(6);
        Assert.Equal(2, particles.Started.Count);
        explored = false;
        ships.Frame(7);
        ships.Frame(8);
        Assert.Empty(particles.Running);
        Assert.Equal(2, particles.Started.Count);
        // the ship goes
        explored = true;
        ships.Frame(9);
        Assert.Equal(new[] { "ShipFX" }, particles.Running);
        ships.Remove(1);
        Assert.Empty(particles.Running);
    }

    [Fact]
    public void AShipsSpeedEffectsShowUnderWayAndFollowItOutOfView()
    {
        var particles = new FakeParticles();
        ShipPlace? place = new ShipPlace(At(1), true);
        bool explored = true;
        var ships = new ShipEffects(_ => place, _ => explored) { Particles = particles, Looks = BuffLooks.Original.For(Ships) };
        // a ship made faster at rest: the original's emitter stays off until it sails
        ships.Update(1, moving: false, Of(0), new MapPos(3, 3));
        ships.Frame(0);
        Assert.Empty(particles.Started);
        ships.Update(1, moving: true, Of(0), new MapPos(3, 3));
        ships.Frame(1);
        var up = particles.One("ShipSpeedUp");
        // [original-bug] S 006a5cc0: out of view the original's stays where it was, emitting; here it follows
        place = new ShipPlace(At(5), false);
        ships.Frame(2);
        Assert.Equal((At(5), true), (up.At, up.Emits));
        explored = false;
        ships.Frame(3);
        Assert.False(up.Emits);
        explored = true;
        // the other speed out of view starts when the ship is seen
        ships.Update(1, moving: true, Of(1), new MapPos(3, 3));
        ships.Frame(4);
        Assert.Empty(particles.Running);
        place = new ShipPlace(At(6), true);
        ships.Frame(5);
        Assert.Equal(At(6), particles.One("ShipSpeedDown").At);
        ships.Clear();
        Assert.Empty(particles.Running);
    }

    // the hulls the feed draws
    sealed class Hulls : ICharacterTarget
    {
        public bool Add(long id, CharacterSpec spec, int tick, CharacterPose pose) => true;
        public bool Sample(long id, int tick, CharacterPose pose) => true;
        public bool Play(long id, ClipRequest clip) => true;
        public bool SetInstanceValue(long id, float value) => true;
        public bool SetInstanceTime(long id, double? tick, double offset) => true;
        public bool Remove(long id) => true;
    }

    /// <summary>
    /// The ship feed hands the effects what the records say of a ship: under way from its motion samples, its cell, its buffs
    /// from its render inputs, and that it went.
    /// </summary>
    [Fact]
    public void TheShipFeedTellsTheEffectsTheShipsState()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        var particles = new FakeParticles();
        var asked = MapPos.None;
        var effects = new ShipEffects(_ => new ShipPlace(At(1), true), cell => { asked = cell; return true; })
        {
            Particles = particles, Wake = "ShipFX", Looks = BuffLooks.Original.For(Ships),
        };
        var feed = new ShipFeed(new Hulls(), p => new Vector3(p.X, 0, p.Y), -12.5f) { Effects = effects };
        feed.Apply(new TickRecord(-1, false, world.TakeEvents().ToArray(), null, -1));
        void Step()
        {
            var motion = new List<MotionSample>();
            world.BeginTick();
            world.UpdateSystems();
            world.CollectMotion(motion);
            feed.Apply(new TickRecord(world.Tick, false, world.TakeEvents().ToArray(), null, world.Tick, motion.ToArray()));
            effects.Frame(world.Tick * 0.1);
        }
        Step();
        var navy = world.System<NavySystem>();
        world.System<Core.Game.Map.MapSystem>().AddTerritorySource(navy.HarbourById(new EntityId(175051))!.Cell, 4, 0, true);
        var ship = navy.CreateShip(0, navy.HarbourById(new EntityId(155019))!.Exits[0].Cell);
        for (int i = 0; i < 2000 && !particles.Running.Any(); i++) Step();
        Assert.Equal(new[] { "ShipFX" }, particles.Running);
        Assert.True(particles.One("ShipFX").Emits);
        Assert.Equal(ship.Movement.Cell, asked);
        feed.Apply(new TickRecord(world.Tick, true,
            new SimEvent[] { new ShipRenderInputsChanged(ship.Id, NavySystem.RenderInputsOf(ship) with { Buffs = Of(1) }) }, null, world.Tick));
        effects.Frame(world.Tick * 0.1);
        Assert.Equal(new[] { "ShipFX", "ShipSpeedDown" }, particles.Running);
        navy.EraseShip(ship.Id);
        Step();
        Assert.Empty(particles.Running);
    }
}
