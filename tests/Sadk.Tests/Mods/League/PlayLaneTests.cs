using Core.Game.Settlers;
using League;
using Sadk.Engine.Simulation;
using Xunit;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The rules that bring a match on the lane to its end (src/Mods/League/Lane): waves that stop growing, soldiers for a slain hero and a
/// fallen tower, buildings that crumble, a tower that shoots the weaker the less of it stands, soldiers that go for it under its shots.
/// </summary>
public sealed class PlayLaneTests
{
    static LeagueLaneDef Numbers => HeroKit.Registry.Get<LeagueLaneDef>(LaneNames.Lane);

    static (HeroMatch Match, LaneSystem Lane) Match()
    {
        var m = HeroKit.Match();
        m.Tick();
        return (m, m.World.System<LaneSystem>());
    }

    // the wave a team sends now, and out of the world again
    static List<WaveSoldier> Wave(HeroMatch m, LaneSystem lane, int team)
    {
        var before = lane.UnitsNear(HeroKit.Field, 1000).ToHashSet();
        lane.SendWave(team);
        var wave = lane.UnitsNear(HeroKit.Field, 1000).Where(u => !before.Contains(u)).Cast<WaveSoldier>().ToList();
        foreach (var s in wave) s.Remove();
        return wave;
    }

    /// <summary>
    /// Each wave is stronger than the last until the one that grows no more; the heroes' levels go on past that.
    /// </summary>
    [Fact]
    public void TheWavesStopGrowing()
    {
        if (!HeroKit.Available) return;
        var (m, lane) = Match();
        int LifeAt(int wave)
        {
            lane.Wave = wave;
            return Wave(m, lane, 0)[0].MaxLife;
        }
        Assert.True(Numbers.GrowingWaves > 5);
        Assert.True(LifeAt(1) < LifeAt(2) && LifeAt(Numbers.GrowingWaves - 1) < LifeAt(Numbers.GrowingWaves));
        Assert.Equal(LifeAt(Numbers.GrowingWaves), LifeAt(Numbers.GrowingWaves + 50));
        Assert.Equal(100 + Numbers.WaveGrowth * (Numbers.GrowingWaves - 1), lane.WaveGrown);
        Assert.Equal(10, m.Heroes.Levels[^1].Level);
    }

    /// <summary>
    /// The enemy's hero slain: one wave has more soldiers, the next none; his tower fallen: every wave has.
    /// </summary>
    [Fact]
    public void ASlainHeroAndAFallenTowerSendMoreSoldiers()
    {
        if (!HeroKit.Available) return;
        var (m, lane) = Match();
        int usual = Wave(m, lane, 0).Count;
        var hero = m.Hero(1, "league.garibald", HeroKit.Field);
        hero.Hurt(100000, EntityId.None, 0);
        m.Tick();
        var again = m.Reloaded();
        foreach (var match in new[] { m, again })
        {
            var its = match.World.System<LaneSystem>();
            Assert.Equal(usual, Wave(match, its, 1).Count);
            var more = Wave(match, its, 0);
            Assert.Equal(usual + Numbers.HeroSoldiers, more.Count);
            Assert.Equal(usual - 1 + Numbers.HeroSoldiers, more.Count(s => s.Range == 1));
            Assert.Equal(usual, Wave(match, its, 0).Count);
        }
        lane.HurtBuilding(lane.Tower(1)!.Id, 100000, EntityId.None, 0);
        m.Tick();
        Assert.Equal(usual + Numbers.TowerSoldiers, Wave(m, lane, 0).Count);
        Assert.Equal(usual + Numbers.TowerSoldiers, Wave(m, lane, 0).Count);
        Assert.Equal(usual, Wave(m, lane, 1).Count);
    }

