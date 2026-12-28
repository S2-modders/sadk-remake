using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// What a mod's own settler class does beyond walking from cell to cell (docs/remake/mod-surface.md §4.5): it is steered over the fine
/// grid (<see cref="SteeredSettler"/>), walks at a pace of its own (<see cref="StepSpeedQuery.Walker"/>), is put down elsewhere, breaks
/// off an action, shoots (<see cref="Settler.ShootAt(Settler, int, ProjectileType, string?)"/>) and is removed in another settler's
/// tick; all of it the same after a save.
/// </summary>
public sealed class SteeredSettlerTests
{
    static readonly SimulationSource Mod = SimulationSource.Of("test", typeof(RunnerClass), typeof(RunnersPace), typeof(RunnersShotEnd));

    // a match with the mod's good and a runner of player 0 for each cell given by the open ground beside the headquarters
    static (World World, List<Runner> Runners, Func<byte[], World> Load)? Start(int runners)
    {
        if (MatchKit.RegistryWith(r => r.Define(BaseKinds.Good, RunnerClass.Good,
                new GoodDef { Name = "runner", Type = GoodType.Settler, SettlerType = SettlerType.Npc, SettlerClass = RunnerClass.Name }, "test")) is not { } registry)
            return null;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var catalog = MatchKit.Catalog(Mod);
        var world = new World(catalog, MatchKit.WithoutComputers(map), new WorldInputs(registry, map.Map));
        var castle = world.System<VillageSystem>().DepotBuildings.First(b => b.Owner == 0);
        var ground = world.System<MapSystem>();
        // open cells with open neighbours, so that the runners have room
        var open = HexGrid.Spiral(castle.Cell, 25).Where(c => ground.IsWalkable(c) && HexGrid.Neighbours(c).All(ground.IsWalkable)).ToList();
        var made = Enumerable.Range(0, runners).Select(i => (Runner)world.SpawnSettler(registry.Get(BaseKinds.Good, RunnerClass.Good), 0, open[i * 7], false)!).ToList();
        return (world, made, save => World.Load(catalog, registry, SaveGame.Parse(save, registry)));
    }

