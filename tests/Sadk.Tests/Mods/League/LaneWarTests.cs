using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Victory;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The lane war of the league mod (<c>src/Mods/League/Lane</c>), played headless on <see cref="LaneKit"/>'s map without a player's
/// order: the waves leave, meet and fall on both sides, a tower shoots, and with one side's waves made stronger its enemy's tower
/// falls, then the headquarters, and the match is decided. Skipped without a conversion.
/// </summary>
public sealed class LaneWarTests(ITestOutputHelper output) : IDisposable
{
    readonly LaneKit kit = new();

    public void Dispose() => kit.Dispose();

    /// <summary>
    /// Every 30 seconds of game time (300 ticks) a wave of four leaves on each side, drawn as its tribe's soldiers; two waves meet
    /// in the middle and soldiers fall on both sides, by blows and by shots.
    /// </summary>
    [Fact]
    public void TheWavesLeaveMeetAndFall()
    {
        if (!kit.Available) return;
        var world = kit.Match();
        var leaving = LaneKit.Run(world, 500, "WaveLeft");
        int first = world.Tick;
        Assert.Equal([0, 1], LaneKit.Named(leaving, "WaveLeft").Select(w => (int)w.Team).Order());
        Assert.All(LaneKit.Named(leaving, "WaveLeft"), w => Assert.Equal((1, 4), ((int)w.Number, (int)w.Soldiers)));
        var units = kit.Soldiers(world);
        Assert.Equal(8, units.Count);
        Assert.Equal(8, units.Select(u => u.Cell).Distinct().Count());
        var military = world.System<MilitarySystem>().Config;
        foreach (int team in new[] { 0, 1 })
        {
            var tribe = world.System<Core.Game.PlayerTable>()[team].Tribe!;
            Assert.Equal([0, 0, 0, 1], units.Where(u => u.Owner == team).Select(u => SoldierTable.FindSoldierKind(military, tribe, u.Look!)));
        }

        var fight = LaneKit.Run(world, 300, "WaveLeft");
        Assert.Equal(first + 300, world.Tick);
        Assert.Equal(2, LaneKit.Named(fight, "WaveLeft").First().Number);
        fight.AddRange(LaneKit.Run(world, 900));
        var died = LaneKit.Named(fight, "LaneUnitDied").ToList();
        foreach (int team in new[] { 0, 1 }) Assert.Contains(died, d => d.Player == team && d.ByPlayer == 1 - team);
        Assert.Contains(fight.OfType<ProjectileAdded>(), p => units.Any(u => u.Id == p.Source));
        Assert.Contains(fight.OfType<ProjectileEnded>(), p => p.Hit);
        // the fallen leave the list by the dying path
        Assert.All(units, u => Assert.True(world.Settler(u.Id) is null || died.All(d => d.Unit != u.Id) || u.IsDying));
        Assert.True(kit.Units(world).Count < 30, $"{kit.Units(world).Count} lane units");
    }

    /// <summary>
    /// Team 0's waves five times as strong: team 1's tower shoots at them and falls, only then its headquarters takes damage, falls,
    /// and the match is decided for both players; afterwards no wave leaves.
    /// </summary>
    [Fact]
    public void ATowerFallsThenTheHeadquartersAndTheMatchIsDecided()
    {
        if (!kit.Available) return;
        var world = kit.Match();
        var lane = kit.Lane(world);
        lane.Sides[0].WaveStrength = 500;
        var events = LaneKit.Run(world, 1);
        EntityId tower = lane.Tower(1).Id, hq = lane.Headquarters(1).Id;
        int towerLife = lane.Numbers.TowerLife;
        Assert.Equal((towerLife, towerLife), ((int, int))lane.LifeOf(tower));
        events.AddRange(LaneKit.Run(world, 12000, "LeagueDecided"));
        output.WriteLine($"decided at tick {world.Tick}, {LaneKit.Named(events, "WaveLeft").Count()} waves, {LaneKit.Named(events, "LaneUnitDied").Count()} fell");

        var shots = events.OfType<ProjectileAdded>().Where(p => p.Source == tower).ToList();
        Assert.NotEmpty(shots);
        Assert.Contains(LaneKit.Named(events, "LaneUnitLifeChanged"), c => c.By == tower);
        int fell = events.FindIndex(e => e.GetType().Name == "TowerFell");
        Assert.True(fell > 0);
        Assert.Equal(1, ((dynamic)events[fell]).Team);
        var hits = events.Select((e, i) => (Event: e, At: i)).Where(e => e.Event.GetType().Name == "LaneBuildingHit").ToList();
        Assert.All(hits, h => Assert.Equal(1, ((dynamic)h.Event).Team));
        Assert.All(hits, h => Assert.Equal(h.At > fell, (bool)((dynamic)h.Event).Headquarters));
        Assert.Equal(0, hits.Last(h => h.At < fell).Event is var last ? (int)((dynamic)last).Life : -1);

        Assert.Equal(0, ((dynamic)events.Last(e => e.GetType().Name == "LeagueDecided")).Winner);
        Assert.Equal(0, (int)lane.Winner);
        Assert.Null(world.Building(tower));
        Assert.Null(world.Building(hq));
        var decided = Assert.Single(events.OfType<MatchDecided>());
        Assert.Equal((0, 1), (Assert.Single(decided.Winners), Assert.Single(decided.Losers)));
        var victory = world.System<VictorySystem>().Conditions;
        Assert.True(victory.Won[0]);
        Assert.Equal(VictoryConditions.Lost, victory.State[1]);

        var after = LaneKit.Run(world, 700);
        Assert.Empty(LaneKit.Named(after, "WaveLeft"));
        Assert.Empty(after.OfType<MatchDecided>());
    }

