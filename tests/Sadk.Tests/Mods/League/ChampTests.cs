using System.Text.RegularExpressions;
using Core.Game.Settlers;
using League;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The eight champs of round two (src/Mods/League/defs/more-champs.xml, Heroes/Abilities): each ability's effect and its end, a save
/// in the middle of each, and the computer's hero using each.
/// </summary>
public sealed partial class ChampTests
{
    public static readonly string[] New =
        ["league.mchammer", "league.severin", "league.sakhmet", "league.hatschepsut", "league.miner", "league.kostas", "league.theofanos", "league.mcdoyle"];

    public static TheoryData<string> Champs => new(New);

    static readonly MapPos Field = HeroKit.Field;

    static MapPos East(int cells) => new(Field.X + cells, Field.Y);

    static LeagueChampDef Champ(string key) => HeroKit.Registry.Get<LeagueChampDef>(key);

    static LeagueAbilityDef AbilityOf(string champ) => HeroKit.Registry.Get<LeagueAbilityDef>(Champ(champ).Ability);

    static WaveSoldier Soldier(HeroMatch m, int team, MapPos cell, string kind = "league.close", int life = 0)
    {
        var s = m.World.System<LaneSystem>().SpawnSoldier(team, m.World.Registry!.Get(LaneNames.SoldierKind, kind), cell)!;
        if (life > 0) s.Life = s.MaxLife = life;
        return s;
    }

    static void Use(HeroMatch m, int player, MapPos cell, EntityId? target = null) => m.Do(player, new UseAbility(cell.X, cell.Y, target?.Value ?? 0));

    static LaneSystem Lane(HeroMatch m) => m.World.System<LaneSystem>();

    // a cell beside the enemy tower's site, on the side of team 0
    static MapPos BesideTower(HeroMatch m)
    {
        var tower = Lane(m).Tower(1)!;
        return HexGrid.Spiral(tower.Cell, 6).First(c => Lane(m).IsWalkable(c) && new HeroTarget(null, tower, tower.Cell).Distance(c) == 1);
    }

    /// <summary>
    /// Eleven champs, the first three first, each with a figure and an ability whose piece is registered.
    /// </summary>
    [Fact]
    public void ThereAreElevenChamps()
    {
        if (!HeroKit.Available) return;
        var champs = HeroKit.Registry.Entries(LeagueNames.ChampKind);
        Assert.Equal(["league.garibald", "league.olympus", "league.moppet", .. New], champs.Select(e => e.Key));
        Assert.Equal(11, champs.Select(e => ((LeagueChampDef)e.Definition).Figure).Distinct().Count());
        var world = HeroKit.Match().World;
        foreach (var e in champs)
            Assert.True(world.Named.TryGet<IHeroAbility>(HeroNames.Abilities, HeroKit.Registry.Get<LeagueAbilityDef>(((LeagueChampDef)e.Definition).Ability).Piece, out _), e.Key);
    }

    /// <summary>
    /// What an ability refuses has a text in both languages.
    /// </summary>
    [Fact]
    public void EveryRefusalOfAnAbilityHasAText()
    {
        var codes = Directory.EnumerateFiles(Path.Combine(HeroKit.ModFolder, "Heroes", "Abilities"), "*.cs")
            .SelectMany(File.ReadLines).Where(l => l.Contains(" null")).SelectMany(l => Code().Matches(l)).Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Contains("no-tower", codes);
        Assert.Contains("unhurt", codes);
        foreach (string language in new[] { "en", "de" })
        {
            var keys = File.ReadLines(Path.Combine(HeroKit.ModFolder, "assets", "game", "language", language, "league.txt")).Select(l => l.Split('\t')[0]).ToHashSet();
            Assert.All(codes, c => Assert.Contains($"!league.refused.{c}", keys));
        }
    }

    [GeneratedRegex("\"([a-z]+(?:-[a-z]+)*)\"")]
    private static partial Regex Code();

