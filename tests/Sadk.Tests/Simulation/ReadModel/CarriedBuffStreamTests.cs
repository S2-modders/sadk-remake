using Core.Game;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Sacrifices;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The buffs a figure or a ship shows (<see cref="SettlerRenderInputs.Buffs"/>, <see cref="ShipRenderInputs.Buffs"/>;
/// <c>CharacterSoldier::Update</c> S 006c7f80, <c>Ship::Update</c> S 006a54c0): the original's sacrifices on player 0's
/// soldiers and ship, each on and off again record by record, with the marks checked in every tick
/// (<see cref="World.CheckRenderInputMarks"/>).
/// </summary>
public sealed class CarriedBuffStreamTests(ITestOutputHelper output)
{
    const int Damage = 0, Defense = 1, Blind = 2, Speed = 3, Up = 0, Down = 1;

    // the newest buffs of the records, and how often each changed
    sealed class BuffProbe : IStreamProbe
    {
        public readonly Dictionary<long, CarriedBuffs> Settlers = new(), Ships = new();
        public int SettlerChanges, ShipChanges;

        public void Apply(TickRecord record)
        {
            foreach (var e in record.Events.Span)
                switch (e)
                {
                    case SettlerRenderInputsChanged s:
                        if (Settlers.GetValueOrDefault(s.Settler.Value) != s.Inputs.Buffs) SettlerChanges++;
                        Settlers[s.Settler.Value] = s.Inputs.Buffs;
                        break;
                    case ShipRenderInputsChanged s:
                        if (Ships.GetValueOrDefault(s.Ship.Value) != s.Inputs.Buffs) ShipChanges++;
                        Ships[s.Ship.Value] = s.Inputs.Buffs;
                        break;
                }
        }

        public void Compare(IWorldView world, TickRecord last) { }
    }

    sealed class Match
    {
        public required World World;
        public required SettlerStreamTests.Run Run;
        public required BuffProbe Probe;
        public required Soldier Sword, Bow, Enemy;
        public required Ship Ship;
        public required Dictionary<string, Building> Flames;

        // the buffs of the records, compared with the simulation's answer
        public (CarriedBuffs Sword, CarriedBuffs Bow, CarriedBuffs Enemy, CarriedBuffs Ship) Now
        {
            get
            {
                var settlers = World.System<SettlerSystem>();
                var navy = World.System<NavySystem>();
                foreach (var s in new[] { Sword, Bow, Enemy })
                    Assert.Equal(settlers.BuffsOf(s), Probe.Settlers.GetValueOrDefault(s.Id.Value));
                Assert.Equal(navy.BuffsOf(Ship), Probe.Ships.GetValueOrDefault(Ship.Id.Value));
                return (settlers.BuffsOf(Sword), settlers.BuffsOf(Bow), settlers.BuffsOf(Enemy), navy.BuffsOf(Ship));
            }
        }

        public void Steps(int n)
        {
            for (int i = 0; i < n; i++) Run.Step();
        }

        // a player's command, which the next step runs
        public void Do(IGameCommand command, int player) => Assert.True(Run.Transport.Submit(player, command).Queued);

        // aimed at a player, or started by the flame itself in the next tick
        public void Start(string key, int owner, int target = -1)
        {
            var entry = World.Registry!.Get(BaseKinds.Sacrifice, key);
            var flame = Flames[key];
            if (target >= 0) Do(new StartOrderedSacrifice(flame.Id.Value, target), owner);
            else flame.InputStock.AddEntry(((SacrificeDef)entry.Definition).Costs[0].Good!.Entry!, ((SacrificeDef)entry.Definition).Costs[0].Amount);
            Steps(3);
        }
    }

    static readonly (string Key, int Owner)[] Sacrifices =
    [
        ("sacrifice_strongerSoldierScots", 0), ("sacrifice_soldierArmorBav", 0), ("sacrifice_archerAttackSpeedEgypt", 0),
        ("sacrifice_shipSpeedUp", 0), ("sacrifice_archerHitChance", 1), ("sacrifice_shipSpeedDown", 1),
    ];

    Match? Open()
    {
        if (!MatchKit.Available) return null;
        var loaded = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var registry = world.Registry!;
        var settlers = world.System<SettlerSystem>();
        var village = world.System<VillageSystem>();
        Soldier Add(int player, string good) =>
            (Soldier)settlers.CreateSettler(player, village.Buildings.First(b => b.Owner == player).Entrance, registry.Get(BaseKinds.Good, good), false)!;
        // before the first tick: a flame for each sacrifice, ordered, its cost delivered but the first good (which starts it)
        var flames = new Dictionary<string, Building>();
        foreach (var (key, owner) in Sacrifices)
        {
            var entry = registry.Get(BaseKinds.Sacrifice, key);
            var def = (SacrificeDef)entry.Definition;
            var flame = flames[key] = SacrificeTests.PlaceFlame(world, owner);
            world.System<SacrificeSystem>().PlayerData(owner).Research.Researched[entry.OriginalId!.Value] = 0;
            Assert.True(world.Execute(new OrderSacrifice(flame.Id.Value, entry.OriginalId!.Value), owner).Accepted, key);
            flame.Requests.ClearAll();
            foreach (var cost in def.Costs.Skip(def.Target == SacrificeTarget.Owner ? 1 : 0)) flame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        }
        var probe = new BuffProbe();
        var navy = world.System<NavySystem>();
        var match = new Match
        {
            World = world, Probe = probe, Flames = flames,
            Sword = Add(0, "good_soldierSword0"), Bow = Add(0, "good_bowSoldierCrossBow0"), Enemy = Add(1, "good_bowSoldierCrossBow0"),
            Ship = navy.CreateShip(0, navy.Harbours.First(h => h.Exits.Count > 0).Exits[0].Cell),
            Run = new SettlerStreamTests.Run(world, output, [probe, new WorldStreamTests.ShipsProbe()]),
        };
        match.Steps(2);
        Assert.Equal(default, match.Now);
        return match;
    }

    static CarriedBuffs Of(params int[] places) => new(places.Aggregate(0ul, (bits, p) => bits | 1ul << p));

    [Fact]
    public void ASoldiersBuffsFollowTheSacrificesOfItsOwnerAndOfAnEnemy()
    {
        if (Open() is not { } m) return;
        // the sword's 9 points at 140 %: 13; the bow's 10: 14
        m.Start("sacrifice_strongerSoldierScots", 0);
        Assert.Equal((Of(Damage), Of(Damage)), (m.Now.Sword, m.Now.Bow));
        // the sword's armour 4 at 120 %: 5; the bow has none, and 120 % of none is none
        m.Start("sacrifice_soldierArmorBav", 0);
        Assert.Equal((Of(Damage, Defense), Of(Damage)), (m.Now.Sword, m.Now.Bow));
        // the bow's attack time 27 at 80 %: 21; the sword has no reach
        m.Start("sacrifice_archerAttackSpeedEgypt", 0);
        Assert.Equal((Of(Damage, Defense), Of(Damage, Speed)), (m.Now.Sword, m.Now.Bow));
        // player 1's, aimed at player 0: half of the shots miss; player 1's own soldier has nothing of all that
        m.Start("sacrifice_archerHitChance", 1, target: 0);
        Assert.Equal((Of(Damage, Defense), Of(Damage, Blind, Speed), default), (m.Now.Sword, m.Now.Bow, m.Now.Enemy));
        // three can be aborted
        foreach (var (key, owner) in new[] { ("sacrifice_soldierArmorBav", 0), ("sacrifice_archerAttackSpeedEgypt", 0), ("sacrifice_archerHitChance", 1) })
            m.Do(new AbortSacrifice(m.Flames[key].Id.Value), owner);
        m.Steps(3);
        Assert.Equal((Of(Damage), Of(Damage)), (m.Now.Sword, m.Now.Bow));
        output.WriteLine($"{m.Probe.SettlerChanges} buff changes of settlers");
    }

    [Fact]
    public void AShipsBuffsFollowTheSpeedsOfItsOwnerAndOfAnEnemy()
    {
        if (Open() is not { } m) return;
        // player 1's, aimed at player 0: half the speed
        m.Start("sacrifice_shipSpeedDown", 1, target: 0);
        Assert.Equal(Of(Down), m.Now.Ship);
        // player 0's own doubles it: as fast as ever, neither effect
        m.Start("sacrifice_shipSpeedUp", 0);
        Assert.Equal(default, m.Now.Ship);
        Assert.Equal(1f, m.World.System<SacrificeSystem>().ShipSpeedFactor(0));
        // the enemy's ends first
        int ends = ((SacrificeDef)m.World.Registry!.Get(BaseKinds.Sacrifice, "sacrifice_shipSpeedDown").Definition).Duration;
        for (int i = 0; i <= ends && m.Now.Ship == default; i++) m.Run.Step();
        Assert.Equal(Of(Up), m.Now.Ship);
        Assert.Equal(3, m.Probe.ShipChanges);
    }

    // the answers of core.game's view with a player's factors as the test sets them
    sealed class Factors : ISacrificesView
    {
        public readonly Dictionary<int, float> Set = new();
        public int ModifiersVersion => 0;
        public IReadOnlyList<RunningSacrificeInfo> RunningOf(int player) => [];
        public IReadOnlyList<RunningSacrificeInfo> IncomingOf(int player) => [];
        public IReadOnlyList<(RegistryEntry Definition, float Progress)> CooldownsOf(int player) => [];
        public (RegistryEntry Definition, EntityId Building, float Progress)? ResearchOf(int player) => null;
        public IReadOnlyList<RegistryEntry> Offers(int player) => [];
        public bool IsResearched(int player, RegistryEntry definition) => false;
        public (int State, RegistryEntry? Definition, float Delivered)? BuildingState(EntityId building) => null;
        public int CheckCanOrder(EntityId building, RegistryEntry definition) => 0;
        public int CheckCanStart(EntityId building) => 0;
        public int AbortOrCancelBlockReason(EntityId building) => 0;
        public int ResearchState(EntityId building, RegistryEntry definition) => 0;
        public float Effective(int player, int type) => Set.GetValueOrDefault(type, 1f);
        public int Flag(int player, int type) => 0;
        public bool Paused => false;
        public IReadOnlyList<EntityId> SacrificeBuildings => [];
        public RunningSacrificeInfo? ActiveAt(EntityId building) => null;
    }

    /// <summary>
    /// The original's integers: a hit threshold of a point or more (<c>AdjustRangedHitChance</c> S 006633d0:
    /// <c>100 − trunc(factor × 100)</c>), an attack time that is another whole number (<c>GetAttackTime</c> S 006633b0).
    /// </summary>
    [Theory]
    [InlineData(1f, false, false)]
    [InlineData(0.999f, true, true)]                                // trunc(99.9) = 99; 27 × 0.999 = 26.97: 26
    [InlineData(1.005f, false, false)]                              // 27.1: 27
    [InlineData(1.03f, false, false)]                               // 27.8: 27
    [InlineData(1.04f, false, true)]                                // 28.1: 28
    [InlineData(0.5f, true, true)]
    [InlineData(2f, false, true)]
    public void AnArchersBuffsTestWholeNumbers(float factor, bool blind, bool speed)
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var settlers = world.System<SettlerSystem>();
        var kinds = world.System<SacrificeSystem>().ModifierKinds;
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var bow = settlers.CreateSettler(0, castle.Entrance, world.Registry!.Get(BaseKinds.Good, "good_bowSoldierCrossBow0"), false)!;
        var sword = settlers.CreateSettler(0, castle.Entrance, world.Registry!.Get(BaseKinds.Good, "good_soldierSword0"), false)!;
        Assert.Equal(27, ((Soldier)bow).SoldierGood!.AttackTime);
        var view = new Factors { Set = { [kinds.ArcherHitChance.Index] = factor, [kinds.ArcherAttackSpeed.Index] = factor } };
        var modifiers = new OwnerModifiers(kinds, view, 0);
        var buffs = settlers.BuffKinds;
        Assert.Equal((blind, speed), (buffs[Blind].Holds(bow, modifiers), buffs[Speed].Holds(bow, modifiers)));
        Assert.Equal((false, false), (buffs[Blind].Holds(sword, modifiers), buffs[Speed].Holds(sword, modifiers)));
    }

    // a mod's buffs: one of its own, one under a number of the base game's
    [SlotImplementation(Name)]
    public sealed class Crowned : ISettlerBuff
    {
        public const string Name = "test.crowned";
        public int Id => 100;
        public bool Holds(Settler settler, in OwnerModifiers modifiers) => settler is Soldier && modifiers.Owner == 0;
    }

    [SlotImplementation("test.taken")]
    public sealed class Taken : ISettlerBuff
    {
        public int Id => 3;
        public bool Holds(Settler settler, in OwnerModifiers modifiers) => false;
    }

    [SlotImplementation("test.between")]
    public sealed class Between : IShipBuff
    {
        public int Id => -1;
        public bool Holds(Ship ship, in OwnerModifiers modifiers) => false;
    }

    [Fact]
    public void AModsBuffHasTheNextPlaceAndASecondBuffOfANumberIsRefused()
    {
        static BuffSet<ISettlerBuff> Resolve(params Type[] mod) => BuffSet<ISettlerBuff>.Resolve(
            SimKit.Catalog(SimKit.CoreGame, SimulationSource.Of("test", mod)).Named, SettlerBuffNames.Registry, SettlerBuffNames.Base);
        var buffs = Resolve(typeof(Crowned));
        Assert.Equal((5, 4, Crowned.Name), (buffs.Count, buffs.IndexOf(Crowned.Name), buffs.NameAt(4)));
        Assert.Equal(SettlerBuffNames.Base, Enumerable.Range(0, 4).Select(buffs.NameAt));
        Assert.Equal(-1, buffs.IndexOf("test.taken"));
        Assert.Contains("share the id 3", Assert.Throws<InvalidOperationException>(void () => Resolve(typeof(Taken))).Message);
        // a number below the base game's moves their places
        var named = SimKit.Catalog(SimKit.CoreGame, SimulationSource.Of("test", typeof(Between))).Named;
        Assert.Contains(ShipBuffNames.SpeedUp, Assert.Throws<InvalidOperationException>(
            void () => BuffSet<IShipBuff>.Resolve(named, ShipBuffNames.Registry, ShipBuffNames.Base)).Message);
    }

    [Fact]
    public void AModsBuffTravelsWithTheRecords()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded), MatchKit.Catalog(SimulationSource.Of("test", typeof(Crowned))));
        for (int player = 0; player < 2; player++)
            world.System<SettlerSystem>().CreateSettler(player, world.System<VillageSystem>().Buildings.First(b => b.Owner == player).Entrance,
                world.Registry!.Get(BaseKinds.Good, "good_soldierSword0"), false);
        var probe = new BuffProbe();
        var run = new SettlerStreamTests.Run(world, output, [probe]);
        for (int i = 0; i < 3; i++) run.Step();
        var soldiers = world.System<SettlerSystem>().Of(SettlerType.Soldier);
        Assert.NotEmpty(soldiers);
        Assert.All(soldiers, s => Assert.Equal(s.Player == 0 ? Of(4) : default, probe.Settlers.GetValueOrDefault(s.Id.Value)));
    }
}
