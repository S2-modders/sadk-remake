using League;
using Sadk.Engine.Simulation;
using Xunit;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// What a computer player's hero does with its champ (src/Mods/League/Heroes/HeroSystem.Computer.cs, <see cref="IHeroAbility.Choose"/>):
/// it keeps its ability until it does something, takes the last blows, goes for a hero it beats, steps back from too many, and none of
/// the abilities kills a whole wave.
/// </summary>
public sealed class PlayComputerTests
{
    public static TheoryData<string> All => new(["league.garibald", "league.olympus", "league.moppet", .. ChampTests.New]);

    static MapPos Field => HeroKit.Field;

    static MapPos East(int cells) => new(Field.X + cells, Field.Y);

    static MapPos West(int cells) => new(Field.X - cells, Field.Y);

    static LeagueAbilityDef Ability(string key) => HeroKit.Registry.Get<LeagueAbilityDef>(key);

    // a match in which player 1 is a computer with the champ, its hero in the field and nothing to buy
    static (HeroMatch Match, Hero Hero) Computer(string champ)
    {
        var m = HeroKit.Match(computer: true);
        m.Heroes.PlayerOf(1)!.Coin = 0;
        return (m, m.Hero(1, champ, Field));
    }

    static bool Used(HeroMatch m) => m.Seen<AbilityUsed>().Any(e => e.Player == 1);

    /// <summary>
    /// An ability that would do nothing is kept, tick after tick, though its cooldown is over: a heal with nobody hurt, a rally without
    /// soldiers, a charge without a building, the sunbeam at a soldier it does not kill.
    /// </summary>
    [Theory]
    [InlineData("league.kostas")]
    [InlineData("league.garibald")]
    [InlineData("league.mcdoyle")]
    [InlineData("league.miner")]
    [InlineData("league.theofanos")]
    [InlineData("league.mchammer")]
    [InlineData("league.hatschepsut")]
    public void AnAbilityIsKeptWhileItWouldDoNothing(string champ)
    {
        if (!HeroKit.Available) return;
        var (m, hero) = Computer(champ);
        // a foe that does not strike and outlives everything
        var foe = m.Dummy(0, West(2), life: 1000000);
        m.Until(() => foe.Life < foe.MaxLife, 100);
        m.Tick(200);
        Assert.True(hero.Alive && !Used(m), $"{champ} used its ability");
    }

    /// <summary>
    /// Mend at a great wound of his own, and at the smaller ones of two of his soldiers together, not at one of them.
    /// </summary>
    [Fact]
    public void MendWaitsForWoundsWorthIt()
    {
        if (!HeroKit.Available) return;
        int heal = Ability("league.ability.mend").Heal;
        var (m, hero) = Computer("league.kostas");
        m.Dummy(0, West(3), life: 1000000);
        var friends = Enumerable.Range(1, 3).Select(i => m.Dummy(1, new(Field.X, Field.Y + i), life: 1000)).ToList();
        friends[0].Life -= heal / 2;
        m.Tick(60);
        Assert.False(Used(m));
        friends[1].Life -= heal / 2;
        m.Until(() => Used(m), 40);
        Assert.Equal(1000, friends[0].Life);

        var (n, own) = Computer("league.kostas");
        n.Dummy(0, West(3), life: 1000000);
        n.Tick(5);
        own.Life = own.MaxLife - heal - 20;
        n.Until(() => Used(n), 40);
    }

    /// <summary>
    /// The Miner goes to the enemy's tower with his soldiers and sets his charge as soon as he stands beside it.
    /// </summary>
    [Fact]
    public void TheMinerSetsHisChargeAtTheTower()
    {
        if (!HeroKit.Available) return;
        var (m, hero) = Computer("league.miner");
        var lane = m.World.System<LaneSystem>();
        var tower = lane.Tower(0)!;
        HeroMatch.Put(hero, HexGrid.Spiral(tower.Cell, 12).First(c => lane.IsWalkable(c) && HexGrid.Distance(c, tower.Cell) == 9));
        m.Dummy(1, HexGrid.Spiral(tower.Cell, 6).First(c => lane.IsWalkable(c) && HexGrid.Distance(c, tower.Cell) == 5), life: 1000000);
        m.Until(() => Used(m), 200);
        Assert.Equal(tower.Id, m.Seen<AbilityUsed>().Single().Target);
        int before = lane.LifeOf(tower.Id).Life;
        m.Tick(Ability("league.ability.undermine").Ticks + 1);
        // the charge went off: its damage, at most the lane's share of the tower's full life
        int most = lane.LifeOf(tower.Id).MaxLife * lane.Numbers.AbilityShare / 100;
        Assert.True(lane.LifeOf(tower.Id).Life <= before - Math.Min(Ability("league.ability.undermine").Damage, most));
    }

    /// <summary>
    /// Sakhmet leaps at the enemy's hero when she wins the fight, and lets one be that would win it.
    /// </summary>
    [Fact]
    public void ItGoesForAHeroItBeatsAndLeavesAStrongerOne()
    {
        if (!HeroKit.Available) return;
        var (m, hero) = Computer("league.sakhmet");
        var rival = m.Hero(0, "league.garibald", West(5));
        m.Do(0, new MoveHero(rival.Cell.X, rival.Cell.Y));
        rival.Life = 60;
        m.Until(() => !rival.Alive, 100);
        Assert.Equal(rival.Id, m.Seen<AbilityUsed>().First(e => e.Player == 1).Target);

        var (n, other) = Computer("league.sakhmet");
        var strong = n.Hero(0, "league.garibald", West(7));
        (strong.Life, strong.MaxLife, strong.Damage) = (3000, 3000, 200);
        var prey = n.Dummy(0, East(4), life: 1000000);
        n.Tick(60);
        Assert.Equal(prey.Id, other.Target);
        Assert.Equal(3000, strong.Life);
    }

