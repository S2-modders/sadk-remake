using System.Runtime.CompilerServices;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// The mod <c>src/Mods/BalancePatch</c>, a mod of data alone, loaded as a player's mod after core.game: its XML and Lua apply
/// without an error (the scholars' search radius among them), it names no code and still counts as a mod that changes the
/// simulation, a changed effect replaces the original's instead of standing beside it, and no cost is left at zero or below.
/// Skipped without a conversion.
/// </summary>
public sealed class BalancePatchTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [Fact]
    public void TheModLoadsAndChangesWhatItSays()
    {
        if (MatchKit.Conversion is not { } conversion) return;
        kit.Package("BalancePatch", "balance-patch");
        var result = LoadAndCheck(conversion).Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadAndCheck(string conversion)
    {
        var set = kit.LoadOnGame("balance-patch");
        var mod = set.Mods.Single(m => m.Id == "balance-patch");
        Assert.False(mod.Source.HasCode);
        Assert.True(mod.Source.ChangesSimulation, "every player of a match needs the mod");

        SacrificeDef Sacrifice(string key) => set.Registry.Get(BaseKinds.Sacrifice, key).As<SacrificeDef>();
        var pause = Assert.Single(Sacrifice("sacrifice_workerPause").Effects);
        Assert.Equal((SacrificeEffectType.WorkerPause, 250), (pause.Type, pause.Arg1));
        var fish = Assert.Single(Sacrifice("sacrifice_GE_fishBav").Effects);
        Assert.Equal(("fishBav", 6), (fish.Good?.Entry?.Key, fish.Arg2));
        Assert.Equal(SacrificeTarget.Enemies, Sacrifice("sacrifice_peaceTime").Target);
        Assert.Equal(20, set.Registry.Get(BaseKinds.Building, "watchTowerBav").As<BuildingDef>().Military.ExploreRadius);
        Assert.Equal(8, set.Registry.Get(BaseKinds.Config, BaseKinds.GameConfigKey).As<GameConfigDef>().Gatherers.DigSearchRadius);
        foreach (var e in set.Registry.KindsOf(typeof(SacrificeDef)).SelectMany(k => k.Entries))
            Assert.All(e.As<SacrificeDef>().Costs, c => Assert.True(c.Amount > 0, $"{e.Key} costs {c.Amount} {c.Good}"));
        Assert.Contains(kit.Log, l => l.Contains("19 effects re-added"));
        return set;
    }
}
