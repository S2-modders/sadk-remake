using Core.Game.Map;
using Core.Game.Settlers;
using League;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The heroes of League of Settlers (src/Mods/League/Heroes, Shop) over the mod's own data: the choice of a champ, the orders, the
/// basic attack, death and return, coin and the shop, the ward, a computer player's hero. The abilities and saves are in
/// <see cref="HeroAbilityTests"/>.
/// </summary>
public sealed class HeroTests
{
    static readonly MapPos Field = HeroKit.Field;

    static MapPos East(int cells) => new(Field.X + cells, Field.Y);

    static LeagueHeroRulesDef Numbers => HeroKit.Registry.Get<LeagueHeroRulesDef>(HeroNames.Rules);

    static LeagueChampDef Champ(string key) => HeroKit.Registry.Get<LeagueChampDef>(key);

    static LeagueGoodDef Good(string key) => HeroKit.Registry.Get<LeagueGoodDef>(key);

    static LeagueItemDef Item(string key) => HeroKit.Registry.Get<LeagueItemDef>(key);

    /// <summary>
    /// A chosen champ appears at its team's spawn point with its stats, a choice is made once, and who makes none in time gets the
    /// first champ.
    /// </summary>
    [Fact]
    public void AChampIsPickedOnceOrGivenInTime()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        m.Refused(0, new PickChamp("league.nobody"), "no-champ");
        m.Refused(0, new MoveHero(Field.X, Field.Y), "no-hero");
        m.Do(0, new PickChamp("league.olympus"));
        m.Refused(0, new PickChamp("league.garibald"), "picked");
        m.Tick();
        var hero = m.Heroes.HeroOf(0)!;
        var olympus = Champ("league.olympus");
        Assert.Equal(HeroKit.Spawns[0], hero.Cell);
        Assert.Equal((olympus.Life, olympus.Life, olympus.Armour, olympus.Damage, olympus.Range), (hero.Life, hero.MaxLife, hero.Armour, hero.Damage, hero.Range));
        Assert.Equal(new HeroSpawned(hero.Id, 0, "league.olympus"), Assert.Single(m.Seen<HeroSpawned>()));
        Assert.Equal(new HeroStatsChanged(hero.Id, 0, 1, olympus.Life, olympus.Armour, olympus.Damage, olympus.Range, olympus.Speed), Assert.Single(m.Seen<HeroStatsChanged>()));
        Assert.Null(m.Heroes.HeroOf(1));

