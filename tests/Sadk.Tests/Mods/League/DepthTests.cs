using Core.Game.Map;
using Core.Game.Rendering.FogOfWar;
using League;
using League.Client;
using League.Client.Depth;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// What makes a match of League of Settlers more than a brawl (src/Mods/League/Heroes/HeroSystem.Recall.cs, .Growth.cs, Shop/Effects.cs):
/// the recall, healing, experience and levels, the effects of the items, the ward's sight, the announcer's multi-kills. A
/// computer player's hero is in <see cref="DepthComputerTests"/>.
/// </summary>
public sealed class DepthTests
{
    static readonly MapPos Field = HeroKit.Field;

    static MapPos East(int cells) => new(Field.X + cells, Field.Y);

    static LeagueHeroRulesDef Numbers => HeroKit.Registry.Get<LeagueHeroRulesDef>(HeroNames.Rules);

    static LeagueChampDef Champ(string key) => HeroKit.Registry.Get<LeagueChampDef>(key);

    static LeagueEffectDef Effect(string key) => HeroKit.Registry.Get<LeagueEffectDef>(key);

    static LeagueLevelDef Level(int level) => HeroKit.Registry.Entries(HeroNames.LevelKind).Select(e => e.As<LeagueLevelDef>()).Single(l => l.Level == level);

    // the player's hero wears the item, without its price or goods
    static void Wear(HeroMatch m, int player, string key)
    {
        var p = m.Heroes.PlayerOf(player)!;
        var item = HeroKit.Registry.Get<LeagueItemDef>(key);
        HeroMatch.Put(m.Heroes.HeroOf(player)!, HeroKit.Shops[player]);
        p.Coin = 1000;
        foreach (string ware in new[] { item.First, item.Second, key }) m.Do(player, new Buy(ware));
        Assert.Equal(key, p.Worn[(int)item.Slot]);
    }

    // ── the recall ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The hero stops where it is, stands for the recall's ticks and is then at its spawn point; the beginning and the end are
    /// announced, and the screen's question tells of it. A dead hero, one that recalls already and one that is rooted cannot begin.
    /// </summary>
    [Fact]
    public void ARecallBringsTheHeroHome()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        m.Refused(0, new RecallHero(), "no-hero");
        var hero = m.Hero(0, "league.garibald", Field);
        m.Do(0, new MoveHero(Field.X + 20, Field.Y));
        m.Tick(20);
        m.Forget();
        int began = m.World.Tick;
        m.Do(0, new RecallHero());
        Assert.Equal(new HeroRecalls(hero.Id, 0, began + Numbers.RecallTicks), Assert.Single(m.Seen<HeroRecalls>()));
        Assert.Equal((began + Numbers.RecallTicks, Numbers.RecallTicks), (m.Heroes.StateOf(0)!.HomeAtTick, m.Heroes.StateOf(0)!.RecallTicks));
        m.Refused(0, new RecallHero(), "recalling");
        m.Tick(15);
        var stood = hero.Cell;
        m.Tick(Numbers.RecallTicks - 17);
        Assert.Equal((stood, true, Hero.Standing.Id), (hero.Cell, hero.Recalling, hero.State));
        m.Forget();
        m.Until(() => !hero.Recalling, 5);
        Assert.Equal(began + Numbers.RecallTicks, m.World.Tick);
        Assert.Equal((HeroKit.Spawns[0], HeroOrder.None), (hero.Cell, hero.Order));
        Assert.Equal(new HeroRecalls(hero.Id, 0, 0), Assert.Single(m.Seen<HeroRecalls>()));
        Assert.Equal(0, m.Heroes.StateOf(0)!.HomeAtTick);

