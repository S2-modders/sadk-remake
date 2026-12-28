using Core.Game.Map;
using League;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;
using static Sadk.Tests.Mods.League.HeroKit;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// How a hero obeys: it turns within two ticks, walks straight and around what stands in its way, stops where nobody else stands,
/// and its blow lands when the weapon does.
/// </summary>
public class FeelWalkTests(ITestOutputHelper output)
{
    static LeagueChampDef Champ(string key) => HeroKit.Registry.Get<LeagueChampDef>(key);

    static MapPos East(int cells) => new(Field.X + cells, Field.Y);

    static readonly string[] Champs = ["league.garibald", "league.olympus", "league.moppet"];

    // the hex direction of the step the hero takes now; -1 when it stands
    static int StepOf(Hero hero) => hero.Movement.Interpolator.IsMoving ? HexGrid.DirectionTo(MapGrid.Of(hero.Movement.Fine.StepPos), MapGrid.Of(hero.Movement.Fine.RequestedPos)) : -1;

    /// <summary>
    /// Whenever the order comes, the hero walks the other way within two ticks of it, and a walk ordered anew every other tick, as a held
    /// right button does, is as fast as one ordered once.
    /// </summary>
    [Fact]
    public void AHeroTurnsWithinTwoTicks()
    {
        if (!Available) return;
        foreach (string champ in Champs)
        {
            var m = HeroKit.Match();
            var hero = m.Hero(0, champ, Field);
            for (int after = 6; after < 16; after++)
            {
                HeroMatch.Put(hero, Field);
                m.Do(0, new MoveHero(East(20).X, East(20).Y));
                m.Tick(after);
                Assert.Equal(0, StepOf(hero));
                m.Forget();
                m.Do(0, new MoveHero(East(-20).X, East(-20).Y));
                // the screen hears of it at once
                Assert.Equal(hero.Stop, Assert.Single(m.Seen<UnitHeads>()).From);
                m.Tick(2);
                Assert.True(StepOf(hero) == 3, $"{champ}, ordered after {after} ticks: still walks in direction {StepOf(hero)}");
                m.Do(0, new MoveHero(hero.Cell.X, hero.Cell.Y));
                m.Until(() => hero.Order == HeroOrder.None, 20);
            }
        }

        int Walk(int every)
        {
            var m = HeroKit.Match();
            var hero = m.Hero(0, "league.garibald", Field);
            for (int t = 0; ; t++)
            {
                if (t % every == 0) m.Do(0, new MoveHero(East(20).X, East(20).Y + (t / every & 1)));
                m.Tick();
                if (hero.Cell.X >= Field.X + 18) return t;
            }
        }
        int once = Walk(1000), often = Walk(2);
        output.WriteLine($"18 cells in {once} ticks, ordered anew every other tick {often}");
        Assert.InRange(often, once - 3, once + 5);
    }