    /// <summary>
    /// Mighty battle: the enemy's soldiers around leave the unit beside them and go for him; a far one does not. He takes less while it
    /// lasts, and at its end they fight what is nearest again.
    /// </summary>
    [Fact]
    public void MightyBattleDrawsTheSoldiersOntoHim()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.mchammer", Field);
        var def = AbilityOf("league.mchammer");
        m.Refused(0, new UseAbility(Field.X, Field.Y), "no-soldiers");
        var bait = m.Dummy(0, East(5), life: 5000);
        var soldiers = new[] { Soldier(m, 1, East(6), life: 5000), Soldier(m, 1, new(Field.X + 5, Field.Y + 1), "league.bow", life: 5000) };
        var far = Soldier(m, 1, East(9), life: 5000);
        far.RootedUntilTick = 100000;
        m.Tick(3);
        Assert.All(soldiers, s => Assert.Equal(bait.Id, s.Target));
        m.Forget();
        Use(m, 0, Field);
        int until = m.World.Tick + def.Ticks, armour = Champ("league.mchammer").Armour;
        Assert.Equal(armour + def.Armour, hero.Armour);
        Assert.All(soldiers.Select(s => s.Id).Append(hero.Id), id => Assert.Contains(m.Seen<LaneUnitAffected>(), e => e.Unit == id && e.UntilTick == until));
        Assert.DoesNotContain(m.Seen<LaneUnitAffected>(), e => e.Unit == far.Id);
        m.Tick(soldiers.Max(s => s.AttackTicks) + 1);   // the blow under way is struck first
        Assert.All(soldiers, s => Assert.Equal(hero.Id, s.Target));
        Assert.Equal(bait.Id, far.Target);
        m.Until(() => hero.Life < hero.MaxLife, def.Ticks);
        m.Until(() => m.World.Tick >= until, def.Ticks);
        Assert.Equal(armour, hero.Armour);
        // nearer to the bait again, they turn back to it
        hero.PutAt(new(Field.X, Field.Y + 9));
        hero.RootedUntilTick = m.World.Tick + 100;
        m.Tick(30);
        Assert.All(soldiers, s => Assert.Equal(bait.Id, s.Target));
    }

    /// <summary>
    /// Bandits: three soldiers of his team beside him in their own look; idle they wait for him; at the end of their time they are gone
    /// without a death.
    /// </summary>
    [Fact]
    public void BanditsFightAtHisSideAndLeave()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.severin", Field);
        var def = AbilityOf("league.severin");
        m.Forget();
        Use(m, 0, Field);
        var bandits = Lane(m).UnitsNear(Field, 2).OfType<WaveSoldier>().ToList();
        Assert.Equal(def.Count, bandits.Count);
        Assert.Equal(def.Count, bandits.Select(b => b.Cell).Distinct().Count());
        Assert.All(bandits, b => Assert.Equal((0, "league.bandit", "league.bandit"), (b.Team, b.Look!.Key, b.Definition!.Key)));
        Assert.All(bandits, b => Assert.Contains(m.Seen<LaneUnitAffected>(), e => e.Unit == b.Id && e.UntilTick == m.World.Tick + def.Ticks));
        m.Tick(80);
        Assert.All(bandits, b => Assert.InRange(HexGrid.Distance(b.Cell, hero.Cell), 0, def.Radius + 2));
        var foe = m.Dummy(1, new(bandits[0].Cell.X + 4, bandits[0].Cell.Y));
        m.Tick(def.Ticks - 81);
        Assert.True(foe.Life < foe.MaxLife);
        Assert.Contains(m.Seen<LaneUnitLifeChanged>(), e => e.Unit == foe.Id && bandits.Any(b => b.Id == e.By));
        Assert.All(bandits, b => Assert.NotNull(m.World.Settler(b.Id)));
        m.Tick(1);
        Assert.All(bandits, b => Assert.Null(m.World.Settler(b.Id)));
        Assert.DoesNotContain(m.Seen<LaneUnitDied>(), e => bandits.Any(b => b.Id == e.Unit));
    }

    /// <summary>
    /// Bandits called in the middle of the lane walk on towards the enemy, not back to where a wave starts, and wait before him.
    /// </summary>
    [Fact]
    public void BanditsGoOnFromWhereTheyAreCalled()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match(computer: true);
        var middle = Lane(m).LanePoints[2];
        var hero = m.Hero(0, "league.severin", middle);
        Use(m, 0, middle);
        var bandits = Lane(m).UnitsNear(middle, 2).OfType<WaveSoldier>().ToList();
        Assert.Equal(3, bandits.Count);
        m.Tick(60);
        Assert.All(bandits, b => Assert.InRange(b.Cell.X, hero.Cell.X + 2, hero.Cell.X + AbilityOf("league.severin").Radius + 2));
    }

    /// <summary>
    /// Pounce: only at an enemy in range; she stands beside it at once, also out of a walk, her first hit counts double and the next
    /// does not; a leap without a hit in time is lost.
    /// </summary>
    [Fact]
    public void PounceLeapsAndItsFirstHitCountsDouble()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.sakhmet", Field);
        var def = AbilityOf("league.sakhmet");
        var champ = Champ("league.sakhmet");
        m.Refused(0, new UseAbility(Field.X + 3, Field.Y), "no-target");
        m.Dummy(0, East(3));
        var out_ = m.Dummy(1, East(def.Range + 2));
        m.Refused(0, new UseAbility(out_.Cell.X, out_.Cell.Y, out_.Id.Value), "too-far");
        var foe = m.Dummy(1, East(def.Range));
        hero.RootedUntilTick = m.World.Tick + 1;
        m.Refused(0, new UseAbility(foe.Cell.X, foe.Cell.Y), "rooted");
        m.Tick(2);
        m.Do(0, new MoveHero(Field.X, Field.Y + 6));
        m.Tick(4);
        m.Forget();
        Use(m, 0, new(foe.Cell.X - 1, foe.Cell.Y));   // near the enemy is enough
        Assert.Equal(LaneSystem.Room, HexGrid.Distance(hero.FinePos, foe.FinePos));
        Assert.Equal((foe.Id, foe.Cell), m.Seen<AbilityUsed>().Select(e => (e.Target, e.Cell)).Single());
        m.Until(() => foe.Life < foe.MaxLife, 5);
        Assert.Equal(500 - champ.Damage * (100 + def.Strike) / 100, foe.Life);
        m.Until(() => m.Seen<LaneUnitLifeChanged>().Count() == 2, 20);
        Assert.Equal(500 - champ.Damage * (200 + def.Strike) / 100, foe.Life);

        m.Heroes.PlayerOf(0)!.AbilityReadyAtTick = 0;
        Use(m, 0, foe.Cell, foe.Id);
        m.Do(0, new MoveHero(hero.Cell.X, hero.Cell.Y));
        m.Tick(def.Ticks + 1);
        int life = foe.Life;
        m.Do(0, new AttackWithHero(foe.Id.Value));
        m.Until(() => foe.Life < life, 20);
        Assert.Equal(life - champ.Damage, foe.Life);
    }

    /// <summary>
    /// A match saved in the tick of a leap out of a walk goes on alike: she stands off the cell's middle, with the double hit to come.
    /// </summary>
    [Fact]
    public void ASaveRightAfterTheLeapGoesOnAlike()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        m.Hero(0, "league.sakhmet", Field);
        var foe = m.Dummy(1, East(5), life: 5000);
        m.Do(0, new MoveHero(Field.X, Field.Y + 6));
        m.Tick(3);
        Use(m, 0, foe.Cell);
        var again = m.Reloaded();
        for (int t = 0; t < 60; t++)
        {
            m.Tick();
            again.Tick();
            Assert.Equal(m.World.ComputeStateHash(), again.World.ComputeStateHash());
        }
        Assert.True(foe.Life < foe.MaxLife);
    }

    /// <summary>
    /// Sunbeam: after its delay on ONE enemy unit at the cell or beside it, a hero before a soldier; never on a building.
    /// </summary>
    [Fact]
    public void ASunbeamStrikesOneUnit()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.hatschepsut", Field);
        var def = AbilityOf("league.hatschepsut");
        m.Refused(0, new UseAbility(Field.X + def.Range + 1, Field.Y), "too-far");
        // two enemies within the beam's reach of the aimed cell: the one on it is struck, the one beside it not
        var hit = new[] { m.Dummy(1, East(def.Range)) };
        var clear = new[] { m.Dummy(1, East(def.Range + 1)), m.Dummy(1, East(def.Range + 2)), m.Dummy(0, East(def.Range)) };
        Use(m, 0, East(def.Range));
        Assert.Equal(def.Ticks, m.Until(() => hit[0].Life < hit[0].MaxLife, 40));
        Assert.All(hit, u => Assert.Equal(500 - def.Damage, u.Life));
        Assert.All(clear, u => Assert.Equal(500, u.Life));
        Assert.All(m.Seen<LaneUnitLifeChanged>().Where(e => hit.Any(u => u.Id == e.Unit)), e => Assert.Equal(hero.Id, e.By));

        var tower = Lane(m).Tower(1)!;
        int life = Lane(m).LifeOf(tower.Id).Life;
        HeroMatch.Put(hero, BesideTower(m));
        m.Heroes.PlayerOf(0)!.AbilityReadyAtTick = 0;
        Use(m, 0, tower.Cell);
        m.Tick(def.Ticks);
        Assert.Equal(life, Lane(m).LifeOf(tower.Id).Life);
    }

    /// <summary>
    /// No cast takes a building down from full life: however strong an ability has grown, one use takes at most the lane's
    /// share of the building's full life (the Miner's charge and the Thunderbolt, made ten times as strong here).
    /// </summary>
    [Theory]
    [InlineData("league.miner")]
    [InlineData("league.olympus")]
    public void NoCastTakesATowerDownFromFullLife(string champ)
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, champ, Field);
        var tower = Lane(m).Tower(1)!;
        int full = Lane(m).LifeOf(tower.Id).MaxLife, share = Lane(m).Numbers.AbilityShare;
        Assert.InRange(share, 1, 99);
        HeroMatch.Put(hero, BesideTower(m));
        Assert.True(Lane(m).HurtBuildingByAbility(tower.Id, full * 10, hero.Id, 0));
        Assert.Equal(full - full * share / 100, Lane(m).LifeOf(tower.Id).Life);
        // the hero's own cast goes the same way
        m.Heroes.PlayerOf(0)!.AbilityReadyAtTick = 0;
        int before = Lane(m).LifeOf(tower.Id).Life;
        Use(m, 0, tower.Cell);
        m.Tick(AbilityOf(champ).Ticks + 2);
        Assert.InRange(before - Lane(m).LifeOf(tower.Id).Life, 0, full * share / 100);
    }

    /// <summary>
    /// Undermine: only beside the enemy's tower; the charge goes off at its end, also when he has walked off; the headquarters after
    /// the tower, never his own buildings.
    /// </summary>
    [Fact]
    public void UndermineBlowsUpTheBuildingHeStandsBeside()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.miner", Field);
        var def = AbilityOf("league.miner");
        m.Refused(0, new UseAbility(Field.X, Field.Y), "no-building");
        var own = Lane(m).Tower(0)!;
        HeroMatch.Put(hero, HexGrid.Spiral(own.Cell, 6).First(c => Lane(m).IsWalkable(c) && own.FootprintCells.Min(f => HexGrid.Distance(f, c)) == 1));
        m.Refused(0, new UseAbility(own.Cell.X, own.Cell.Y), "no-building");
        var tower = Lane(m).Tower(1)!;
        int life = Lane(m).LifeOf(tower.Id).Life;
        HeroMatch.Put(hero, BesideTower(m));
        m.Forget();
        Use(m, 0, hero.Cell);
        Assert.Equal((tower.Id, tower.Cell), m.Seen<AbilityUsed>().Select(e => (e.Target, e.Cell)).Single());
        HeroMatch.Put(hero, Field);
        m.Tick(def.Ticks - 1);
        Assert.Equal(life, Lane(m).LifeOf(tower.Id).Life);
        m.Tick();
        // the charge's damage, at most the lane's share of the tower's full life
        int most = Lane(m).LifeOf(tower.Id).MaxLife * Lane(m).Numbers.AbilityShare / 100;
        Assert.Equal(life - Math.Min(def.Damage, most), Lane(m).LifeOf(tower.Id).Life);
        Assert.Contains(m.Seen<LaneBuildingHit>(), e => e.Building == tower.Id && e.By == hero.Id);

        Lane(m).HurtBuilding(tower.Id, 100000, hero.Id, 0);
        m.Tick(2);
        var hq = Lane(m).Headquarters(1)!;
        HeroMatch.Put(hero, HexGrid.Spiral(hq.Cell, 8).First(c => Lane(m).IsWalkable(c) && hq.FootprintCells.Min(f => HexGrid.Distance(f, c)) == 1));
        m.Heroes.PlayerOf(0)!.AbilityReadyAtTick = 0;
        life = Lane(m).LifeOf(hq.Id).Life;
        Use(m, 0, hero.Cell);
        m.Tick(def.Ticks);
        Assert.Equal(life - Math.Min(def.Damage, Lane(m).LifeOf(hq.Id).MaxLife * Lane(m).Numbers.AbilityShare / 100), Lane(m).LifeOf(hq.Id).Life);
    }

    /// <summary>
    /// Mend: the hurt of his team around him and himself, nobody above the full life; not when nobody is hurt.
    /// </summary>
    [Fact]
    public void MendHealsTheTeamAround()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.kostas", Field);
        var def = AbilityOf("league.kostas");
        LaneUnit friend = m.Dummy(0, East(2)), scratched = m.Dummy(0, East(3)), far = m.Dummy(0, East(def.Radius + 1)), foe = m.Dummy(1, East(1));
        m.Refused(0, new UseAbility(Field.X, Field.Y), "unhurt");
        foreach (var u in new[] { friend, far, foe }) u.Life = 100;
        scratched.Life = 490;
        hero.Life = 50;
        m.Forget();
        Use(m, 0, Field);
        Assert.Equal((100 + def.Heal, 500, 100, 100, 50 + def.Heal), (friend.Life, scratched.Life, far.Life, foe.Life, hero.Life));
        Assert.Equal(3, m.Seen<LaneUnitLifeChanged>().Count());
        Assert.Equal([hero.Id, friend.Id, scratched.Id], m.Seen<LaneUnitAffected>().Select(e => e.Unit));
    }

    /// <summary>
    /// Blessing: near the enemy's tower alone; its shots land on his team's units and take nothing until it ends, then they do again. An
    /// enemy hero's hit still hurts.
    /// </summary>
    [Fact]
    public void BlessingKeepsTheTowersShotsOff()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.theofanos", Field);
        var def = AbilityOf("league.theofanos");
        m.Refused(0, new UseAbility(Field.X, Field.Y), "no-tower");
        var tower = Lane(m).Tower(1)!;
        var beside = BesideTower(m);
        HeroMatch.Put(hero, beside);
        var friend = m.Dummy(0, HexGrid.Neighbours(beside).First(Lane(m).IsWalkable), life: 100000);
        m.Until(() => friend.Life < friend.MaxLife, 80);
        m.Forget();
        Use(m, 0, beside);
        int life = friend.Life, until = m.World.Tick + def.Ticks;
        Assert.Contains(m.Seen<LaneUnitAffected>(), e => e.Unit == friend.Id && e.UntilTick == until);
        Assert.Contains(m.Seen<LaneUnitAffected>(), e => e.Unit == hero.Id && e.UntilTick == until);
        m.Until(() => m.World.Tick >= until - 1, def.Ticks);
        Assert.True(m.Seen<ProjectileEnded>().Count() >= 2);
        Assert.All(m.Seen<ProjectileEnded>(), e => Assert.False(e.Hit));
        Assert.Equal(life, friend.Life);
        friend.Hurt(10, EntityId.None, 1);
        Assert.Equal(life - 10, friend.Life);
        m.Until(() => m.Seen<LaneUnitLifeChanged>().Any(e => e.Unit == friend.Id && e.By == tower.Id), 60);
    }

    /// <summary>
    /// Arms deal: the soldiers around strike harder and wear more, a kill brings more coin; all of it exactly gone at its end.
    /// </summary>
    [Fact]
    public void ArmsDealStrengthensTheSoldiersAndPays()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        m.Hero(0, "league.mcdoyle", Field);
        var def = AbilityOf("league.mcdoyle");
        m.Refused(0, new UseAbility(Field.X, Field.Y), "no-soldiers");
        var soldier = Soldier(m, 0, East(2));
        var far = Soldier(m, 0, East(def.Radius + 1));
        foreach (var s in new[] { soldier, far }) s.RootedUntilTick = 100000;
        (int damage, int armour) = (soldier.Damage, soldier.Armour);
        Use(m, 0, Field);
        Assert.Equal((damage + damage * def.Strike / 100, armour + def.Armour), (soldier.Damage, soldier.Armour));
        Assert.Equal((damage, armour), (far.Damage, far.Armour));
        // the blow itself varies by the lane's spread to either side
        int strong = damage + damage * def.Strike / 100, spread = Lane(m).Numbers.BlowSpread;
        Assert.InRange(Kill(), strong * (100 - spread) / 100, strong * (100 + spread) / 100);
        m.Tick(def.Ticks);
        Assert.Equal((damage, armour), (soldier.Damage, soldier.Armour));
        Assert.Equal(0, m.Heroes.LentBounty(m.Heroes.PlayerOf(0)!));
        int plain = Coin();
        Assert.Equal(m.Heroes.Numbers.SoldierCoin, plain);

        // the damage of the soldier's first blow at a victim, and the coin of a kill of the hero's as it is dealt
        int Kill()
        {
            Assert.Equal(m.Heroes.Numbers.SoldierCoin * (100 + def.Bounty) / 100, Coin());
            var victim = m.Dummy(1, East(3), life: 10000);
            soldier.RootedUntilTick = 0;
            m.Until(() => victim.Life < victim.MaxLife, 40);
            int taken = victim.MaxLife - victim.Life;
            victim.Remove();
            return taken;
        }

        int Coin()
        {
            var p = m.Heroes.PlayerOf(0)!;
            var victim = m.Dummy(1, new(Field.X, Field.Y + 9), life: 1);
            int before = p.Coin, ticks = m.World.Tick;
            victim.Hurt(10, p.Hero, 0);
            m.Tick();
            return p.Coin - before - (m.World.Tick % m.Heroes.Numbers.TrickleTicks == 0 ? m.Heroes.Numbers.TrickleCoin : 0);
        }
    }

    /// <summary>
    /// A save in the middle of each ability: the loaded match goes on tick for tick as the unbroken one, past the effect's end.
    /// </summary>
    [Theory]
    [MemberData(nameof(Champs))]
    public void ASaveInTheMiddleOfAnAbilityGoesOnAlike(string champ)
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var tower = Lane(m).Tower(1);
        m.Tick();
        var at = BesideTower(m);
        var hero = m.Hero(0, champ, at);
        var near = HexGrid.Spiral(at, 3).Where(c => c != at && Lane(m).IsWalkable(c)).ToList();
        var friend = Soldier(m, 0, near[0], life: 2000);
        friend.Life = 900;
        foreach (var c in near.Skip(3).Take(3)) Soldier(m, 1, c, life: 2000);
        m.Tick(5);
        m.Forget();
        Use(m, 0, near[3]);
        m.Tick(3);
        var again = m.Reloaded();
        int past = AbilityOf(champ).Ticks + 60;
        for (int t = 0; t < past; t++)
        {
            m.Tick();
            again.Tick();
            if (t % 5 == 0) Assert.Equal(m.World.ComputeStateHash(), again.World.ComputeStateHash());
        }
        Assert.Equal(m.World.ComputeStateHash(), again.World.ComputeStateHash());
        Assert.Single(m.Seen<AbilityUsed>());
        Assert.NotNull(tower ?? Lane(m).Tower(1));
        Assert.NotEqual(EntityId.None, hero.Id);
    }

    /// <summary>
    /// The computer's hero uses each ability by itself, in the fight its wave leads at the enemy's tower.
    /// </summary>
    [Theory]
    [MemberData(nameof(Champs))]
    public void TheComputersHeroUsesIt(string champ)
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match(computer: true);
        var hero = m.Hero(1, champ, Field);
        var tower = Lane(m).Tower(0)!;
        HeroMatch.Put(hero, HexGrid.Spiral(tower.Cell, 12).First(c => Lane(m).IsWalkable(c) && HexGrid.Distance(c, tower.Cell) == 8));
        for (int i = 0; i < 3; i++) Soldier(m, 1, new(hero.Cell.X + 1, hero.Cell.Y + i));
        if (champ != "league.miner")
            for (int i = 0; i < 3; i++) Soldier(m, 0, new(hero.Cell.X - 4, hero.Cell.Y + i));
        m.Until(() => m.Seen<AbilityUsed>().Any(e => e.Player == 1), 900);
        Assert.Equal(Champ(champ).Ability, m.Seen<AbilityUsed>().First(e => e.Player == 1).Ability);
    }
}