    /// <summary>
    /// From its time on every wave that leaves takes a piece of both towers, down to the least, which only the enemy takes; of a team
    /// without a tower its headquarters.
    /// </summary>
    [Fact]
    public void LateInAMatchTheBuildingsCrumble()
    {
        if (!HeroKit.Available) return;
        var (m, lane) = Match();
        Assert.True(Numbers.CrumbleAfter > 0 && Numbers.Crumble > 0);
        var (tower, headquarters) = (lane.Tower(0)!.Id, lane.Headquarters(1)!.Id);
        lane.HurtBuilding(lane.Tower(1)!.Id, 100000, EntityId.None, 0);
        // the soldiers away as they come, so nobody but time works at the buildings
        void Pass(Func<bool> until, int limit)
        {
            for (int t = 0; t < limit && !until(); t++)
            {
                m.Tick();
                foreach (var u in lane.UnitsNear(HeroKit.Field, 1000).OfType<WaveSoldier>()) u.Remove();
            }
        }
        Pass(() => lane.LifeOf(tower).Life < Numbers.TowerLife, Numbers.CrumbleAfter * 10 + 310);
        Assert.True(m.World.Tick >= Numbers.CrumbleAfter * 10 - 10, $"crumbled at tick {m.World.Tick}");
        Assert.Equal(Numbers.TowerLife - Numbers.TowerLife * Numbers.Crumble / 100, lane.LifeOf(tower).Life);
        Assert.Equal(Numbers.HeadquartersLife - Numbers.HeadquartersLife * Numbers.Crumble / 100, lane.LifeOf(headquarters).Life);
        var hit = m.Seen<LaneBuildingHit>().Last(e => e.Building == tower);
        Assert.Equal((EntityId.None, false), (hit.By, hit.Headquarters));
        Pass(() => false, (100 / Numbers.Crumble + 2) * 300);
        Assert.True(m.World.Tick < Numbers.TimeLimit * 10);
        Assert.Equal(Numbers.TowerLife * Numbers.CrumbleLeast / 100, lane.LifeOf(tower).Life);
        Assert.Equal(-1, lane.Winner);
    }

    /// <summary>
    /// A tower shoots with all its strength at its full life and with less the less of it stands.
    /// </summary>
    [Fact]
    public void AHurtTowerShootsWeaker()
    {
        if (!HeroKit.Available) return;
        var (_, lane) = Match();
        Assert.Equal(Numbers.TowerDamage, lane.TowerDamageOf(0));
        lane.Sides[0].TowerLife = Numbers.TowerLife / 2;
        int half = lane.TowerDamageOf(0);
        lane.Sides[0].TowerLife = 1;
        int least = lane.TowerDamageOf(0);
        Assert.True(Numbers.TowerDamage > half && half > least && least >= 1, $"{half}, {least}");
        Assert.InRange(least, Numbers.TowerDamage * Numbers.TowerLeastDamage / 100, Numbers.TowerDamage * Numbers.TowerLeastDamage / 100 + 1);
    }

    /// <summary>
    /// A soldier in the range of the enemy's tower goes for it past an enemy some cells off, which it would fight on the lane; one close by it
    /// fights there too.
    /// </summary>
    [Fact]
    public void UnderTheTowersShotsASoldierGoesForTheTower()
    {
        if (!HeroKit.Available) return;
        var (m, lane) = Match();
        var tower = lane.Tower(1)!;
        int row = tower.Cell.Y + 4;
        var soldier = lane.SpawnSoldier(0, lane.SoldierKinds[0], new(tower.Cell.X - 3, row))!;
        soldier.MaxLife = soldier.Life = 100000;
        var foe = m.Dummy(1, new(tower.Cell.X + 1, row), life: 100000);
        Assert.True(HexGrid.Distance(soldier.Cell, tower.Cell) <= Numbers.TowerRange && HexGrid.Distance(soldier.Cell, foe.Cell) is > LaneSystem.SightInBase and < 8);
        Assert.Equal(tower.Id, lane.AimOf(soldier)!.Value.Id);
        HeroMatch.Put(foe, new(soldier.Cell.X + 2, row));
        Assert.Equal(foe.Id, lane.AimOf(soldier)!.Value.Id);
        // the same distance out on the field
        HeroMatch.Put(soldier, HeroKit.Field);
        HeroMatch.Put(foe, new(HeroKit.Field.X + 4, HeroKit.Field.Y));
        Assert.Equal(foe.Id, lane.AimOf(soldier)!.Value.Id);
    }
}
