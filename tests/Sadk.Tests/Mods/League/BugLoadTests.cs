using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Core.Game.Settlers;
using Godot;
using League;
using League.Client;
using League.Client.Figures;
using League.Client.Fx;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;
using static Sadk.Tests.Mods.League.HeroKit;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// A loaded match on the screen: what the events told before the save, which none of them tells again, comes from one question asked
/// before the first tick (<see cref="LaneStandingQuery"/>).
/// </summary>
public sealed class BugLoadTests
{
    // the match saved and loaded, with what the load announces: what the loaded match's first record holds
    static (HeroMatch Match, SimEvent[] Announced) Loaded(HeroMatch m)
    {
        var save = SaveGame.Parse(m.World.Save(m.World.CurrentClock), m.World.Registry!);
        foreach (var section in Map.Map.Sections) save.Map.Sections.Put(section);
        var world = World.Load(m.World.Catalog, m.World.Registry!, save);
        var announced = world.TakeEvents().ToArray();
        return (new HeroMatch(world), announced);
    }

    static LaneStanding Standing(HeroMatch m) => new LaneStandingQuery().Answer(m.World);

    static void Wear(HeroMatch m, int player, params string[] items)
    {
        foreach (string key in items)
        {
            var item = HeroKit.Registry.Get<LeagueItemDef>(key);
            var p = m.Heroes.PlayerOf(player)!;
            p.Coin += 10000;
            HeroMatch.Put(m.Heroes.HeroOf(player)!, Shops[player]);
            foreach (string good in new[] { item.First, item.Second }) m.Do(player, new Buy(good));
            m.Do(player, new Buy(key));
        }
    }

    /// <summary>
    /// A loaded match answers what the running one does: the units with their life, both sides with champ, level, items, cooldown and
    /// ward, a rally, a slow, a root, a taunt and a blessing with their ends, and an ability on its way.
    /// </summary>
    [Fact]
    public void ALoadedMatchAnswersWhatTheRunningOneShows()
    {
        if (!Available) return;
        var m = Match();
        var hero = m.Hero(0, "league.olympus", Field);
        var foe = m.Hero(1, "league.theofanos", new(Field.X + 6, Field.Y));
        Wear(m, 0, "league.topHat", "league.orb");
        HeroMatch.Put(hero, Field);
        m.Heroes.Learn(m.Heroes.PlayerOf(0)!, hero, 120);
        var friend = m.Dummy(0, new(Field.X - 2, Field.Y));
        m.Do(0, new PlaceWard(Field.X + 1, Field.Y));
        m.Tick();
        m.Heroes.Lend(friend, "league.ability.rally", armour: 40, speed: 40, 60);
        m.Heroes.Lend(foe, "league.ability.blessing", new Lent(TowerProof: true), 70);
        m.Heroes.Root(foe, "league.ability.run", 25);
        m.Heroes.TurnOn(friend, foe, "league.ability.battle", 40);
        foe.Hurt(50, hero.Id, 0);
        m.Do(0, new UseAbility(Field.X + 5, Field.Y));
        var before = Standing(m);
        var after = Standing(Loaded(m).Match);

        Assert.Equal(before.Tick, after.Tick);
        Assert.Equal(before.Units, after.Units);
        Assert.Contains(after.Units, u => u.Id == foe.Id && u.Hero && u.Life < u.MaxLife);
        Assert.Equal(before.Effects.OrderBy(e => (e.Unit.Value, e.Source)), after.Effects.OrderBy(e => (e.Unit.Value, e.Source)));
        int now = m.World.Tick;
        Assert.Equal([new(friend.Id, "league.ability.rally", now + 60), new(foe.Id, "league.ability.blessing", now + 70),
            new(friend.Id, "league.ability.battle", now + 40), new(foe.Id, "", now + 25)], after.Effects);
        Assert.Equal(before.Abilities, after.Abilities);
        var bolt = Assert.Single(after.Abilities);
        Assert.Equal((hero.Id, "league.ability.thunderbolt", new MapPos(Field.X + 5, Field.Y), now + HeroKit.Registry.Get<LeagueAbilityDef>("league.ability.thunderbolt").Ticks),
            (bolt.Hero, bolt.Ability, bolt.Cell, bolt.UntilTick));
        for (int p = 0; p < 2; p++)
        {
            var (a, b) = (before.Sides[p]!, after.Sides[p]!);
            Assert.Equal((a.Champ, a.Hero, a.Cell, a.Life, a.MaxLife, a.Coin, a.AbilityReadyAtTick, a.Cooldown, a.Stats, a.Ward, a.WardCell, a.Level, a.Experience),
                (b.Champ, b.Hero, b.Cell, b.Life, b.MaxLife, b.Coin, b.AbilityReadyAtTick, b.Cooldown, b.Stats, b.Ward, b.WardCell, b.Level, b.Experience));
            Assert.Equal(a.Bag, b.Bag);
            Assert.Equal(a.Worn, b.Worn);
        }

        // what the screen keeps of it
        var s = new ScreenState();
        s.Take(after);
        Assert.Equal((after.Units.Single(u => u.Id == foe.Id).Life, now + 70), (s.Unit(foe.Id)!.Life, s.Unit(foe.Id)!.AffectedUntil));
        Assert.Equal(["league.olympus", "league.theofanos"], s.Champs);
        Assert.Equal(2, s.Levels[0]);
        Assert.Equal(["league.topHat", "", "league.orb", ""], s.Worn[0]);
    }

