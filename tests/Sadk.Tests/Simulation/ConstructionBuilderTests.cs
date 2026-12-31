using Core.Game.Settlers;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// What becomes of a finished builder is the piece <c>construction.builder</c> (<see cref="CoreGameConstructionBuilder"/>,
/// docs/remake/mod-api.md §5.3, §5.8 q5): the construction asks it once per finished building, the base game's sends the builder
/// home, and a mod's layer of the deprecated rule <c>construction.builderFinished</c> is still asked at the bottom of the stack.
/// </summary>
public sealed class ConstructionBuilderTests
{
    // MP_2P_steinfjord without computers: a woodcutter next to player 0's castle, connected to its flag, run until its builder
    // left the finished site; the builder
    static Constructor? BuildAWoodcutter(SimulationCatalog catalog)
    {
        if (!MatchKit.Available) return null;
        var registry = MatchKit.Registry;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var world = new World(catalog, MatchKit.WithoutComputers(map), new WorldInputs(registry, map.Map));
        var site = MatchKit.PlaceByCastle(world, registry.Entries(BaseKinds.Building).First(x => x.Key == "woodCutter"))!;
        EntityId builder = EntityId.None;
        for (int i = 0; i < 9000 && (site.UnderConstruction || site.Builder.IsValid || !builder.IsValid); i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
            if (site.Builder.IsValid) builder = site.Builder;
        }
        Assert.False(site.UnderConstruction, "the site was built");
        Assert.False(site.Builder.IsValid, "its builder left it");
        return Assert.IsType<Constructor>(world.System<SettlerSystem>().ById(builder));
    }

    [Fact]
    public void TheConstructionAsksThePieceAndTheBaseSendsTheBuilderHome()
    {
        CountingConstructionBuilder.Finishes = 0;
        if (BuildAWoodcutter(MatchKit.Catalog(SimulationSource.Of("test", typeof(CountingConstructionBuilder)))) is not { } builder) return;
        Assert.Equal(1, CountingConstructionBuilder.Finishes);
        Assert.Equal(SettlerStates.GoingHome, builder.State);
        Assert.False(builder.Site.IsValid);
    }

    // the generated layer of a deprecated rule carries the contract's deprecation (Sadk.Slots.Generator)
    [Fact]
    public void TheDeprecatedRulesLayerIsDeprecatedWithIt()
    {
#pragma warning disable SADK0006
        var layer = typeof(BuilderFinishedLayer);
#pragma warning restore SADK0006
        var obsolete = Assert.IsType<ObsoleteAttribute>(Attribute.GetCustomAttribute(layer, typeof(ObsoleteAttribute)));
        Assert.Equal(BuilderFinishedDeprecation.DiagnosticId, obsolete.DiagnosticId);
        Assert.Equal(BuilderFinishedDeprecation.Message, obsolete.Message);
    }

    [Fact]
    public void AModsLayerOfTheDeprecatedRuleIsStillAsked()
    {
        CountingBuilderFinished.Finishes = 0;
        if (BuildAWoodcutter(MatchKit.Catalog(SimulationSource.Of("test", typeof(CountingBuilderFinished)))) is not { } builder) return;
        Assert.Equal(1, CountingBuilderFinished.Finishes);
        Assert.Equal(SettlerStates.GoingHome, builder.State);
        Assert.False(builder.Site.IsValid);
    }
}
