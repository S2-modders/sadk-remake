using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Godot;
using League;
using League.Client.Figures;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Xunit.Abstractions;
using static Sadk.Tests.Mods.League.HeroKit;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// What the screen makes of the units' motion, without Godot: a match's records through the settlers' feed and
/// the lane's motion over it, on a character layer that only holds its characters.
/// </summary>
public class FeelScreenTests(ITestOutputHelper output)
{
    // a match and the layer its units are drawn in
    sealed class Drawn
    {
        public readonly HeroMatch Match = HeroKit.Match();
        public readonly CharacterLayer Layer = new();
        public readonly MapGeometry Geometry = new(HeroKit.Map.Map, (1.5f, 0.001f, 1.2990375f));
        public readonly List<SimEvent> Fed = new();
        readonly SettlerFeed feed;
        readonly LaneMotion moved;
        readonly List<MotionSample> motion = new();
        int seen;

        public Drawn()
        {
            Layer.Hold();
            Layer.Clock = () => new CharacterClock(Match.World.Tick, 1f, 0.1);
            feed = new SettlerFeed(Layer, Geometry);
            moved = new LaneMotion(() => Layer, () => Layer, Geometry, new BlowTimes(HeroKit.Registry, SettlerLooks.None).Of);
        }

        // what the match announced since the last tick shown, and the tick
        public void Tick()
        {
            Match.Tick();
            motion.Clear();
            Match.World.System<SettlerSystem>().CollectMotion(motion);
            Match.Events.AddRange(Match.World.TakeEvents());
            Fed.Clear();
            var record = new TickRecord(Match.World.Tick, false, Match.Events.Skip(seen).ToArray(), null, 0, motion.ToArray());
            Fed.AddRange(record.Events.ToArray());
            feed.Apply(record);
            moved.Apply(record);
            seen = Match.Events.Count;
        }

        public CharacterPose Of(EntityId unit) => Layer.Get(unit.Value)!.Current;
    }

    static Vector3 Flat(Vector3 v) => v with { Y = 0 };

    /// <summary>
    /// A hero is drawn on a straight line at an even pace whatever its direction; sent the other way it has turned round in three
    /// ticks, and no order, however often, makes it jump or stand still.
    /// </summary>
    [Fact]
    public void AHeroIsDrawnStraightAndTurnsQuickly()
    {
        if (!Available) return;
        var d = new Drawn();
        var hero = d.Match.Hero(0, "league.garibald", Field);
        d.Tick();
        foreach (var (dx, dy) in new[] { (20, 0), (14, 9), (3, -13), (-17, 4) })
        {
            d.Match.Do(0, new MoveHero(Field.X, Field.Y));
            while (hero.Order != HeroOrder.None) d.Tick();
            for (int i = 0; i < 5; i++) d.Tick();
            Vector3 a = Flat(d.Of(hero.Id).Position), b = Flat(d.Geometry.CellCenter(new MapPos(Field.X + dx, Field.Y + dy)));
            d.Match.Do(0, new MoveHero(Field.X + dx, Field.Y + dy));
            float least = float.MaxValue, most = 0, off = 0;
            var last = a;
            for (int t = 0; t < 40; t++)
            {
                d.Tick();
                var now = Flat(d.Of(hero.Id).Position);
                off = Math.Max(off, (now - a).Cross((b - a).Normalized()).Length());
                if (t > 2) (least, most) = (Math.Min(least, now.DistanceTo(last)), Math.Max(most, now.DistanceTo(last)));
                last = now;
            }
            output.WriteLine($"towards ({dx}, {dy}): {least:0.00} to {most:0.00} a tick, at most {off:0.00} off the line");
            // a fine step is 1.5 wide
            Assert.True(off < 0.3f, $"{off} off the line");
            Assert.True(most < 1.25f * least, $"between {least} and {most} a tick");
            float along = CharacterPose.HeadingTowards(a, b);
            Assert.Equal(0f, Mathf.AngleDifference(along, d.Of(hero.Id).Heading), 0.02f);

            // back
            d.Match.Do(0, new MoveHero(Field.X, Field.Y));
            for (int i = 0; i < 3; i++) d.Tick();
            Assert.True(Math.Abs(Mathf.AngleDifference(along, d.Of(hero.Id).Heading)) > 2.9f, $"turned by {Mathf.AngleDifference(along, d.Of(hero.Id).Heading)} in three ticks");
        }

        // ordered about, a new cell every other tick
        var was = Flat(d.Of(hero.Id).Position);
        float jump = 0;
        for (int t = 0; t < 120; t++)
        {
            if (t % 2 == 0) d.Match.Do(0, new MoveHero(Field.X + (int)(15 * Math.Cos(t * 0.05)), Field.Y + (int)(12 * Math.Sin(t * 0.05))));
            d.Tick();
            var now = Flat(d.Of(hero.Id).Position);
            jump = Math.Max(jump, now.DistanceTo(was));
            was = now;
        }
        output.WriteLine($"ordered about: at most {jump:0.00} in a tick");
        Assert.InRange(jump, 0.5f, 1.4f);
    }

    /// <summary>
    /// A hero who walks away from a blow that has landed walks: the feed hears that the action is over, which it would else play to its
    /// end.
    /// </summary>
    [Fact]
    public void ASwingEndsWhenTheHeroWalks()
    {
        if (!Available) return;
        var d = new Drawn();
        var hero = d.Match.Hero(0, "league.garibald", Field);
        var foe = d.Match.Dummy(1, new(Field.X + 1, Field.Y), life: 5000);
        d.Match.Do(0, new AttackWithHero(foe.Id.Value));
        while (foe.Life == foe.MaxLife) d.Tick();
        d.Match.Do(0, new MoveHero(Field.X - 6, Field.Y));
        var over = new List<SimEvent>();
        for (int i = 0; i < 4; i++)
        {
            d.Tick();
            over.AddRange(d.Fed.Where(e => e is ActionTimerStarted or ActionTimerCut));
        }
        Assert.Equal(new ActionTimerCut(hero.Id), Assert.Single(over));
        // it faced whom it struck, and now its way
        Assert.True(d.Layer.Get(hero.Id.Value)!.Current.Position.X < d.Geometry.CellCenter(Field).X);
    }

    /// <summary>
    /// Soldiers of two waves that walk through the same place are drawn beside each other, and nobody is drawn inside a hero.
    /// </summary>
    [Fact]
    public void ACrowdIsDrawnApart()
    {
        if (!Available) return;
        var d = new Drawn();
        var hero = d.Match.Hero(0, "league.garibald", new(46, LaneRow + 3));
        int inside = 0, pairs = 0;
        for (int t = 0; t < 1100; t++)
        {
            d.Tick();
            var units = d.Match.World.System<SettlerSystem>().All.OfType<LaneWalker>().Where(u => u.Alive).ToList();
            for (int i = 0; i < units.Count; i++)
                for (int j = i + 1; j < units.Count; j++)
                {
                    float apart = Flat(d.Of(units[i].Id).Position).DistanceTo(Flat(d.Of(units[j].Id).Position));
                    if (apart > 6f) continue;
                    pairs++;
                    if (apart < 1.2f) inside++;
                }
            if (!hero.Alive) break;
        }
        output.WriteLine($"{pairs} pairs of neighbours drawn, {inside} of them inside each other");
        Assert.True(pairs > 500);
        Assert.True(inside < pairs / 100);
    }
}