    /// <summary>
    /// A new match has nothing of it, and its heroes come with their events as before.
    /// </summary>
    [Fact]
    public void ANewMatchStandsWithNothing()
    {
        if (!Available) return;
        var s = Standing(Match());
        Assert.All(s.Sides, side => Assert.Equal("", side!.Champ));
        Assert.Empty(s.Units);
        Assert.Empty(s.Effects);
        Assert.Empty(s.Abilities);
        Assert.True(s.Lane.HasLane);
    }

    /// <summary>
    /// The loaded match's first record dresses each hero in its champ's look, which it saved.
    /// </summary>
    [Fact]
    public void ALoadedHeroHoldsItsChampsWeapon()
    {
        if (!Available) return;
        foreach (var (champ, look) in new[] { ("league.olympus", "league.figure.olympus"), ("league.garibald", "league.figure.garibald"), ("league.miner", "league.figure.miner") })
        {
            var m = Match();
            var hero = m.Hero(0, champ, Field);
            var (_, announced) = Loaded(m);
            Assert.Single(announced.OfType<EntityAdded>(), e => e.Id == hero.Id);
            Assert.Equal(look, Assert.Single(announced.OfType<SettlerLookChanged>(), e => e.Settler == hero.Id).Look!.Key);
        }
    }

    /// <summary>
    /// A match saved while a hero falls announces it again, though it is dead: it is nobody on the screen, and is drawn as its champ.
    /// </summary>
    [Fact]
    public void ADyingHeroIsNotAliveAgainAfterALoad()
    {
        if (!Available) return;
        var m = Match();
        var hero = m.Hero(0, "league.olympus", Field);
        hero.Hurt(100000, EntityId.None, 1);
        m.Tick();
        var (loaded, announced) = Loaded(m);
        Assert.Contains(announced, e => e is EntityAdded a && a.Id == hero.Id);
        var s = new ScreenState();
        s.Take(Standing(loaded));
        foreach (var e in announced) s.Apply(e);
        Assert.Null(s.Unit(hero.Id));
        Assert.True(s.ReturnsAt[0] > loaded.World.Tick);
        Assert.Equal("league.figure.olympus", Assert.Single(announced.OfType<SettlerLookChanged>(), e => e.Settler == hero.Id).Look!.Key);
    }

    /// <summary>
    /// A unit that was on its way when the match was saved goes on in the loaded one as it was drawn: on its leg, its face to where it
    /// goes, from the first tick.
    /// </summary>
    [Fact]
    public void ALoadedUnitFacesTheWayItWalks()
    {
        if (!Available) return;
        var m = Match();
        var hero = m.Hero(0, "league.garibald", Field);
        m.Do(0, new MoveHero(Field.X - 18, Field.Y - 7));
        m.Tick(15);
        var leg = hero.Leg!.Value;
        var (loaded, announced) = Loaded(m);
        var layer = new CharacterLayer();
        layer.Hold();
        layer.Clock = () => new CharacterClock(loaded.World.Tick, 1f, 0.1);
        var geometry = new MapGeometry(Map.Map, (1.5f, 0.001f, 1.2990375f));
        var feed = new SettlerFeed(layer, geometry);
        var motion = new LaneMotion(() => layer, () => layer, geometry, new BlowTimes(HeroKit.Registry, SettlerLooks.None).Of);
        motion.Know(Standing(loaded).Units);
        void Draw(TickRecord record)
        {
            feed.Apply(record);
            motion.Apply(record);
        }
        float along = CharacterPose.HeadingTowards(geometry.Vertex(leg.From.X, leg.From.Y), geometry.Vertex(leg.To.X, leg.To.Y));
        var samples = new List<MotionSample>();
        Draw(new TickRecord(loaded.World.Tick, true, announced, null, 0));
        for (int t = 0; t < 3; t++)
        {
            loaded.Forget();
            loaded.Tick();
            samples.Clear();
            loaded.World.System<SettlerSystem>().CollectMotion(samples);
            Draw(new TickRecord(loaded.World.Tick, false, loaded.Events.ToArray(), null, 0, samples.ToArray()));
            Assert.Equal(0f, Mathf.AngleDifference(along, layer.Get(hero.Id.Value)!.Current.Heading), 0.02f);
        }
    }

