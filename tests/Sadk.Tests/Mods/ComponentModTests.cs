using System.Runtime.CompilerServices;
using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Renderer;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// The acceptance of components with their own state and panel sections (mods.md §14.2): the test mod
/// <c>tests/TestMods/ComponentMod</c>, loaded as a player's mod after core.game on the converted installation, gives the
/// Bavarian brewery (<c>brauhaus</c>) a yeast stock (<c>brewery.yeast</c>, limit 6) by an XML update. In a match on
/// MP_2P_ladybird_isle (player 0 a Bavarian with god mode's instant build) the stock grows while the brewery produces, its
/// section shows in the brewery's info box (a bar of yeast and limit, a button), the button's command empties it (the
/// owner's only), a save in between loads with the stock and continues in step with the uninterrupted match, and the mod
/// unloads cleanly. Skipped without a conversion.
/// </summary>
public sealed class ComponentModTests : IDisposable
{
    const string Map = "MP_2P_ladybird_isle", Yeast = "brewery.yeast";

    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [Heavy]
    [MatchFact]
    public void ABreweryKeepsAYeastStockThatItsInfoBoxShowsAndItsButtonEmpties()
    {
        kit.Package("ComponentMod", "componentmod");
        var set = kit.OpenOnGame(null, "componentmod");
        Play(set);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    // the brewery's yeast as its section shows it: (value, maximum)
    static (int Value, int Maximum) Stock(IWorldView world, Building b)
    {
        var section = Assert.Single(world.View<IComponentView>()!.SectionsOf(b.Id));
        var bar = Assert.IsType<ComponentBar>(section.Rows[0]);
        return (bar.Value, bar.Maximum);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Play(ModSet set)
    {
        var brewery = set.Registry.Get("building", "brauhaus");
        var use = Assert.Single(brewery.As<BuildingDef>().Components);
        Assert.Equal((Yeast, 6, "componentmod"), (use.Use, use.Int("limit", 0), (set.Simulation!.Named.Registry(ComponentTypes.Registry)!.Entries.Single(e => e.Name == Yeast).Value.Owner)));
        // a mod's named implementation: the match records it
        Assert.NotNull(set.Simulation.Named.Record);
        // core.game's slot in the building boxes and the section template, by its patch of the original's layouts
        var layout = set.Documents!.Get("game/ui/layout/menuingame.xml")!.Root!.Element("selection")!;
        foreach (var box in new[] { "infoboxProduction", "infoboxMine", "infoboxCatapult", "infoboxBuildingDefault", "infoboxDepot",
                     "infoboxTerritoryBuilding", "infoboxCasern", "infoboxConstruction" })
            Assert.Equal("componentSection", (string?)layout.Element(box)!.Element("ComponentSections")?.Attribute("template"));
        Assert.NotNull(set.Documents.Get("game/ui/layout/templates.xml")!.Root!.Element("componentSection"));
        Assert.DoesNotContain(set.Documents.Problems.Texts(), t => t.Contains("component-sections", StringComparison.Ordinal));

        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        int bavarians = set.Registry.Get("tribe", "bavarians").Id;
        var setup = MatchKit.Setup(map, (i, s) => i == 0 ? s with { Tribe = bavarians }
            : s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s) with { GodPlayers = new[] { 0 } };
        var world = new World(set.Simulation, setup, new WorldInputs(set.Registry, map.Map));
        var b = MatchKit.PlaceByCastle(world, brewery, 16);
        Assert.True(b!.Finished);
        Assert.Equal((0, 6), Stock(world, b));
        var host = MatchKit.Host(world);

        // the stock grows while the brewery produces, one unit per 40 ticks of production
        int produced = 0, tick = 0;
        for (; tick < 12000 && Stock(world, b).Value < 2; tick++)
        {
            host.Step(1);
            if (b.Production.CycleRunning) produced++;
        }
        Assert.True(Stock(world, b).Value >= 2, $"yeast {Stock(world, b)} after {tick} ticks, {produced} producing");
        Assert.Equal(produced / 40, Stock(world, b).Value);

        // the brewery's info box shows the section: the title, the bar of yeast and limit, the button
        BaseSelection.Ensure();
        var target = new SelectionTarget(GameSelection.Building, b.Id);
        var part = InfoBoxes.Read(world, SelectionDecisions.Base.Box.Box(new SelectionBoxQuery(world, 0, target)), target)!;
        var section = Assert.Single(part.Sections);
        Assert.Equal((Yeast, "!YEAST"), (section.Component, section.Title));
        Assert.Equal(new ComponentRow[] { new ComponentBar("!YEAST_STOCK", Stock(world, b).Value, 6), new ComponentButton("!EMPTY", 1) }, section.Rows);

        // a save now: it loads with the stock, saves the same bytes again and goes on in step
        var save = host.Save();
        var loaded = World.Load(set.Simulation, set.Registry, SaveGame.Parse(save, set.Registry));
        Assert.Empty(loaded.BuildWarnings);
        var loadedBrewery = loaded.System<VillageSystem>().ById(b.Id)!;
        Assert.Equal(Stock(world, b), Stock(loaded, loadedBrewery));
        var loadedHost = MatchKit.Host(loaded);
        loadedHost.Flush();
        Assert.Equal(save, loadedHost.Save());
        for (int i = 0; i < 400; i++)
        {
            host.Step(1);
            loadedHost.Step(1);
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        }
        Assert.Equal(Stock(world, b), Stock(loaded, loadedBrewery));

        // the button's command: refused for another player, the owner's empties the stock
        var button = Assert.IsType<ComponentButton>(Assert.Single(world.View<IComponentView>()!.SectionsOf(b.Id)).Rows[1]);
        var command = new ComponentAction(b.Id.Value, Yeast, button.Action);
        Assert.Equal(CommandResult.Refused("not-owner"), world.Execute(command, 1));
        Assert.Equal(CommandResult.Refused("component-action"), world.Execute(command with { Action = 7 }, 0));
        Assert.NotEqual(0, Stock(world, b).Value);
        Assert.True(world.Execute(command, 0).Accepted);
        Assert.Equal(0, Stock(world, b).Value);
    }
}