    /// <summary>
    /// A match saved in the middle of a fight, with blows and arrows under way, plays on from its save as the one that was never
    /// saved, and two matches from the start agree.
    /// </summary>
    [Fact]
    public void ASaveInTheMiddlePlaysOnAlike()
    {
        if (!kit.Available) return;
        var world = kit.Match();
        var second = kit.Match();
        // until arrows of both kinds of shooter's flew and one is in the air
        kit.Lane(world).Sides[0].WaveStrength = kit.Lane(second).Sides[0].WaveStrength = 300;
        int reloads = 0, flying = 0;
        World? loaded = null;
        for (int t = 0; t < 2400; t++)
        {
            var events = LaneKit.Tick(world);
            flying += events.OfType<ProjectileAdded>().Count() - events.OfType<ProjectileEnded>().Count();
            LaneKit.Tick(second);
            if (loaded is not null) LaneKit.Tick(loaded);
            if (t > 400 && t % 397 == 0 || reloads == 0 && flying > 0)
            {
                if (loaded is not null) Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
                loaded = kit.Reload(world);
                Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
                reloads++;
            }
        }
        Assert.True(reloads > 4);
        Assert.Equal(world.ComputeStateHashes(), loaded!.ComputeStateHashes());
        Assert.Equal(world.ComputeStateHashes(), second.ComputeStateHashes());
    }

    /// <summary>
    /// A match nobody wins is decided when its time is up: for the team whose tower and headquarters have more life left.
    /// </summary>
    [Fact]
    public void TheTimeLimitDecidesAMatchThatStandsStill()
    {
        if (!kit.Available) return;
        var world = kit.Match();
        dynamic lane = kit.Lane(world);
        int limit = (int)lane.Numbers.TimeLimit * 10;
        Assert.True(limit > 0);
        var before = LaneKit.Run(world, limit - 1);
        Assert.Empty(LaneKit.Named(before, "LeagueDecided"));
        // one team's tower is hurt a little: it loses the verdict
        EntityId tower = lane.Tower(1).Id;
        Assert.True((bool)lane.HurtBuilding(tower, 10, EntityId.None, 0));
        var decided = LaneKit.Named(LaneKit.Run(world, 3), "LeagueDecided").ToList();
        Assert.Equal(0, (int)Assert.Single(decided).Winner);
        Assert.Equal(0, (int)lane.Winner);
    }