    static List<SimEvent> Run(World world, int ticks)
    {
        var events = new List<SimEvent>();
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            events.AddRange(world.TakeEvents());
        }
        return events;
    }

    // the ticks a runner takes to its goal, at most the limit
    static int TicksTo(World world, Runner runner, FinePos goal, int limit = 4000)
    {
        runner.Goal = goal;
        for (int i = 1; i <= limit; i++)
        {
            Run(world, 1);
            if (runner.FinePos == goal && !runner.Walks) return i;
        }
        return limit;
    }

    static FinePos Far(World world, Runner runner, int distance) =>
        HexGrid.Ring(runner.Cell, distance).Where(world.System<MapSystem>().IsWalkable)
            .First(c => world.System<SettlerSystem>().FindWay(runner.Cell, c, new())).SampleVertex;

    [Fact]
    public void ItWalksToItsGoalTurnsWithinTwoTicksAndTheSameAfterASave()
    {
        if (Start(1) is not var (world, runners, load)) return;
        var runner = runners[0];
        var start = runner.FinePos;
        var goal = Far(world, runner, 12);
        runner.Goal = goal;
        Run(world, 20);
        Assert.True(runner.Walks);
        Assert.Equal(Runner.Running, runner.State);
        Assert.Equal(goal, runner.SteersTo);
        Assert.Equal(HexGrid.NearestCell(runner.FinePos, world.System<MapSystem>().Width, world.System<MapSystem>().Height), runner.Cell);

        // back again in the middle of the way: a tick or two later it steps the other way
        int turns = runner.Turns, before = HexGrid.Distance(runner.FinePos, goal);
        runner.Goal = start;
        Run(world, 1);
        Assert.Equal(turns + 1, runner.Turns);
        Assert.Equal(start, runner.SteersTo);

        // a save in the middle of the way goes on step by step as the match does
        var loaded = load(world.Save(world.CurrentClock));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        for (int i = 0; i < 60; i++)
        {
            Run(world, 1);
            Run(loaded, 1);
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        }
        Assert.Equal(start, runner.FinePos);
        Assert.False(runner.Walks);
        Assert.True(before > 0);
    }

    [Fact]
    public void APaceOfItsOwnIsAskedWithTheWalkerAndTakesSeveralStepsATick()
    {
        if (Start(2) is not var (world, runners, _)) return;
        // the same way for both, one after the other
        var from = runners[0].FinePos;
        var goal = Far(world, runners[0], 10);
        int usual = TicksTo(world, runners[0], goal);
        Assert.True(runners[1].PlaceAt(from));
        runners[1].Percent = 200;
        int twice = TicksTo(world, runners[1], goal);
        Assert.InRange(usual / (float)twice, 1.8f, 2.2f);
        // eight times as fast: more than a step of the fine grid a tick
        Assert.True(runners[1].PlaceAt(from));
        runners[1].Percent = 1600;
        int fast = TicksTo(world, runners[1], goal);
        Assert.True(HexGrid.Distance(from, goal) / (float)fast > 1.5f, $"{HexGrid.Distance(from, goal)} fine steps in {fast} ticks");
        Assert.InRange(usual / (float)fast, 11f, 21f);
    }

    [Fact]
    public void ItStopsWhereItCanAndIsPutDownElsewhereInTheMiddleOfAWalk()
    {
        if (Start(1) is not var (world, runners, _)) return;
        var runner = runners[0];
        var home = runner.Cell;
        runner.Goal = Far(world, runner, 12);
        Run(world, 25);
        Assert.True(runner.Walks);
        Assert.False(runner.Stopping);
        runner.Goal = new(-1, -1);
        for (int i = 0; i < 3 && runner.Walks; i++)
        {
            var stop = runner.Stop;
            runner.Do = r => r.Rest();
            Run(world, 1);
            if (!runner.Walks) Assert.Equal(stop, runner.FinePos);
            // it only finishes its step: where that ends is where it goes
            else Assert.Equal((true, runner.StepEnd), (runner.Stopping, runner.SteersTo));
        }
        for (int i = 0; i < 6 && runner.Walks; i++) Run(world, 1);
        Assert.False(runner.Walks || runner.Stopping);

        runner.Goal = Far(world, runner, 12);
        Run(world, 5);
        runner.Goal = new(-1, -1);
        Assert.True(runner.PlaceAt(home));
        Assert.Equal((home, home.SampleVertex, false), (runner.Cell, runner.FinePos, runner.Walks));
        var events = Run(world, 1);
        Assert.Contains(events, e => e is SettlerPlaced placed && placed.Settler == runner.Id && placed.Cell == home);
        Assert.Equal(home, runner.Cell);
        Assert.False(runner.PlaceAt(new MapPos(-3, 0)));
    }

    [Fact]
    public void AnActionBrokenOffIsAnnouncedAndSoIsOneAWalkEnds()
    {
        if (Start(1) is not var (world, runners, _)) return;
        var runner = runners[0];
        runner.Wave(30);
        Run(world, 2);
        runner.Do = r => r.StopWaving();
        Assert.Contains(Run(world, 1), e => e is ActionTimerCut cut && cut.Entity == runner.Id);
        // one that ran out on its own is not cut
        runner.Wave(3);
        Assert.DoesNotContain(Run(world, 5), e => e is ActionTimerCut);
        runner.Wave(30);
        var goal = Far(world, runner, 6);
        runner.Do = r => r.Steer(goal);
        Assert.Contains(Run(world, 1), e => e is ActionTimerCut cut && cut.Entity == runner.Id);
    }

    [Fact]
    public void ItShootsAndTheShotLandsWithTheModsEndAfterASaveToo()
    {
        if (Start(2) is not var (world, runners, load)) return;
        var (shooter, target) = (runners[0], runners[1]);
        var p = shooter.ShootAt(target, 5, ProjectileType.Arrow, RunnersShotEnd.Name);
        Assert.Equal((0, shooter.Id, 0, 6, target.Id), (p.Source.Kind, p.Source.Settler, p.Source.Player, p.Target.Kind, p.Target.Settler));
        Assert.True(p.FlightTicks > 1);
        Assert.Contains(world.TakeEvents(), e => e is ProjectileAdded added && added.Id == p.Id);
        // the shooter goes first: the shot flies on
        Assert.True(shooter.Remove());
        var loaded = load(world.Save(world.CurrentClock));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        var events = Run(world, p.FlightTicks + 1);
        Run(loaded, p.FlightTicks + 1);
        Assert.Contains(events, e => e is ProjectileEnded { Hit: true } ended && ended.Id == p.Id);
        Assert.Null(world.Settler(target.Id));
        Assert.Null(loaded.Settler(target.Id));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
    }

    [Fact]
    public void ASettlerRemovedInAnothersTickLeavesEveryOtherItsOneUpdate()
    {
        if (Start(5) is not var (world, runners, _)) return;
        Run(world, 1);
        foreach (var (by, gone) in new[] { (3, 1), (3, 4), (2, 2) })
        {
            var before = runners.Select(r => r.Updates).ToArray();
            runners[by].Do = _ => Assert.True(runners[gone].Remove());
            Run(world, 1);
            for (int i = 0; i < runners.Count; i++)
                if (i != gone && world.Settler(runners[i].Id) is not null) Assert.Equal(before[i] + 1, runners[i].Updates);
            Assert.Null(world.Settler(runners[gone].Id));
        }
        // what is left of the five
        Assert.Equal(2, world.System<SettlerSystem>().Of(SettlerType.Npc).OfType<Runner>().Count());
    }

    [Fact]
    public void AStreamOfAMatchsSeedDiffersFromMatchToMatchAndFromStreamToStream()
    {
        uint Of(uint game, uint match, string stream) => new MatchSetup { GameSeed = game, MatchSeed = match }.StreamSeed(stream);
        Assert.Equal(Of(0, 7, "a.x"), Of(0, 7, "a.x"));
        Assert.Equal(Of(7, 0, "a.x"), Of(7, 9, "a.x"));                 // a network match has the lobby's seed alone
        Assert.NotEqual(Of(0, 7, "a.x"), Of(0, 8, "a.x"));
        Assert.NotEqual(Of(0, 7, "a.x"), Of(0, 7, "a.y"));
        // the values are part of the format: a saved match draws the same again
        Assert.Equal(new MatchSetup().StreamSeed("a.x"), Of(0, 0, "a.x"));
        // neighbouring seeds spread over a small range
        Assert.InRange(Enumerable.Range(1, 200).Count(s => new SimRandom(Of(0, (uint)s, "league.champ.1")).Next(4) == 0), 30, 70);
    }
}