    /// <summary>
    /// Of the soldiers in its reach it strikes the one its next blow kills.
    /// </summary>
    [Fact]
    public void ItTakesTheLastBlow()
    {
        if (!HeroKit.Available) return;
        var (m, hero) = Computer("league.garibald");
        var nearer = m.Dummy(0, West(1), life: 1000000);
        m.Until(() => nearer.Life < nearer.MaxLife, 60);
        var weak = m.Dummy(0, East(1), life: 500);
        weak.Life = hero.Damage - 5;
        m.Until(() => !weak.Alive, 60);
        Assert.Equal(hero.Id, m.Seen<LaneUnitDied>().Single(e => e.Unit == weak.Id).By);
    }

    /// <summary>
    /// Alone before a whole crowd of the enemy's soldiers it steps back though it has all its life; one of them it fights where it stands.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    public void ItStepsBackFromACrowd(int crowd)
    {
        if (!HeroKit.Available) return;
        var (m, hero) = Computer("league.severin");
        var lane = m.World.System<LaneSystem>();
        foreach (var c in HexGrid.Spiral(West(1), 3).Where(c => HexGrid.Distance(c, Field) > 0).Take(crowd))
        {
            var s = lane.SpawnSoldier(0, lane.SoldierKinds[0], c)!;
            (s.Life, s.MaxLife, s.Damage, s.RootedUntilTick) = (100000, 100000, 40, m.World.Tick + 1000);
        }
        int farthest = 0;
        for (int t = 0; t < 60; t++)
        {
            m.Tick();
            farthest = Math.Max(farthest, HexGrid.Distance(hero.Cell, West(1)));
        }
        if (crowd == 1) Assert.True(farthest <= 2 && hero.Order == HeroOrder.Attack, $"{hero.Order}, {farthest} cells off");
        else Assert.True(farthest >= 4 && hero.Alive, $"{hero.Order}, {farthest} cells off, {hero.Life}/{hero.MaxLife}");
    }

    /// <summary>
    /// A tower that a few of its blows bring down it goes for alone, past an enemy on the way; one with more life it leaves alone.
    /// </summary>
    [Fact]
    public void ItBringsDownATowerThatIsNearlyGone()
    {
        if (!HeroKit.Available) return;
        var (m, hero) = Computer("league.garibald");
        var lane = m.World.System<LaneSystem>();
        var tower = lane.Tower(0)!;
        HeroMatch.Put(hero, new(tower.Cell.X + lane.Numbers.TowerRange + 5, tower.Cell.Y + 4));
        var foe = m.Dummy(0, new(tower.Cell.X + lane.Numbers.TowerRange + 3, tower.Cell.Y + 4), life: 1000000);
        lane.Sides[0].TowerLife = hero.Damage * m.Heroes.Numbers.FinishBlows + 1;
        m.Tick(60);
        Assert.Equal(foe.Id, hero.Target);
        lane.Sides[0].TowerLife--;
        m.Until(() => lane.Sides[0].TowerFell, 250);
        Assert.Equal(hero.Id, m.Seen<LaneBuildingHit>().Last().By);
    }

    /// <summary>
    /// The maintainer's rule: nothing a hero does kills a whole wave at once. Each ability with all the strength and width its items and
    /// levels can give, used in the middle of an unhurt wave whose soldiers stand on each other's heels: one of them falls at most.
    /// </summary>
    [Theory]
    [MemberData(nameof(All))]
    public void NoAbilityKillsAWave(string champ)
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var lane = m.World.System<LaneSystem>();
        var hero = m.Hero(0, champ, Field);
        var p = m.Heroes.PlayerOf(0)!;
        p.Worn = ["league.sorcererHat", "", "league.orb", ""];
        p.Bag = ["league.gemstones", "league.gemstones", "league.gemstones", "league.gemstones"];
        m.Heroes.Learn(p, hero, m.Heroes.Levels[^1].Experience);
        // as strong as the waves are by the time a hero has all that
        lane.Wave = 20;
        var wave = new List<WaveSoldier>();
        foreach (var kind in lane.SoldierKinds)
            for (int i = 0; i < ((LeagueSoldierDef)kind.Definition).PerWave; i++)
            {
                var s = lane.SpawnSoldier(1, kind, East(3), wave.Count)!;
                (s.Damage, s.RootedUntilTick) = (1, m.World.Tick + 1000);
                wave.Add(s);
            }
        Assert.Equal(4, wave.Count);
        m.Order(0, new UseAbility(East(3).X, East(3).Y, wave[0].Id.Value));
        for (int t = 0; t < Math.Max(20, Ability(HeroKit.Registry.Get<LeagueChampDef>(champ).Ability).Ticks) && wave.All(s => s.Alive); t++) m.Tick();
        Assert.True(wave.Count(s => !s.Alive) <= 1, $"{champ}: {wave.Count(s => !s.Alive)} of the wave fell at once");
    }
}