    /// <summary>
    /// Across the open field the way is a straight line, off by less than half a cell; a headquarters in the way is walked around, on
    /// cells one can stand on.
    /// </summary>
    [Fact]
    public void TheWayIsStraightAndLeadsAround()
    {
        if (!Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", Field);
        var to = new MapPos(Field.X + 21, Field.Y - 9);
        FinePos a = hero.FinePos, b = HexGrid.SampleVertex(to);
        m.Do(0, new MoveHero(to.X, to.Y));
        m.Until(() =>
        {
            // in units of a fine step, the odd rows shifted by half of one
            double x0 = a.X + 0.5 * (a.Y & 1), x1 = b.X + 0.5 * (b.Y & 1), x = hero.FinePos.X + 0.5 * (hero.FinePos.Y & 1), row = 0.866;
            double dx = x1 - x0, dy = (b.Y - a.Y) * row, off = Math.Abs((x - x0) * dy - (hero.FinePos.Y - a.Y) * row * dx) / Math.Sqrt(dx * dx + dy * dy);
            Assert.True(off < 2, $"{hero.FinePos} is {off:0.0} fine steps off the line");
            return hero.Cell == to && hero.Order == HeroOrder.None;
        }, 400);
        Assert.Equal(b, hero.FinePos);

        // from one side of a headquarters to the other
        var hq = Bases[0];
        HeroMatch.Put(hero, new(hq.X - 7, hq.Y));
        m.Forget();
        m.Do(0, new MoveHero(hq.X + 9, hq.Y));
        var grid = m.World.System<MapSystem>().Grid;
        m.Until(() =>
        {
            Assert.True(grid.IsWalkable(MapGrid.Of(hero.Cell)), $"stands on {hero.Cell}");
            return hero.FinePos == HexGrid.SampleVertex(new(hq.X + 9, hq.Y));
        }, 600);
        output.WriteLine($"around the headquarters in {m.Seen<UnitHeads>().Count()} legs");
        Assert.InRange(m.Seen<UnitHeads>().Count(), 2, 12);
    }

    /// <summary>
    /// A speed beyond one fine step a tick is still a speed: Moppet on the run at twice her own.
    /// </summary>
    [Fact]
    public void AVeryFastHeroIsThatFast()
    {
        if (!Available) return;
        int Walk(int percent)
        {
            var m = HeroKit.Match();
            var hero = m.Hero(0, "league.moppet", new(Field.X - 20, Field.Y));
            hero.SpeedPercent = percent;
            m.Do(0, new MoveHero(East(20).X, East(20).Y));
            return m.Until(() => hero.Cell == East(20), 800);
        }
        int own = Walk(280), twice = Walk(560);
        output.WriteLine($"40 cells: {own} ticks, at double speed {twice}");
        Assert.Equal(2.0, own / (double)twice, 0.1);
    }

    /// <summary>
    /// The blow lands its wind-up after it began, not at once; an order before that breaks it off without damage, one after it lets the
    /// hero walk away while the next blow waits its time.
    /// </summary>
    [Fact]
    public void ABlowLandsWhenTheWeaponDoes()
    {
        if (!Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", Field);
        var champ = Champ("league.garibald");
        var foe = m.Dummy(1, East(1), life: 5000);
        m.Do(0, new AttackWithHero(foe.Id.Value));
        m.Until(() => m.Seen<BlowBegins>().Any(), 5);
        int began = m.World.Tick;
        var blow = Assert.Single(m.Seen<BlowBegins>());
        Assert.Equal(new BlowBegins(hero.Id, foe.Id, began + hero.Windup, began + champ.AttackTicks), blow);
        Assert.InRange(hero.Windup, 2, champ.AttackTicks / 2);
        // dealt in the lane's next tick after it landed
        Assert.Equal(hero.Windup + 1, m.Until(() => foe.Life < foe.MaxLife, 20));

        // away after it landed: no blow is lost, and the next one is not earlier for it
        m.Do(0, new MoveHero(East(-2).X, East(-2).Y));
        m.Tick(2);
        Assert.True(hero.Movement.IsBusy);
        Assert.Empty(m.Seen<BlowDropped>());
        m.Forget();
        m.Do(0, new AttackWithHero(foe.Id.Value));
        m.Until(() => m.Seen<BlowBegins>().Any(), 30);
        Assert.True(m.World.Tick >= began + champ.AttackTicks);

        // away before it lands
        int life = foe.Life;
        m.Tick(hero.Windup - 1);
        m.Do(0, new MoveHero(East(-6).X, East(-6).Y));
        m.Tick(12);
        Assert.Equal((life, 1), (foe.Life, m.Seen<BlowDropped>().Count()));
        // the same order again does not break it off
        m.Do(0, new AttackMoveHero(East(6).X, East(6).Y));
        m.Forget();
        m.Until(() => { m.Do(0, new AttackMoveHero(East(6).X, East(6).Y)); return foe.Life < life; }, 60);
        Assert.Empty(m.Seen<BlowDropped>());
    }

    /// <summary>
    /// Two heroes who go for each other stop beside each other; one who finds soldiers around his target takes the free place, and none
    /// ends a walk inside somebody.
    /// </summary>
    [Fact]
    public void NobodyStandsInsideAnybody()
    {
        if (!Available) return;
        foreach (int apart in new[] { 0, 1, 7, 8 })
        {
            var m = HeroKit.Match();
            Hero one = m.Hero(0, "league.garibald", Field), two = m.Hero(1, "league.moppet", East(apart));
            m.Do(0, new AttackWithHero(two.Id.Value));
            m.Do(1, new AttackWithHero(one.Id.Value));
            m.Until(() => one.Life < one.MaxLife && two.Life < two.MaxLife, 100);
            int distance = HexGrid.Distance(one.FinePos, two.FinePos);
            output.WriteLine($"{apart} cells apart: {distance} fine steps in the fight");
            Assert.InRange(distance, LaneSystem.Room, new LaneAim(two).Reach(1));
        }

        // a crowd around the target, half a cell from it: he finds the gap
        {
            var m = HeroKit.Match();
            var hero = m.Hero(0, "league.garibald", East(-6));
            var foe = m.Dummy(1, Field, life: 5000);
            var around = HexGrid.Ring(HexGrid.SampleVertex(Field), LaneSystem.Room).Where((_, i) => i % 2 == 0).Skip(1).Select(p =>
            {
                var d = m.Dummy(0, Field);
                d.Movement.FinePos = MapGrid.Of(p);
                return d;
            }).ToList();
            m.Do(0, new AttackWithHero(foe.Id.Value));
            m.Until(() => foe.Life < foe.MaxLife, 200);
            Assert.All(around.Append(foe), u => Assert.True(HexGrid.Distance(u.FinePos, hero.FinePos) >= LaneSystem.Room, $"{hero.FinePos} beside {u.FinePos}"));
            // a move onto somebody ends beside him
            m.Do(0, new MoveHero(around[0].Cell.X, around[0].Cell.Y));
            m.Until(() => hero.Order == HeroOrder.None, 60);
            Assert.All(around.Append(foe), u => Assert.True(HexGrid.Distance(u.FinePos, hero.FinePos) >= LaneSystem.Room, $"{hero.FinePos} beside {u.FinePos}"));
        }
    }

    /// <summary>
    /// A match saved in any tick of a turn, a chase and a blow plays on as the one that was not saved.
    /// </summary>
    [Fact]
    public void ASaveInTheMiddleOfATurnPlaysOnAlike()
    {
        if (!Available) return;
        var m = HeroKit.Match();
        Hero hero = m.Hero(0, "league.garibald", Field), other = m.Hero(1, "league.moppet", East(9));
        m.Do(1, new MoveHero(East(9).X, East(9).Y + 12));
        m.Do(0, new MoveHero(East(20).X, East(20).Y));
        m.Tick(9);
        m.Do(0, new MoveHero(Bases[0].X + 20, Bases[0].Y));
        var saved = new List<HeroMatch>();
        for (int t = 0; t < 40; t++)
        {
            if (t % 5 == 0 || t < 3) saved.Add(m.Reloaded());
            if (t == 12) Do(new AttackWithHero(other.Id.Value));
            if (t == 30) Do(new AttackMoveHero(East(3).X, East(3).Y));
            m.Tick();
            foreach (var s in saved) s.Tick();
            foreach (var s in saved) Assert.Equal(m.World.ComputeStateHash(), s.World.ComputeStateHash());
        }
        for (int t = 0; t < 200; t++)
        {
            if (t % 17 == 0) saved.Add(m.Reloaded());
            if (t == 20) Do(new AttackWithHero(other.Id.Value));
            m.Tick();
            foreach (var s in saved) s.Tick();
        }
        Assert.Contains(m.Seen<BlowBegins>(), b => b.Unit == hero.Id);
        Assert.All(saved, s => Assert.Equal(m.World.ComputeStateHash(), s.World.ComputeStateHash()));

        void Do(IGameCommand order)
        {
            m.Do(0, order);
            foreach (var s in saved) s.Do(0, order);
        }
    }
}