    /// <summary>
    /// What the heroes' lane asks: the units near a cell by their ids, the buildings and their life; a headquarters is protected
    /// while its tower stands, a building takes no damage of its own team's, and one that was hit to none falls in the next tick.
    /// </summary>
    [Fact]
    public void TheLaneAnswersTheOtherLanes()
    {
        if (!kit.Available) return;
        var world = kit.Match();
        var lane = kit.Lane(world);
        LaneKit.Run(world, 500, "WaveLeft");
        var spawn = (MapPos)lane.Point("spawn", 0);
        // the wave at its spawn point (the team's hero appears there too)
        var wave = kit.Soldiers(world);
        var near = ((IEnumerable<Settler>)lane.UnitsNear(spawn, 3)).Where(wave.Contains).ToList();
        Assert.Equal(4, near.Count);
        Assert.Equal(near.OrderBy(u => u.Id.Value), near);
        Assert.Empty((IEnumerable<Settler>)lane.UnitsNear(new MapPos(LaneKit.Width / 2, 2), 3));
        Assert.Equal(new MapPos(25, 16), ((IReadOnlyList<MapPos>)lane.LanePoints)[0]);
        Assert.Null(lane.Point("spawn", 2));

        EntityId tower = lane.Tower(1).Id, hq = lane.Headquarters(1).Id, by = near[0].Id;
        Assert.True(lane.IsLaneBuilding(tower));
        Assert.Equal((1, 1, -1), ((int)lane.TeamOfBuilding(tower), (int)lane.TeamOfBuilding(hq), (int)lane.TeamOfBuilding(by)));
        Assert.False(lane.HurtBuilding(hq, 100, by, 0));
        Assert.False(lane.HurtBuilding(tower, 100, by, 1));
        Assert.False(lane.HurtBuilding(by, 100, by, 0));
        Assert.True(lane.HurtBuilding(tower, 100, by, 0));
        int full = lane.Numbers.TowerLife;
        Assert.Equal((full - 100, full), ((int, int))lane.LifeOf(tower));
        Assert.Equal((0, 0), ((int, int))lane.LifeOf(by));
        Assert.True(lane.HurtBuilding(tower, 5000, by, 0));
        Assert.Equal("TowerFell", Assert.Single(LaneKit.Tick(world), e => e.GetType().Name == "TowerFell").GetType().Name);
        Assert.Null(lane.Tower(1));
        Assert.True(lane.HurtBuilding(hq, 5000, by, 0));
        Assert.Single(LaneKit.Tick(world), e => e.GetType().Name == "LeagueDecided");
        Assert.False(lane.HurtBuilding(lane.Tower(0).Id, 100, by, 1));
    }

    /// <summary>
    /// A soldier walks by its speed and stands while it is rooted (the step under way ends first); a tower's shot at a soldier that
    /// dodges everything lands as nothing.
    /// </summary>
    [Fact]
    public void SpeedRootAndDodgeCount()
    {
        if (!kit.Available) return;
        var world = kit.Match();
        world.CheckRenderInputMarks = true;
        var lane = kit.Lane(world);
        LaneKit.Run(world, 500, "WaveLeft");
        var units = kit.Soldiers(world).Where(u => u.Owner == 0).ToList();
        dynamic slow = units[0], quick = units[1], rooted = units[2];
        slow.SpeedPercent = 50;
        quick.SpeedPercent = 300;
        rooted.RootedUntilTick = world.Tick + 150;
        LaneKit.Run(world, 20);
        MapPos stood = rooted.Cell;
        LaneKit.Run(world, 100);
        Assert.Equal(stood, (MapPos)rooted.Cell);
        int Walked(Settler s) => s.Cell.X - 17;
        Assert.True(Walked(units[1]) >= 4 * Math.Max(1, Walked(units[0])), $"slow {units[0].Cell}, quick {units[1].Cell}");
        LaneKit.Run(world, 60);
        Assert.NotEqual(stood, (MapPos)rooted.Cell);

        // one enemy put before team 0's tower, alone there
        foreach (var u in units) u.Remove();
        var kind = ((IReadOnlyList<Sadk.Engine.Registry.RegistryEntry>)lane.SoldierKinds)[0];
        dynamic target = lane.SpawnSoldier(1, kind, new MapPos(26, 20), 0);
        target.DodgePercent = 100;
        // it stays where it is: a blow at the tower would weaken its shots
        target.RootedUntilTick = world.Tick + 1000;
        var events = LaneKit.Run(world, 60);
        EntityId tower = lane.Tower(0).Id;
        Assert.True(events.OfType<ProjectileAdded>().Count(p => p.Source == tower) >= 3);
        Assert.DoesNotContain(LaneKit.Named(events, "LaneUnitLifeChanged"), c => c.By == tower);
        target.DodgePercent = 0;
        // the first shot that lands: the tower's damage after the soldier's armour of 10, off its full life
        int left = (int)target.MaxLife - (int)lane.Numbers.TowerDamage * 100 / 110;
        Assert.Contains(LaneKit.Named(LaneKit.Run(world, 60), "LaneUnitLifeChanged"), c => c.By == tower && c.Life == left);
    }
}