    /// <summary>
    /// The announcer goes on in a loaded match: the first blood has flown, the killer's spree counts on, and a hero that was dead when
    /// the match was saved is cheered when it is back.
    /// </summary>
    [Fact]
    public void TheAnnouncerGoesOnInALoadedMatch()
    {
        if (!Available) return;
        var m = Match();
        var hero = m.Hero(0, "league.garibald", Field);
        for (int kills = 0; kills < 2; kills++)
        {
            var foe = kills == 0 ? m.Hero(1, "league.moppet", new(Field.X + 5, Field.Y)) : m.Heroes.HeroOf(1)!;
            foe.Hurt(100000, hero.Id, 0);
            m.Tick();
            m.Until(() => m.Heroes.HeroOf(1) is not null, 400);
        }
        hero.Hurt(100000, EntityId.None, 1);
        m.Tick();
        Assert.Equal((1, 0), (m.Heroes.PlayerOf(0)!.Deaths, m.Heroes.PlayerOf(0)!.Spree));
        Assert.Equal((2, 0), (m.Heroes.PlayerOf(1)!.Deaths, m.Heroes.PlayerOf(1)!.Spree));
        var said = new List<string>();
        var (loaded, _) = Loaded(m);
        var announcer = new Announcer(0, 0, said.Add);
        announcer.Know(Standing(loaded));
        loaded.Until(() => loaded.Heroes.HeroOf(0) is not null, 400);
        foreach (var e in loaded.Events) announcer.Hear(e, loaded.World.Tick);
        Assert.Equal([Announcer.Returned], said);

        // three more, over another save in the middle: the third of them makes the spree
        var player = loaded.Heroes.PlayerOf(0)!;
        for (int kills = 0; kills < 2; kills++)
        {
            loaded.Until(() => loaded.Heroes.HeroOf(1) is not null, 400);
            loaded.Heroes.HeroOf(1)!.Hurt(100000, player.Hero, 0);
            loaded.Tick();
        }
        Assert.Equal(2, player.Spree);
        loaded.Until(() => loaded.Heroes.HeroOf(1) is not null, 400);
        var (again, _) = Loaded(loaded);
        said.Clear();
        announcer = new Announcer(0, 0, said.Add);
        announcer.Know(Standing(again));
        again.Forget();
        again.Heroes.HeroOf(1)!.Hurt(100000, again.Heroes.PlayerOf(0)!.Hero, 0);
        again.Tick();
        foreach (var e in again.Events) announcer.Hear(e, again.World.Tick);
        Assert.Equal([Announcer.KillingSpree], said);
    }

    /// <summary>
    /// The sounds and effects go on in a loaded match: a building at the end of its life burns from the start, a recall is heard until it
    /// ends, a strike on its way lands, a dead hero's return is seen, and a good bought is no item because items are worn already.
    /// </summary>
    [Fact]
    public void TheEffectsGoOnInALoadedMatch()
    {
        if (!Available) return;
        var m = Match();
        var hero = m.Hero(0, "league.olympus", Field);
        var foe = m.Hero(1, "league.moppet", new(Field.X + 6, Field.Y));
        Wear(m, 0, "league.topHat");
        foe.Hurt(100000, EntityId.None, 0);
        var lane = m.World.System<LaneSystem>();
        var tower = lane.Tower(1)!.Id;
        lane.HurtBuilding(tower, lane.LifeOf(tower).MaxLife * 70 / 100, hero.Id, 0);
        m.Tick(2);
        HeroMatch.Put(hero, Field);
        m.Do(0, new UseAbility(Field.X + 4, Field.Y));
        m.Do(0, new RecallHero());
        m.Tick();
        var (loaded, _) = Loaded(m);
        var heard = new List<string>();
        var fires = new List<(EntityId, bool)>();
        var moments = new FxMoments(0, _ => 0, x => heard.Add(x.Name)) { Burns = (b, on) => fires.Add((b, on)) };
        moments.Know(Standing(loaded));
        Assert.Equal([(tower, true)], fires);
        Assert.Equal([FxMoments.Recall], heard);
        Assert.Equal(hero.Id, Assert.Single(moments.Recalls).Key);

        loaded.Forget();
        for (int t = 0; t < 400 && loaded.Heroes.HeroOf(1) is null; t++) Hear();
        Assert.Contains("land.league.ability.thunderbolt", heard);
        Assert.Contains(FxMoments.Home, heard);
        Assert.Contains(FxMoments.Spawn, heard);
        heard.Clear();
        HeroMatch.Put(loaded.Heroes.HeroOf(0)!, Shops[0]);
        loaded.Do(0, new Buy("league.iron"));
        Hear();
        Assert.Contains(FxMoments.OwnBuy, heard);
        Assert.DoesNotContain(FxMoments.OwnItem, heard);

        void Hear()
        {
            loaded.Tick();
            foreach (var e in loaded.Events) moments.Hear(e, loaded.World.Tick);
            moments.Pass(loaded.World.Tick);
            loaded.Forget();
        }
    }
}