        m.Heroes.Root(hero, "test", 5);
        m.Refused(0, new RecallHero(), "rooted");
        m.Tick(6);
        m.Do(0, new RecallHero());
    }

    /// <summary>
    /// A hit, a root, a taunt and each of the player's other orders end a recall where the hero stands, and it is not home later; life
    /// regained does not.
    /// </summary>
    [Theory]
    [InlineData("hit")]
    [InlineData("root")]
    [InlineData("taunt")]
    [InlineData("move")]
    [InlineData("attackmove")]
    [InlineData("attack")]
    [InlineData("ability")]
    [InlineData("ward")]
    [InlineData("buy")]
    public void WhatEndsARecall(string by)
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        // beside its shop, where it can buy, and not at home
        var place = new MapPos(HeroKit.Shops[0].X, HeroKit.Shops[0].Y + 2);
        var hero = m.Hero(0, "league.garibald", place);
        var foe = m.Dummy(1, new(place.X - 3, place.Y + 3), life: 5000);
        hero.Life = 200;
        m.Do(0, new RecallHero());
        m.Tick(Numbers.HealTicks + 1);
        Assert.True(hero.Recalling && hero.Life > 200, "life regained ends no recall");
        m.Forget();
        switch (by)
        {
            case "hit": hero.Hurt(20, foe.Id, 1); break;
            case "root": m.Heroes.Root(hero, "test", 3); break;
            case "taunt": m.Heroes.TurnOn(hero, foe, "test", 3); break;
            case "move": m.Do(0, new MoveHero(place.X, place.Y + 1)); break;
            case "attackmove": m.Do(0, new AttackMoveHero(place.X, place.Y + 1)); break;
            case "attack": m.Do(0, new AttackWithHero(foe.Id.Value)); break;
            case "ability": m.Do(0, new UseAbility(place.X, place.Y)); break;
            case "ward": m.Do(0, new PlaceWard(place.X + 1, place.Y)); break;
            case "buy": m.Do(0, new Buy("league.plank")); break;
        }
        m.Tick(2);
        Assert.False(hero.Recalling);
        Assert.Equal(new HeroRecalls(hero.Id, 0, 0), Assert.Single(m.Seen<HeroRecalls>()));
        m.Tick(Numbers.RecallTicks);
        Assert.True(HexGrid.Distance(hero.Cell, HeroKit.Spawns[0]) > 1, $"home at {hero.Cell}");
    }

    /// <summary>
    /// A match saved in the middle of a recall, with a ward out, plays on as the one that was never saved: the recall ends in the
    /// same tick, the state is the same all the way, and the loaded match announces the standing ward's sight anew.
    /// </summary>
    [Fact]
    public void ASaveInTheMiddleOfARecallPlaysOn()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match(computer: true);
        var hero = m.Hero(0, "league.olympus", Field);
        m.Do(0, new PlaceWard(Field.X + 2, Field.Y));
        m.Heroes.Learn(m.Heroes.PlayerOf(0)!, hero, Level(2).Experience + 5);
        hero.Life = 100;
        m.Do(0, new RecallHero());
        m.Tick(Numbers.RecallTicks / 2);
        var again = m.Reloaded();
        Assert.True(again.Heroes.HeroOf(0)!.Recalling);
        Assert.Equal((2, Level(2).Experience + 5), (again.Heroes.PlayerOf(0)!.Level, again.Heroes.PlayerOf(0)!.Experience));
        m.Forget();
        again.Tick();
        m.Tick();
        Assert.Equal(m.Heroes.PlayerOf(0)!.Ward, Assert.Single(again.Seen<WardChanged>()).Ward);
        Assert.Empty(m.Seen<WardChanged>());
        for (int t = 1; t < 400; t++)
        {
            m.Tick();
            again.Tick();
            if (t % 20 == 0) Assert.Equal(m.World.ComputeStateHash(), again.World.ComputeStateHash());
        }
        Assert.Equal(m.World.ComputeStateHash(), again.World.ComputeStateHash());
        Assert.Equal(HeroKit.Spawns[0], again.Heroes.HeroOf(0)!.Cell);
        Assert.Equal(m.Seen<HeroRecalls>(), again.Seen<HeroRecalls>());
    }

    // ── life, experience, levels ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A hero regains a little life everywhere and much at its spawn point, up to its full life.
    /// </summary>
    [Fact]
    public void AHeroHealsAtHome()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", Field);
        hero.Life = 100;
        m.Tick(5 * Numbers.HealTicks);
        Assert.Equal(100 + 5 * Numbers.Regeneration, hero.Life);
        HeroMatch.Put(hero, new(HeroKit.Spawns[0].X + Numbers.HomeReach, HeroKit.Spawns[0].Y));
        hero.Life = 100;
        m.Tick(Numbers.HealTicks);
        Assert.Equal(100 + Numbers.Regeneration + hero.MaxLife * Numbers.HomeHealing / 100, hero.Life);
        m.Tick(100 / Numbers.HomeHealing * Numbers.HealTicks);
        Assert.Equal(hero.MaxLife, hero.Life);
        // the enemy's spawn point is no home
        HeroMatch.Put(hero, HeroKit.Spawns[1]);
        hero.Life = 100;
        m.Tick(Numbers.HealTicks);
        Assert.Equal(100 + Numbers.Regeneration, hero.Life);
    }

    /// <summary>
    /// An enemy that dies near the hero teaches it, more when the hero struck the last blow, more still when it was a hero; one of its
    /// own team, one far away and one that dies while the hero is dead teach nothing.
    /// </summary>
    [Fact]
    public void AHeroLearnsFromDyingEnemies()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", Field);
        var rival = m.Hero(1, "league.moppet", East(2));
        var p = m.Heroes.PlayerOf(0)!;
        var friend = m.Dummy(0, East(-2));
        int Learned(LaneUnit dying, EntityId by, int byPlayer)
        {
            int before = p.Experience;
            dying.Hurt(100000, by, byPlayer);
            m.Tick();
            return p.Experience - before;
        }
        Assert.Equal(Numbers.SoldierExperience, Learned(m.Dummy(1, East(Numbers.ExperienceReach)), friend.Id, 0));
        Assert.Equal(p.Experience, Assert.Single(m.Seen<ExperienceGained>()).Experience);
        Assert.Equal(Numbers.SoldierExperience * (100 + Numbers.KillExperience) / 100, Learned(m.Dummy(1, East(3)), hero.Id, 0));
        Assert.Equal(0, Learned(m.Dummy(1, East(Numbers.ExperienceReach + 1)), friend.Id, 0));
        Assert.Equal(0, Learned(m.Dummy(0, East(3)), rival.Id, 1));
        Assert.Equal(Numbers.HeroExperience, Learned(rival, friend.Id, 0));
        hero.Hurt(100000, friend.Id, 1);
        Assert.Equal(0, Learned(m.Dummy(1, East(3)), friend.Id, 0));
    }

    /// <summary>
    /// Each level has its stats on top of the champ's, its goods' and items'; the new life is there at once, the level is announced
    /// with the stats and told with the way to the next, and a dead hero of a higher level is away longer and keeps its level.
    /// </summary>
    [Fact]
    public void LevelsRaiseTheChampsStats()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", HeroKit.Shops[0]);
        var champ = Champ("league.garibald");
        var p = m.Heroes.PlayerOf(0)!;
        m.Do(0, new Buy("league.plank"));
        m.Do(0, new Buy("league.iron"));
        int plank = HeroKit.Registry.Get<LeagueGoodDef>("league.plank").Life, iron = HeroKit.Registry.Get<LeagueGoodDef>("league.iron").Damage;
        Assert.Equal((1, 0, Level(2).Experience), (m.Heroes.StateOf(0)!.Level, m.Heroes.StateOf(0)!.LevelFrom, m.Heroes.StateOf(0)!.LevelTo));
        int away = Numbers.ReturnTicks;
        Assert.Equal(away, m.Heroes.ReturnTicksOf(p));
        int last = m.Heroes.Levels[^1].Level;
        for (int n = 2; n <= last; n++)
        {
            var level = Level(n);
            m.Forget();
            int life = hero.Life, full = hero.MaxLife;
            m.Heroes.Learn(p, hero, level.Experience - p.Experience - 1);
            Assert.Equal(n - 1, p.Level);
            m.Heroes.Learn(p, hero, 1);
            m.Tick();
            Assert.Equal(new HeroLevelled(hero.Id, 0, n), Assert.Single(m.Seen<HeroLevelled>()));
            Assert.Equal(champ.Life * (100 + level.Life) / 100 + plank, hero.MaxLife);
            Assert.True(hero.Life >= life + hero.MaxLife - full);
            Assert.Equal((champ.Damage * (100 + level.Damage) / 100 + iron, champ.Armour + level.Armour), (hero.Damage, hero.Armour));
            Assert.Equal(level.Power, m.Heroes.StatsOf(p).Power);
            Assert.Equal((n, hero.MaxLife), (m.Seen<HeroStatsChanged>().Last().Level, m.Seen<HeroStatsChanged>().Last().MaxLife));
            var told = m.Heroes.StateOf(0)!;
            Assert.Equal((n, level.Experience, level.Experience, n == last ? -1 : Level(n + 1).Experience), (told.Level, told.Experience, told.LevelFrom, told.LevelTo));
            Assert.True(m.Heroes.ReturnTicksOf(p) > away);
            away = m.Heroes.ReturnTicksOf(p);
        }
        // no more levels: the experience goes on
        m.Heroes.Learn(p, hero, 1000);
        Assert.Equal(last, p.Level);
        m.Forget();
        hero.Hurt(100000, EntityId.None, 1);
        m.Tick();
        Assert.Equal(away, Assert.Single(m.Seen<HeroReturns>()).AtTick - m.World.Tick);
        m.Until(() => m.Heroes.HeroOf(0) is not null, away + 5);
        Assert.Equal((last, champ.Life * (100 + Level(last).Life) / 100 + plank), (p.Level, m.Heroes.HeroOf(0)!.Life));

        // two levels at once are both announced
        m = HeroKit.Match();
        var other = m.Hero(1, "league.moppet", Field);
        m.Forget();
        m.Heroes.Learn(m.Heroes.PlayerOf(1)!, other, Level(3).Experience);
        m.Tick();
        Assert.Equal([2, 3], m.Seen<HeroLevelled>().Select(e => e.Level));
    }

    // ── the items' effects ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The items whose own values are stats: the Turban's cooldown, the Trophy's coin, the Glasses' reach, the Crown's bit of
    /// everything (the sums of all items: <see cref="HeroTests.AnItemHasItsGoodsStatsAndMore"/>).
    /// </summary>
    [Fact]
    public void TheStatItemsWork()
    {
        if (!HeroKit.Available) return;
        LeagueGoodDef Good(string key) => HeroKit.Registry.Get<LeagueGoodDef>(key);
        LeagueItemDef Item(string key) => HeroKit.Registry.Get<LeagueItemDef>(key);
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.olympus", HeroKit.Shops[0]);
        var champ = Champ("league.olympus");
        var p = m.Heroes.PlayerOf(0)!;
        Wear(m, 0, "league.turban");
        Assert.Equal(champ.Cooldown * (100 - Good("league.coal").Haste - Item("league.turban").Haste) / 100, m.Heroes.CooldownOf(p));
        Wear(m, 0, "league.glasses");
        Assert.Equal(champ.Range + Item("league.glasses").Range, hero.Range);
        Wear(m, 0, "league.trophy");
        int coin = p.Coin;
        m.Dummy(1, Field, life: 1).Hurt(5, hero.Id, 0);
        m.Tick();
        Assert.Equal(Numbers.SoldierCoin * (100 + Good("league.gold").Bounty + Item("league.trophy").Bounty) / 100, p.Coin - coin, 1.0);   // and a tick's trickle
        Wear(m, 0, "league.crown");
        var (crown, stats) = (Item("league.crown"), m.Heroes.StatsOf(p));
        Assert.All(new[] { crown.Life, crown.Armour, crown.Damage, crown.Speed, crown.Haste, crown.Power }, v => Assert.True(v > 0));
        Assert.Equal(champ.Life + crown.Life + Good("league.plank").Life, stats.Life);
        Assert.Equal(crown.Price, HeroKit.Registry.Entries(LeagueNames.ItemKind).Max(e => e.As<LeagueItemDef>().Price));
    }

    /// <summary>
    /// The Hippie glasses add to what the wearer regains anywhere; the Skull gives back a share of what a hit does after the
    /// target's armour.
    /// </summary>
    [Fact]
    public void TheHippieGlassesAndTheSkullGiveLifeBack()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", Field);
        Wear(m, 0, "league.hippieGlasses");
        HeroMatch.Put(hero, Field);
        hero.Life = 100;
        m.Tick(3 * Numbers.HealTicks);
        Assert.Equal(100 + 3 * (Numbers.Regeneration + Effect("league.effect.regenerate").Amount), hero.Life);

        Wear(m, 0, "league.skull");
        HeroMatch.Put(hero, Field);
        var foe = m.Dummy(1, East(1), life: 5000, armour: 25);
        hero.Life = 100;
        m.Do(0, new AttackWithHero(foe.Id.Value));
        m.Forget();
        int before = 0;
        m.Until(() =>
        {
            if (m.Seen<HeroStruck>().Any()) return true;
            before = hero.Life;
            return false;
        }, 60);
        int regained = m.World.Tick % Numbers.HealTicks == 0 ? m.Heroes.StatsOf(m.Heroes.PlayerOf(0)!).Regeneration : 0;
        m.Until(() => foe.Life < foe.MaxLife, 3);
        Assert.Equal((5000 - foe.Life) * Effect("league.effect.leech").Amount / 100, hero.Life - before - regained);
    }

    /// <summary>
    /// The Flower heals the wearer's soldiers around him and nobody else, the red one the wearer too.
    /// </summary>
    [Fact]
    public void TheFlowersHealAround()
    {
        if (!HeroKit.Available) return;
        foreach (var (item, key) in new[] { ("league.flower", "league.effect.flower"), ("league.redFlower", "league.effect.redFlower") })
        {
            var effect = Effect(key);
            var m = HeroKit.Match();
            var hero = m.Hero(0, "league.garibald", Field);
            Wear(m, 0, item);
            HeroMatch.Put(hero, Field);
            LaneUnit near = m.Dummy(0, East(effect.Radius)), far = m.Dummy(0, East(effect.Radius + 1)), foe = m.Dummy(1, East(-2));
            foreach (var unit in new[] { hero, near, far, foe }) unit.Life = 50;
            m.Tick(2 * Numbers.HealTicks);
            Assert.Equal((50 + 2 * effect.Amount, 50, 50), (near.Life, far.Life, foe.Life));
            Assert.Equal(50 + 2 * (Numbers.Regeneration + (effect.Self ? effect.Amount : 0)), hero.Life);
            Assert.Equal(item == "league.redFlower", effect.Self);
        }
    }

    /// <summary>
    /// The Orb widens the numbers of every champ's ability by its cells and changes nothing else of them, nor the definition.
    /// </summary>
    [Fact]
    public void TheOrbWidensTheAbility()
    {
        if (!HeroKit.Available) return;
        foreach (var e in HeroKit.Registry.Entries(LeagueNames.ChampKind))
        {
            string key = e.As<LeagueChampDef>().Ability;
            var def = HeroKit.Registry.Get<LeagueAbilityDef>(key);
            int radius = def.Radius;
            var m = HeroKit.Match();
            Assert.Same(def, m.Heroes.AbilityOf(key, 0));
            m.Hero(0, e.Key, HeroKit.Shops[0]);
            Assert.Same(def, m.Heroes.AbilityOf(key, 0));
            Wear(m, 0, "league.orb");
            var wide = m.Heroes.AbilityOf(key, 0);
            Assert.Equal(radius + Effect("league.effect.widen").Amount, wide.Radius);
            Assert.Equal((def.Piece, def.Range, def.Ticks, def.Damage, def.Armour, def.Speed, def.Root), (wide.Piece, wide.Range, wide.Ticks, wide.Damage, wide.Armour, wide.Speed, wide.Root));
            Assert.Equal(radius, HeroKit.Registry.Get<LeagueAbilityDef>(key).Radius);
        }
    }

    /// <summary>
    /// With the Orb a Thunderbolt hits an enemy that stands outside its own area.
    /// </summary>
    [Fact]
    public void AnAbilityCastWithTheOrbHitsAWiderArea()
    {
        if (!HeroKit.Available) return;
        var bolt = HeroKit.Registry.Get<LeagueAbilityDef>("league.ability.thunderbolt");
        foreach (bool orb in new[] { false, true })
        {
            var m = HeroKit.Match();
            var hero = m.Hero(0, "league.olympus", Field);
            if (orb) Wear(m, 0, "league.orb");
            HeroMatch.Put(hero, Field);
            var foe = m.Dummy(1, East(4 + bolt.Radius + Effect("league.effect.widen").Amount), life: 5000);
            m.Do(0, new UseAbility(Field.X + 4, Field.Y));
            m.Tick(bolt.Ticks + 2);
            Assert.Equal(orb, foe.Life < foe.MaxLife);
        }
    }

    // ── sight ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The Lamp's wearer explores farther around itself as it walks.
    /// </summary>
    [Fact]
    public void TheLampShowsMore()
    {
        if (!HeroKit.Available) return;
        foreach (bool lamp in new[] { false, true })
        {
            var m = HeroKit.Match();
            var hero = m.Hero(0, "league.garibald", Field);
            if (lamp) Wear(m, 0, "league.lamp");
            HeroMatch.Put(hero, Field);
            m.Tick(2);
            var map = m.World.System<MapSystem>();
            Assert.True(map.IsExplored(East(Numbers.Explore), 0));
            Assert.Equal(lamp, map.IsExplored(East(Numbers.Explore + Effect("league.effect.farSight").Amount), 0));
        }
    }

    /// <summary>
    /// The screen's part of a ward's sight: the cells around it are shown while it stands, beside what the player has explored, and
    /// hidden again when it goes; an old ward's going changes nothing of a new one's.
    /// </summary>
    [Fact]
    public void AWardsLightGoesWithIt()
    {
        var light = new WardLight();
        EntityId first = new(5), second = new(6);
        Assert.False(light.Lights(10, 10));
        light.Change(new WardChanged(first, 0, new(10, 10), true), 9);
        Assert.True(light.Lights(10, 10) && light.Lights(19, 10));
        Assert.False(light.Lights(20, 10));
        light.Change(new WardChanged(second, 0, new(40, 10), true), 9);
        light.Change(new WardChanged(first, 0, new(10, 10), false), 9);
        Assert.True(light.Lights(40, 10) && !light.Lights(10, 10));
        var sight = new WardSight(new ExploredWest(), light);
        Assert.True(sight.IsExplored(3, 10) && sight.IsExplored(40, 10) && !sight.IsExplored(60, 10));
        Assert.True(sight.Follows(0) && !sight.Follows(1));
        light.Change(new WardChanged(second, 0, new(40, 10), false), 9);
        Assert.False(light.Lights(40, 10));
        Assert.True(sight.IsExplored(3, 10) && !sight.IsExplored(40, 10));
    }

    // player 0, who has explored the first five columns
    sealed class ExploredWest : IExplorationSource
    {
        public bool IsExplored(int x, int y) => x < 5;

        public bool Follows(int player) => player == 0;
    }

    // ── multi-kills ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// One against one: a hero that kills its rival again soon after its return is called for a double and a triple kill; one that
    /// takes longer than the window begins anew.
    /// </summary>
    [Fact]
    public void KillingTheReturnedHeroAgainIsADoubleKill()
    {
        var said = new List<string>();
        var a = new Announcer(0, 0, said.Add) { MultiKillTicks = 300 };
        EntityId mine = new(31), theirs = new(32);
        a.Hear(new HeroSpawned(mine, 0, "x"), 1);
        a.Hear(new HeroSpawned(theirs, 1, "x"), 1);
        // the tick of each kill, how long the dead one is away, the line
        foreach (var (tick, away, line) in new[]
                 {
                     (1000, 100, Announcer.FirstBlood), (1000 + 100 + 300, 320, Announcer.DoubleKill), (1400 + 320 + 300, 320, Announcer.TripleKill),
                     (2020 + 320 + 301, 320, Announcer.YouSlew),
                 })
        {
            said.Clear();
            a.Hear(new LaneUnitDied(theirs, 1, true, mine, 0, new(1, 1)), tick);
            a.Hear(new HeroReturns(1, tick + away), tick);
            Assert.Equal(line, Assert.Single(said));
        }
    }
}
