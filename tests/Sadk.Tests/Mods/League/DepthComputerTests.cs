using League;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// A computer player's hero in League of Settlers (src/Mods/League/Heroes/HeroSystem.Computer.cs): it shops, retreats, heals, keeps
/// out of the tower's range alone, and two of them play the same match twice.
/// </summary>
public sealed class DepthComputerTests
{
    static LeagueHeroRulesDef Numbers => HeroKit.Registry.Get<LeagueHeroRulesDef>(HeroNames.Rules);

    static LeagueItemDef Item(string key) => HeroKit.Registry.Get<LeagueItemDef>(key);

    // a match with a computer player 1 whose hero is the champ
    static (HeroMatch Match, Hero Hero, HeroPlayer Player) Computer(string champ = "league.garibald", int coin = 0)
    {
        var m = HeroKit.Match(computer: true);
        var p = m.Heroes.PlayerOf(1)!;
        p.Champ = champ;
        p.Coin = coin;
        m.Tick();
        return (m, m.Heroes.HeroOf(1)!, p);
    }

    /// <summary>
    /// Every champ has a build; what a build names are items that can all be bought, the goods of one at a time in the bag.
    /// </summary>
    [Fact]
    public void EveryChampHasABuild()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        foreach (var e in HeroKit.Registry.Entries(LeagueNames.ChampKind))
        {
            var build = m.Heroes.BuildOf(e.Key);
            Assert.NotNull(build);
            Assert.Equal(e.Key, build.Champ);
            Assert.NotEmpty(build.ItemKeys());
            Assert.Equal(build.ItemKeys(), build.ItemKeys().Distinct());
            // all four slots in the end
            Assert.Equal(4, build.ItemKeys().Select(k => Item(k).Slot).Distinct().Count());
        }
        Assert.Equal("league.glasses", m.Heroes.BuildOf("league.olympus")!.ItemKeys()[0]);
    }

    /// <summary>
    /// At home with coin it walks to the shop and buys its build's goods, then the item from them; with coin for all of it, it
    /// buys on until it wears the whole build and its bag is full, and goes to the lane.
    /// </summary>
    [Fact]
    public void ItShopsAtHome()
    {
        if (!HeroKit.Available) return;
        var (m, hero, p) = Computer();
        var build = m.Heroes.BuildOf(p.Champ)!;
        string first = build.ItemKeys()[0];
        p.Coin = Item(first).Price + HeroKit.Registry.Get<LeagueGoodDef>(Item(first).First).Price + HeroKit.Registry.Get<LeagueGoodDef>(Item(first).Second).Price;
        m.Until(() => p.Worn.Contains(first), 300);
        Assert.Equal([Item(first).First, Item(first).Second], m.Seen<LoadoutChanged>().Where(e => e.Player == 1).Select(e => e.Bag).First(b => b.Length == 2));
        Assert.True(m.Heroes.AtShop(hero));

        p.Coin = 5000;
        m.Until(() => p.Bag.Count == LeagueGoodDef.Bag, 600);
        Assert.Equal(build.ItemKeys().Reverse().DistinctBy(k => Item(k).Slot).Order(), p.Worn.Order());
        Assert.All(p.Bag, good => Assert.Equal(build.Filling, good));
        int left = p.Coin;
        m.Until(() => !m.Heroes.AtShop(hero) && !m.Heroes.IsHome(hero), 400);
        Assert.True(p.Coin >= left);
    }

    /// <summary>
    /// On the lane with coin for its next item it recalls to buy it, with less it stays; near an enemy it does not begin.
    /// </summary>
    [Fact]
    public void ItRecallsToBuy()
    {
        if (!HeroKit.Available) return;
        var (m, hero, p) = Computer();
        HeroMatch.Put(hero, HeroKit.Field);
        m.Tick(20);
        Assert.False(hero.Recalling);
        var foe = m.Dummy(0, new(hero.Cell.X + 4, hero.Cell.Y), life: 100000);
        p.Coin = 2000;
        m.Tick(30);
        Assert.False(hero.Recalling);
        HeroMatch.Put(foe, new(HeroKit.Field.X, 2));
        m.Until(() => hero.Recalling, 40);
        m.Until(() => p.Worn.Any(w => w.Length > 0), Numbers.RecallTicks + 200);
    }

    /// <summary>
    /// With little life it leaves the fight: on foot while an enemy is near, by a recall once none is, and it goes back to the lane only
    /// when it is healed.
    /// </summary>
    [Fact]
    public void ItRetreatsAndHeals()
    {
        if (!HeroKit.Available) return;
        var (m, hero, p) = Computer();
        HeroMatch.Put(hero, HeroKit.Field);
        var foe = m.Dummy(0, new(HeroKit.Field.X - 2, HeroKit.Field.Y), life: 100000);
        m.Until(() => foe.Life < foe.MaxLife, 60);
        // less by what it regains before its next thought
        hero.Life = hero.MaxLife * Numbers.RetreatPercent / 100 - Numbers.Regeneration;
        int near = HexGrid.Distance(hero.Cell, foe.Cell);
        m.Until(() => hero.Recalling, 300);
        Assert.True(p.Retreating && HexGrid.Distance(hero.Cell, foe.Cell) > Math.Max(near, Numbers.RecallClear), $"recalls at {hero.Cell}");
        m.Until(() => m.Heroes.IsHome(hero), Numbers.RecallTicks + 1);
        int healed = -1;
        for (int t = 0; t < 400 && p.Retreating; t++)
        {
            Assert.True(m.Heroes.IsHome(hero) || m.Heroes.AtShop(hero), $"left at {hero.Life}/{hero.MaxLife}");
            m.Tick();
            healed = hero.Life;
        }
        Assert.True(healed * 100 >= hero.MaxLife * Numbers.LeavePercent, $"{healed}/{hero.MaxLife}");
        m.Until(() => !m.Heroes.IsHome(hero) && !m.Heroes.AtShop(hero), 200);
    }

    /// <summary>
    /// Alone it does not walk into the enemy tower's range, neither for a unit standing there nor for the tower; it does with one of
    /// its soldiers there.
    /// </summary>
    [Fact]
    public void ItKeepsOutOfTheTowersRangeAlone()
    {
        if (!HeroKit.Available) return;
        var (m, hero, _) = Computer();
        var lane = m.World.System<LaneSystem>();
        var tower = lane.Tower(0)!;
        int range = lane.Numbers.TowerRange;
        // before the first wave leaves
        HeroMatch.Put(hero, new(tower.Cell.X + range + 2, tower.Cell.Y + 3));
        m.Dummy(0, new(tower.Cell.X + 4, tower.Cell.Y + 3), life: 100000);
        for (int t = 0; t < 120; t++)
        {
            m.Tick();
            Assert.True(HexGrid.Distance(hero.Cell, tower.Cell) > range, $"in the tower's range at {hero.Cell}");
        }
        HeroMatch.Put(hero, new(tower.Cell.X + range + 2, tower.Cell.Y + 3));
        m.Dummy(1, new(tower.Cell.X + 5, tower.Cell.Y + 4), life: 100000);
        int full = lane.LifeOf(tower.Id).Life;
        m.Until(() => lane.LifeOf(tower.Id).Life < full, 300);

        // set down in its range without anybody it walks out
        var (n, other, _) = Computer();
        HeroMatch.Put(other, new(tower.Cell.X + 5, tower.Cell.Y + 3));
        n.Until(() => HexGrid.Distance(other.Cell, tower.Cell) > range, 80);
    }

    /// <summary>
    /// Two computer heroes with waves: the same match twice, and from a save in its middle, tick by tick the same state.
    /// </summary>
    [Fact]
    public void TheSameDecisionsEveryTime()
    {
        if (!HeroKit.Available) return;
        HeroMatch New()
        {
            var setup = MatchKit.Setup(HeroKit.Map, (_, slot) => slot with { Kind = SlotKind.Computer });
            return new HeroMatch(new World(HeroKit.Catalog, setup, new WorldInputs(HeroKit.Registry, HeroKit.Map.Map)));
        }
        HeroMatch a = New(), b = New();
        HeroMatch? c = null;
        for (int t = 1; t <= 2400; t++)
        {
            foreach (var m in new[] { a, b, c })
            {
                m?.Forget();
                m?.Tick();
            }
            if (t == 900) c = a.Reloaded();
            if (t % 100 != 0) continue;
            Assert.Equal(a.World.ComputeStateHash(), b.World.ComputeStateHash());
            if (c is not null) Assert.Equal(a.World.ComputeStateHash(), c.World.ComputeStateHash());
        }
        Assert.All(a.Heroes.Players, p => Assert.True(p.Worn.Any(w => w.Length > 0) && p.Experience > 0, $"player {p.Player}: {string.Join(' ', p.Worn)}, {p.Experience}"));
    }
}