        m.Until(() => m.Heroes.HeroOf(1) is not null, Numbers.PickTicks + 1);
        Assert.Equal(Numbers.PickTicks, m.World.Tick);
        Assert.Equal("league.garibald", m.Heroes.HeroOf(1)!.Champ);
        Assert.Equal(HeroKit.Spawns[1], m.Heroes.HeroOf(1)!.Cell);
    }

    /// <summary>
    /// An attack-move: the hero walks to its cell, fights the enemy that comes into its sight on the way until it is dead, and
    /// walks on; a plain move walks past the enemy.
    /// </summary>
    [Fact]
    public void AnAttackMoveFightsWhatItMeetsAndWalksOn()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", Field);
        var foe = m.Dummy(1, new(Field.X + 12, Field.Y + 1), life: 60);
        m.Do(0, new AttackMoveHero(Field.X + 24, Field.Y));
        m.Tick(2);
        Assert.Equal((HeroOrder.AttackMove, East(24)), (hero.Order, hero.March));
        m.Until(() => !foe.Alive, 600);
        Assert.Equal(HeroOrder.AttackMove, hero.Order);
        Assert.True(HexGrid.Distance(hero.Cell, new(Field.X + 12, Field.Y + 1)) <= hero.Range + 1, $"fought from {hero.Cell}");
        m.Until(() => hero.Cell == East(24), 600);
        // from the cell's edge to its middle
        m.Tick(6);
        Assert.Equal((HeroOrder.None, MapPos.None), (hero.Order, hero.March));

        // a plain move leaves a second enemy alone
        var other = m.Dummy(1, new(Field.X + 12, Field.Y + 1), life: 60);
        m.Do(0, new MoveHero(Field.X, Field.Y));
        m.Until(() => hero.Cell == Field, 800);
        Assert.Equal(60, other.Life);
    }

    /// <summary>
    /// A hero walks to the middle of the cell of its order, turns to a new one, and a faster champ takes less time.
    /// </summary>
    [Fact]
    public void AHeroWalksWhereItIsSent()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var garibald = m.Hero(0, "league.garibald", Field);
        var moppet = m.Hero(1, "league.moppet", new(Field.X, Field.Y + 6));
        m.Do(0, new MoveHero(Field.X + 10, Field.Y));
        m.Do(1, new MoveHero(Field.X + 10, Field.Y + 6));
        int fast = m.Until(() => moppet.Cell == new MapPos(Field.X + 10, Field.Y + 6), 400);
        int slow = fast + m.Until(() => garibald.Cell == East(10), 400);
        Assert.Equal(Champ("league.moppet").Speed / (double)Champ("league.garibald").Speed, slow / (double)fast, 0.12);
        m.Tick(6);
        Assert.Equal((HeroOrder.None, Hero.Standing.Id), (garibald.Order, garibald.State));

        // turned round in the middle of a step: it is back
        m.Do(0, new MoveHero(Field.X + 20, Field.Y));
        m.Tick(4);
        m.Do(0, new MoveHero(Field.X + 7, Field.Y));
        m.Until(() => garibald.Cell == East(7), 60);

        // a cell nobody can stand on: as near as one can
        m.Do(0, new MoveHero(HeroKit.Bases[0].X, HeroKit.Bases[0].Y));
        Assert.True(m.World.System<MapSystem>().Grid.IsWalkable(MapGrid.Of(garibald.Goal)));
        Assert.InRange(HexGrid.Distance(garibald.Goal, HeroKit.Bases[0]), 1, 4);
    }

    /// <summary>
    /// An attack order: the hero walks up, strikes every <see cref="LeagueChampDef.AttackTicks"/> ticks for its damage after the
    /// armour, follows its target, and the kill brings the bounty; a far champ strikes from its range.
    /// </summary>
    [Fact]
    public void AHeroFollowsStrikesAndKills()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", Field);
        var champ = Champ("league.garibald");
        var foe = m.Dummy(1, East(6), life: 200, armour: 25);
        var friend = m.Dummy(0, East(2));
        m.Refused(0, new AttackWithHero(friend.Id.Value), "no-target");
        m.Refused(0, new AttackWithHero(987654), "no-target");
        m.Do(0, new AttackWithHero(foe.Id.Value));
        m.Until(() => foe.Life < foe.MaxLife, 200);
        int taken = champ.Damage * 100 / 125, first = m.World.Tick;
        Assert.Equal(200 - taken, foe.Life);
        Assert.Equal(LaneSystem.Room, HexGrid.Distance(hero.FinePos, foe.FinePos));
        Assert.Equal((Hero.Striking.Id, foe.Cell), (hero.State, hero.LookAt));
        Assert.Equal(champ.AttackTicks, m.Until(() => foe.Life < 200 - taken, 100));

        // it follows a target that has gone
        HeroMatch.Put(foe, East(10));
        m.Until(() => foe.Life < 200 - 2 * taken, 200);
        Assert.Equal(LaneSystem.Room, HexGrid.Distance(hero.FinePos, foe.FinePos));

        m.Forget();
        int coin = m.Heroes.PlayerOf(0)!.Coin, tick = m.World.Tick;
        m.Until(() => !foe.Alive, 200);
        var died = Assert.Single(m.Seen<LaneUnitDied>());
        Assert.Equal((foe.Id, 1, false, hero.Id, 0), (died.Unit, died.Player, died.Hero, died.By, died.ByPlayer));
        Assert.True(foe.IsDying);
        Assert.Equal(coin + Numbers.SoldierCoin + Trickled(tick, m.World.Tick), m.Heroes.PlayerOf(0)!.Coin);
        Assert.Equal(m.Heroes.PlayerOf(0)!.Coin, m.Seen<CoinChanged>().Last(e => e.Player == 0).Coin);
        m.Tick(2);
        Assert.Equal(HeroOrder.None, hero.Order);

        var olympus = m.Hero(1, "league.olympus", new(Field.X, Field.Y + 9));
        var far = m.Dummy(0, new(Field.X + 9, Field.Y + 9));
        m.Do(1, new AttackWithHero(far.Id.Value));
        m.Until(() => far.Life < far.MaxLife, 200);
        Assert.Equal(olympus.Range, HexGrid.Distance(olympus.Cell, far.Cell));
    }

    static int Trickled(int from, int to) => (to / Numbers.TrickleTicks - from / Numbers.TrickleTicks) * Numbers.TrickleCoin;

    /// <summary>
    /// The enemy's tower is a target too, its own team's is none.
    /// </summary>
    [Fact]
    public void AHeroStrikesTheTower()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var lane = m.World.System<LaneSystem>();
        var hero = m.Hero(0, "league.garibald", new(HeroKit.Towers[1].X - 6, HeroKit.Towers[1].Y + 5));
        m.Refused(0, new AttackWithHero(lane.Tower(0)!.Id.Value), "no-target");
        var tower = lane.Tower(1)!;
        m.Do(0, new AttackWithHero(tower.Id.Value));
        m.Until(() => lane.LifeOf(tower.Id) is var (life, full) && life < full, 200);
        Assert.Equal(hero.Range, tower.FootprintCells.Min(c => HexGrid.Distance(c, hero.Cell)));
        Assert.Contains(m.Seen<LaneBuildingHit>(), e => e.Building == tower.Id && e.By == hero.Id);
    }

    /// <summary>
    /// An idle hero turns on the unit that hit it, but only as far as <see cref="LeagueHeroRulesDef.Chase"/> from where it stood; one with
    /// an order keeps to it.
    /// </summary>
    [Fact]
    public void AnIdleHeroStrikesBack()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", Field);
        var foe = m.Dummy(1, East(3), life: 5000);
        hero.Hurt(10, foe.Id, 1);
        m.Until(() => foe.Life < foe.MaxLife, 100);
        HeroMatch.Put(foe, East(Numbers.Chase + 1));
        m.Tick(2);
        Assert.Equal(HeroOrder.None, hero.Order);

        m.Do(0, new MoveHero(Field.X, Field.Y + 5));
        hero.Hurt(10, foe.Id, 1);
        Assert.Equal(HeroOrder.Move, hero.Order);
    }

    /// <summary>
    /// A dead hero is announced, pays the bounty of a hero, and comes back at its spawn point after its wait, whole and with what it
    /// carried.
    /// </summary>
    [Fact]
    public void ADeadHeroReturns()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var victim = m.Hero(1, "league.moppet", HeroKit.Shops[1]);
        m.Do(1, new Buy("league.plank"));
        HeroMatch.Put(victim, East(1));
        var killer = m.Hero(0, "league.olympus", Field);
        victim.Life = 20;
        int coin = m.Heroes.PlayerOf(0)!.Coin, tick = m.World.Tick;
        m.Do(0, new AttackWithHero(victim.Id.Value));
        m.Until(() => !victim.Alive, 20);
        int died = m.World.Tick;
        Assert.Null(m.Heroes.HeroOf(1));
        Assert.Equal(coin + Numbers.HeroCoin + Trickled(tick, died), m.Heroes.PlayerOf(0)!.Coin);
        Assert.Contains(m.Seen<LaneUnitDied>(), e => e.Hero && e.Unit == victim.Id && e.By == killer.Id);
        Assert.Equal(new HeroReturns(1, died + Numbers.ReturnTicks), Assert.Single(m.Seen<HeroReturns>()));
        m.Refused(1, new MoveHero(1, 1), "no-hero");
        m.Forget();
        Assert.Equal(Numbers.ReturnTicks, m.Until(() => m.Heroes.HeroOf(1) is not null, Numbers.ReturnTicks + 5));
        var back = m.Heroes.HeroOf(1)!;
        Assert.NotEqual(victim.Id, back.Id);
        Assert.Equal((HeroKit.Spawns[1], "league.moppet"), (back.Cell, back.Champ));
        Assert.Equal((Champ("league.moppet").Life + Good("league.plank").Life, back.MaxLife), (back.MaxLife, back.Life));
        Assert.Equal(back.Id, Assert.Single(m.Seen<HeroSpawned>()).Hero);
        Assert.Null(m.World.Settler(victim.Id));
    }

    /// <summary>
    /// Goods fill the bag and give their stats; an item takes its two goods and coin and gives their stats and its own; a new item
    /// in a slot replaces the old; a consumable heals and takes no place.
    /// </summary>
    [Fact]
    public void GoodsAndItemsAddUp()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", Field);
        var p = m.Heroes.PlayerOf(0)!;
        p.Coin = 1000;
        m.Refused(0, new Buy("league.iron"), "not-at-shop");
        HeroMatch.Put(hero, HeroKit.Shops[0]);
        m.Refused(0, new Buy("league.nothing"), "no-ware");
        m.Refused(0, new Buy("league.sword"), "no-goods");
        m.Do(0, new Buy("league.iron"));
        var champ = Champ("league.garibald");
        Assert.Equal(champ.Damage + Good("league.iron").Damage, hero.Damage);
        m.Do(0, new Buy("league.coal"));
        Assert.Equal(["league.iron", "league.coal"], p.Bag);
        int cooldown = m.Heroes.CooldownOf(p);
        Assert.Equal(champ.Cooldown * (100 - Good("league.coal").Haste) / 100, cooldown);
        m.Do(0, new Buy("league.sword"));
        Assert.Empty(p.Bag);
        Assert.Equal(["", "", "league.sword", ""], p.Worn);
        Assert.Equal(champ.Damage + Good("league.iron").Damage + Good("league.coal").Damage + Item("league.sword").Damage, hero.Damage);
        Assert.Equal(cooldown, m.Heroes.CooldownOf(p));   // the coal's haste is in the sword
        Assert.Equal(1000 - Good("league.iron").Price - Good("league.coal").Price - Item("league.sword").Price, p.Coin);
        var loadout = m.Seen<LoadoutChanged>().Last();
        Assert.Empty(loadout.Bag);
        Assert.Equal("league.sword", loadout.Worn[(int)ItemSlot.Hand]);
        Assert.Equal(hero.Damage, m.Seen<HeroStatsChanged>().Last().Damage);

        // life bought is life gained; the hand's sword gives way to the ice
        int life = hero.Life;
        m.Do(0, new Buy("league.plank"));
        Assert.Equal((life + Good("league.plank").Life, hero.MaxLife), (hero.Life, hero.Life));
        m.Do(0, new Buy("league.water"));
        m.Do(0, new Buy("league.salt"));
        m.Do(0, new Buy("league.ice"));
        Assert.Equal(["league.plank"], p.Bag);
        Assert.Equal("league.ice", p.Worn[(int)ItemSlot.Hand]);
        Assert.Equal(champ.Damage + Good("league.salt").Damage, hero.Damage);
        Assert.Equal(champ.Speed + Good("league.water").Speed, hero.SpeedPercent);

        // consumables, a full bag, an empty purse
        m.Refused(0, new Buy("league.pretzel"), "full-life");
        hero.Life = 100;
        m.Do(0, new Buy("league.pretzel"));
        Assert.Equal(100 + Good("league.pretzel").Heal, hero.Life);
        Assert.Equal(["league.plank"], p.Bag);
        p.Coin = 1000;
        for (int i = 1; i < LeagueGoodDef.Bag; i++) m.Do(0, new Buy("league.leather"));
        m.Refused(0, new Buy("league.leather"), "bag-full");
        m.Do(0, new Buy("league.topHat"));
        p.Coin = 0;
        m.Refused(0, new Buy("league.leather"), "no-coin");
        Assert.Equal(champ.Armour + 3 * Good("league.leather").Armour, hero.Armour);
    }

    /// <summary>
    /// Every item's two goods and its own values are what it gives (the README's rule: nothing is lost by building).
    /// </summary>
    [Fact]
    public void AnItemHasItsGoodsStatsAndMore()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var items = HeroKit.Registry.Entries(LeagueNames.ItemKind);
        Assert.Equal(17, items.Count);
        foreach (var e in items)
        {
            var item = e.As<LeagueItemDef>();
            var goods = m.Heroes.StatsOf(new HeroPlayer { Champ = "league.olympus", Bag = [item.First, item.Second] });
            var worn = new HeroPlayer { Champ = "league.olympus" };
            worn.Worn[(int)item.Slot] = e.Key;
            var built = m.Heroes.StatsOf(worn);
            // beside them only what an effect alone can give
            Assert.Equal(goods.With(item) with { Dodge = built.Dodge, Regeneration = built.Regeneration, Sight = built.Sight, Width = built.Width }, built);
            Assert.True(built != goods || item.Effect.Length > 0, $"{e.Key} adds nothing");
        }
    }

    /// <summary>
    /// The Ice slows what is hit, for a while that a new hit begins anew; the Sunglasses raise the dodge against the tower.
    /// </summary>
    [Fact]
    public void WornEffectsWork()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", HeroKit.Shops[0]);
        m.Heroes.PlayerOf(0)!.Coin = 1000;
        foreach (string ware in new[] { "league.water", "league.salt", "league.ice", "league.coal", "league.gemstones", "league.sunglasses" }) m.Do(0, new Buy(ware));
        Assert.Equal(HeroKit.Registry.Get<LeagueEffectDef>("league.effect.dodge").Amount, hero.DodgePercent);
        var slow = HeroKit.Registry.Get<LeagueEffectDef>("league.effect.slow");
        var foe = m.Dummy(1, new(HeroKit.Shops[0].X + 1, HeroKit.Shops[0].Y), life: 5000);
        m.Do(0, new AttackWithHero(foe.Id.Value));
        m.Until(() => foe.Life < foe.MaxLife, 60);
        Assert.Equal(100 - slow.Amount, foe.SpeedPercent);
        int second = foe.Life;
        m.Until(() => foe.Life < second, 60);
        Assert.Equal(100 - slow.Amount, foe.SpeedPercent);
        m.Do(0, new MoveHero(hero.Cell.X, hero.Cell.Y));
        Assert.InRange(m.Until(() => foe.SpeedPercent == 100, slow.Ticks + 1), slow.Ticks - 2, slow.Ticks);   // it began with the strike
    }

    /// <summary>
    /// The coin of a match: the start's, the trickle's, the whole bounty for the hero's own kill and a share for another's, more with
    /// gold, and the fallen tower's.
    /// </summary>
    [Fact]
    public void CoinComesWithTimeAndKills()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var p = m.Heroes.PlayerOf(0)!;
        Assert.Equal(Numbers.StartCoin, p.Coin);
        m.Tick(Numbers.TrickleTicks * 3);
        Assert.Equal(Numbers.StartCoin + 3 * Numbers.TrickleCoin, p.Coin);

        int Gained(Action what)
        {
            int before = p.Coin, tick = m.World.Tick;
            what();
            m.Tick();
            return p.Coin - before - Trickled(tick, m.World.Tick);
        }
        var hero = m.Hero(0, "league.garibald", HeroKit.Shops[0]);
        var soldier = m.Dummy(0, Field);
        Assert.Equal(Numbers.SoldierCoin, Gained(() => m.Dummy(1, East(3), life: 1).Hurt(5, hero.Id, 0)));
        Assert.Equal(Numbers.SoldierCoin * Numbers.OthersShare / 100, Gained(() => m.Dummy(1, East(3), life: 1).Hurt(5, soldier.Id, 0)));
        Assert.Equal(0, Gained(() => m.Dummy(0, East(3), life: 1).Hurt(5, soldier.Id, 1)));
        Assert.Equal(Numbers.TowerCoin, Gained(() => m.World.Emit(new TowerFell(1))));
        m.Do(0, new Buy("league.gold"));
        Assert.Equal(Numbers.SoldierCoin * (100 + Good("league.gold").Bounty) / 100, Gained(() => m.Dummy(1, East(3), life: 1).Hurt(5, hero.Id, 0)));
    }

    /// <summary>
    /// A ward announces the cells around itself to the screen when it is put down and when it goes, and explores none of them for good; a
    /// second one sends the first home, soldiers leave it alone, an enemy hero's hit or its time ends it.
    /// </summary>
    [Fact]
    public void AWardKeepsAWatchfulEye()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var map = m.World.System<MapSystem>();
        m.Hero(0, "league.garibald", Field);
        var seen = East(Numbers.WardReach + Numbers.WardSight);
        Assert.False(map.IsExplored(seen, 0));
        m.Refused(0, new PlaceWard(Field.X + Numbers.WardReach + 1, Field.Y), "too-far");
        m.Do(0, new PlaceWard(Field.X + Numbers.WardReach, Field.Y));
        var first = (Ward)m.World.Settler(m.Heroes.PlayerOf(0)!.Ward)!;
        Assert.False(map.IsExplored(seen, 0));
        var area = Assert.Single(m.Seen<MapChanged>(), e => e.Player == 0 && e.Layer == MapLayer.Exploration && e.Rect.Contains(seen.X, seen.Y)).Rect;
        Assert.False(first.Targetable);
        Assert.Equal(new WardChanged(first.Id, 0, East(Numbers.WardReach), true), Assert.Single(m.Seen<WardChanged>()));

        m.Tick(5);
        m.Forget();
        m.Do(0, new PlaceWard(Field.X + 2, Field.Y));
        var second = (Ward)m.World.Settler(m.Heroes.PlayerOf(0)!.Ward)!;
        Assert.Null(m.World.Settler(first.Id));
        Assert.Equal([(first.Id, false), (second.Id, true)], m.Seen<WardChanged>().Select(e => (e.Ward, e.Placed)));
        Assert.Contains(m.Seen<MapChanged>(), e => e.Player == 0 && e.Layer == MapLayer.Exploration && e.Rect == area);

        // a soldier's hit does nothing, a hero's ends it
        second.Hurt(50, m.Dummy(1, East(3)).Id, 1);
        Assert.True(second.Alive);
        m.Hero(1, "league.olympus", East(6));
        m.Do(1, new AttackWithHero(second.Id.Value));
        m.Until(() => m.World.Settler(second.Id) is null, 40);
        Assert.False(m.Heroes.PlayerOf(0)!.Ward.IsValid);

        m.Do(0, new PlaceWard(Field.X - 2, Field.Y));
        var third = m.Heroes.PlayerOf(0)!.Ward;
        Assert.Equal(Numbers.WardTicks, m.Until(() => m.World.Settler(third) is null, Numbers.WardTicks + 1));
    }

    /// <summary>
    /// A computer player draws a champ of the registry at once, the same one in the same match; its hero (here with a champ
    /// chosen for it) walks with its wave, attacks the enemy in sight and uses its ability.
    /// </summary>
    [Fact]
    public void AComputerPlayersHeroFights()
    {
        if (!HeroKit.Available) return;
        string Drawn()
        {
            var match = HeroKit.Match(computer: true);
            match.Tick();
            return match.Heroes.HeroOf(1)!.Champ;
        }
        string drawn = Drawn();
        Assert.Contains(drawn, HeroKit.Registry.Entries(LeagueNames.ChampKind).Select(e => e.Key));
        Assert.Equal(drawn, Drawn());

        // the draw is a stream of the match's seed (MatchSetup.StreamSeed): it differs from match to match, and is the same for the same seed on
        // every machine
        string With(uint seed)
        {
            var match = HeroKit.Match(computer: true, seed);
            match.Tick();
            return match.Heroes.HeroOf(1)!.Champ;
        }
        Assert.Equal(("league.kostas", "league.severin"), (With(38), With(197)));
        Assert.True(Enumerable.Range(1, 40).Select(s => With((uint)s)).Distinct().Count() >= 6);

        var m = HeroKit.Match(computer: true);
        m.Heroes.Pick(1, "league.garibald");
        m.Tick();
        var hero = m.Heroes.HeroOf(1)!;
        Assert.Equal("league.garibald", hero.Champ);
        var soldier = m.Dummy(1, new(HeroKit.Spawns[1].X - 12, HeroKit.Spawns[1].Y));
        m.Until(() => HexGrid.Distance(hero.Cell, soldier.Cell) <= 1, 400);
        // a rally is worth it with two of his soldiers there
        m.Dummy(1, new(soldier.Cell.X, soldier.Cell.Y + 2));
        var foe = m.Dummy(0, new(soldier.Cell.X - 5, soldier.Cell.Y), life: 100);
        m.Until(() => !foe.Alive, 300);
        Assert.Contains(m.Seen<AbilityUsed>(), e => e.Hero == hero.Id);
        Assert.Contains(m.Seen<LaneUnitDied>(), e => e.Unit == foe.Id && e.By == hero.Id);
        Assert.Null(m.Heroes.HeroOf(0));
    }
}
