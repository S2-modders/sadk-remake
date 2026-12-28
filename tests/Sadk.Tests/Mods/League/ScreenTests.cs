using League;
using League.Client;
using League.Client.Figures;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The screen of League of Settlers (src/Mods/League/Client) as far as it runs without Godot: what it keeps of the match's events
/// and asks of the world, how it hands the lane's units to the settlers' feed, what the announcer says. Its pictures are proven by
/// runs of the game.
/// </summary>
public sealed class ScreenTests
{
    static readonly EntityId Minion = new(7), Hero = new(8);

    static EntityAdded Added(EntityId id, string good, int owner) =>
        new(id, EntityKind.Settler, HeroKit.Registry.Get(BaseKinds.Good, good), owner, new(4, 5), new(8, 10), default);

    // ── what it keeps ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A unit is full while nothing said its life, has the life its events say, and goes with its death, which the world removes
    /// only later.
    /// </summary>
    [Fact]
    public void AUnitLivesOnTheScreenFromItsAppearanceToItsDeath()
    {
        if (!HeroKit.Available) return;
        var s = new ScreenState();
        s.Apply(Added(Minion, LeagueNames.MinionGood, 1));
        s.Apply(Added(Hero, LeagueNames.HeroGood, 0));
        s.Apply(Added(new(9), LeagueNames.WardGood, 0));
        s.Apply(new HeroSpawned(Hero, 0, "league.olympus"));
        Assert.Equal(2, s.Units.Count);
        Assert.Equal((1, false, 1f), (s.Unit(Minion)!.Team, s.Unit(Minion)!.Hero, s.Unit(Minion)!.Share));
        Assert.Equal((true, "league.olympus"), (s.Unit(Hero)!.Hero, s.Champs[0]));

        s.Apply(new LaneUnitLifeChanged(Minion, 25, 100, Hero));
        s.Apply(new LaneUnitAffected(Minion, "league.effect.slow", 90));
        s.Apply(new LaneUnitAffected(Minion, "league.ability.run", 60));
        Assert.Equal((0.25f, 90), (s.Unit(Minion)!.Share, s.Unit(Minion)!.AffectedUntil));

        s.Apply(new LaneUnitDied(Hero, 0, true, Minion, 1, new(4, 5)));
        s.Apply(new HeroReturns(0, 300));
        s.Apply(new LaneUnitLifeChanged(Hero, 0, 100, Minion));
        Assert.Null(s.Unit(Hero));
        Assert.Equal(300, s.ReturnsAt[0]);
        s.Apply(new HeroSpawned(Hero, 0, "league.olympus"));
        Assert.Equal(-1, s.ReturnsAt[0]);
    }

