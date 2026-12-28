using Core.Game.Settlers;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// How the waves fight: every soldier on a cell of its own, every blow dealt when the weapon hits.
/// </summary>
public class FeelLaneTests(ITestOutputHelper output) : IDisposable
{
    readonly LaneKit kit = new();

    public void Dispose() => kit.Dispose();

    /// <summary>
    /// Through the first four waves, their fights and the towers' foot no two units stand nearer to each other than a figure's width for
    /// longer than one needs to step aside.
    /// </summary>
    [Fact]
    public void TheSoldiersStandBesideEachOther()
    {
        if (!kit.Available) return;
        var world = kit.Match();
        world.CheckRenderInputMarks = true;
        var together = new Dictionary<(long, long), int>();
        int longest = 0, standing = 0, inside = 0;
        for (int t = 0; t < 2600; t++)
        {
            LaneKit.Tick(world);
            var units = kit.Units(world).Where(u => !u.IsDying && !u.Movement.IsBusy).ToList();
            standing += units.Count;
            var now = new HashSet<(long, long)>();
            for (int i = 0; i < units.Count; i++)
                for (int j = i + 1; j < units.Count; j++)
                    if (HexGrid.Distance(units[i].FinePos, units[j].FinePos) < 2) now.Add((units[i].Id.Value, units[j].Id.Value));
            inside += now.Count;
            foreach (var pair in together.Keys.Where(p => !now.Contains(p)).ToList()) together.Remove(pair);
            foreach (var pair in now) longest = Math.Max(longest, together[pair] = together.GetValueOrDefault(pair) + 1);
        }
        output.WriteLine($"{standing} standing units counted, {inside} pairs of them inside each other, the longest for {longest} ticks");
        Assert.True(standing > 2000);
        Assert.True(longest <= 20, $"two units stood inside each other for {longest} ticks");
    }

    /// <summary>
    /// A soldier's blow is dealt at the hit of its kind, the same for both tribes, in the tick the screen has his clip strike.
    /// </summary>
    [Fact]
    public void ABlowIsDealtAtTheClipsHit()
    {
        if (!kit.Available) return;
        var world = kit.Match();
        var open = new Dictionary<EntityId, (EntityId Target, int Began, int Lands)>();
        int dealt = 0, checks = 0;
        for (int t = 0; t < 1500; t++)
        {
            var events = LaneKit.Tick(world);
            foreach (dynamic b in LaneKit.Named(events, "BlowBegins"))
            {
                var by = world.Settler((EntityId)b.Unit)!;
                int hit = (int)((dynamic)by).Definition.Definition.HitTicks;
                Assert.InRange(hit, 1, 12);
                Assert.Equal(world.Tick + hit, (int)b.LandsAtTick);
                open[by.Id] = ((EntityId)b.Target, world.Tick, (int)b.LandsAtTick);
                checks++;
            }
            foreach (dynamic h in LaneKit.Named(events, "LaneUnitLifeChanged"))
                if (open.TryGetValue((EntityId)h.By, out var blow) && blow.Target == (EntityId)h.Unit && world.Settler((EntityId)h.By) is { Look.Definition: GoodDef { Soldier.ProjectileType: ProjectileType.None } })
                {
                    Assert.Equal(blow.Lands, world.Tick);
                    dealt++;
                }
        }
        output.WriteLine($"{checks} blows and shots begun, {dealt} blows dealt");
        Assert.True(dealt > 20);
    }
}