    /// <summary>
    /// The questions answer from a running and from a loaded match: the lane's buildings with their life, the shops, the living
    /// units but the ward, and why each ware cannot be bought, which is the heroes' own answer.
    /// </summary>
    [Fact]
    public void TheQuestionsTellAMatchThatHasBegunWithoutTheScreen()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", HeroKit.Shops[0]);
        m.Do(0, new PlaceWard(hero.Cell.X + 1, hero.Cell.Y));
        m.Tick();
        hero.Hurt(50, EntityId.None, 1);
        foreach (var world in new[] { m.World, m.Reloaded().World })
        {
            var lane = new LaneQuery().Answer(world);
            Assert.True(lane.HasLane);
            Assert.Equal([HeroKit.Shops[0], HeroKit.Shops[1]], lane.Shops.Select(p => p!.Value));
            var towers = lane.Buildings.Where(b => !b.Headquarters).ToList();
            Assert.Equal([0, 1], towers.Select(b => b.Team));
            Assert.All(towers, t => Assert.True(t.Id.IsValid && t.Life > 0 && t.Life == t.MaxLife));

            var unit = Assert.Single(new LaneUnitsQuery().Answer(world));
            Assert.Equal((hero.Id, 0, true, hero.Life, hero.MaxLife), (unit.Id, unit.Team, unit.Hero, unit.Life, unit.MaxLife));
            var s = new ScreenState();
            s.Take(new LaneStandingQuery().Answer(world));
            Assert.Equal((float)hero.Life / hero.MaxLife, s.Unit(hero.Id)!.Share);

            string[] wares = ["league.plank", "league.topHat", "league.nothing"];
            Assert.Equal(new string?[] { null, "no-goods", "no-ware" }, (IEnumerable<string?>)WaresQuery.For(0, wares).Answer(world));
        }
        HeroMatch.Put(hero, HeroKit.Field);
        Assert.Equal("not-at-shop", Assert.Single(WaresQuery.For(0, ["league.plank"]).Answer(m.World)));
        Assert.Equal(WaresQuery.For(0, ["a", "b"]), WaresQuery.For(0, ["a", "b"]));
    }

    // ── how the units are drawn ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A unit is dressed in the record that adds it: a hero in the look of its champ, a wave's soldier in that of a soldier of its tribe;
    /// so the settlers' feed never draws it as anything else.
    /// </summary>
    [Fact]
    public void AUnitIsDressedAsItAppears()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        m.Do(0, new PickChamp("league.moppet"));
        int heroes = 0, soldiers = 0;
        for (int t = 0; t < 400; t++)
        {
            m.Forget();
            m.Tick();
            foreach (var added in m.Events.OfType<EntityAdded>().Where(e => e.Type?.Key is LeagueNames.MinionGood or LeagueNames.HeroGood))
            {
                var look = Assert.Single(m.Events.OfType<SettlerLookChanged>(), l => l.Settler == added.Id).Look!;
                if (added.Type!.Key == LeagueNames.HeroGood)
                {
                    string champ = m.Events.OfType<HeroSpawned>().Single(h => h.Hero == added.Id).Champ;
                    Assert.Equal(((LeagueChampDef)HeroKit.Registry.Get(LeagueNames.ChampKind, champ).Definition).Look, look.Key);
                    heroes++;
                }
                else
                {
                    Assert.Equal(SettlerType.Soldier, ((GoodDef)look.Definition).SettlerType);
                    soldiers++;
                }
            }
        }
        Assert.Equal(2, heroes);
        Assert.True(soldiers > 1, $"{soldiers} soldiers: no wave left");
    }

    // ── the announcer ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Each moment has its line, an attack on a building one in a while, and only the own side's buildings and hero are called.
    /// </summary>
    [Fact]
    public void TheAnnouncerCallsTheMoments()
    {
        var said = new List<string>();
        var a = new Announcer(0, 350, said.Add);
        EntityId mine = new(31), theirs = new(32);
        // a hero of a player dies: by the other player's hero, or by one of its wave's soldiers
        LaneUnitDied Dead(int player, bool byHero = true) => new(player == 0 ? mine : theirs, player, true, byHero ? (player == 0 ? theirs : mine) : Minion, 1 - player, new(1, 1));
        LaneUnitLifeChanged Life(int life) => new(mine, life, 100, Minion);
        (SimEvent? Event, int Tick, string? Line)[] match =
        [
            (null, 1, Announcer.Welcome),
            (new HeroSpawned(mine, 0, "x"), 2, null),
            (new HeroSpawned(theirs, 1, "x"), 2, null),
            (null, 49, null),
            (null, 50, Announcer.ThirtySeconds),
            (null, 51, null),
            (new WaveLeft(0, 1, 4), 350, Announcer.SoldiersSpawned),
            (new WaveLeft(1, 1, 4), 350, null),
            (new WaveLeft(0, 2, 4), 650, null),
            // the first kill of a hero; then mine dies again and a third time in a row
            (Dead(0), 700, Announcer.FirstBlood),
            // back after the death: no voice, the cheer
            (new HeroSpawned(mine, 0, "x"), 900, Announcer.Returned),
            (new HeroSpawned(theirs, 1, "x"), 950, null),
            (Dead(0, byHero: false), 1000, Announcer.YouSlain),
            (Dead(0), 1300, Announcer.PracticeMore),
            // their hero's third kill by its own hand: a killing spree
            (Dead(0), 1650, Announcer.EnemyKillingSpree),
            // I end it; my kills in quick succession count on
            (Dead(1), 1900, Announcer.ShutDownEnemy),
            (Dead(1), 1950, Announcer.DoubleKill),
            (Dead(1), 2040, Announcer.TripleKill),
            (Dead(1), 2100, Announcer.QuadraKill),
            (Dead(1), 2190, Announcer.PentaKill),
            (Dead(1), 2500, Announcer.YouSlew),
            (Dead(1, byHero: false), 2700, Announcer.EnemySlain),
            // on a spree myself, I am shut down
            (Dead(0), 3000, Announcer.YouShutDown),
            // a close call is not called out: down to a tenth, then left alone, nothing is said
            (Life(10), 3300, null),
            (null, 3400, null),
            (new TowerFell(1), 3500, Announcer.TowerDestroyed),
            (new TowerFell(0), 3600, Announcer.YourTowerDestroyed),
            (new LeagueDecided(1), 3700, Announcer.Defeat),
        ];
        foreach (var (e, tick, line) in match)
        {
            said.Clear();
            if (e is not null) a.Hear(e, tick);
            a.Pass(tick);
            Assert.True((line is null ? [] : new[] { line }).SequenceEqual(said), $"tick {tick}: said [{string.Join(", ", said)}], expected {line ?? "nothing"}");
        }
    }
}
