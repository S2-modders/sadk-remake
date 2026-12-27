using Core.Game.Rendering.InfoMaps;
using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Renderer;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// A mod's own info box and actions by name (mods.md §14.3), loaded as a player's mod with its client code
/// (<c>tests/TestMods/SelectionMod</c>): its layer of <c>selection.box</c> picks its box for the local player's wood cutters over
/// the original's rule, its box shows its own content, its action sends a typed command, the action it adds to the base game's store
/// box takes the store's first hidden button; its selectable kind makes a click select an animal, whose box and tip are the mod's,
/// and its info overlay kind answers its part of the overlays' question; unloaded, the base game's boxes, buttons and kinds are back.
/// The registries are process-wide, so the test runs alone (the harmony collection).
/// </summary>
public sealed class SelectionModTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    const string Box = "selectionmod.cutter", Toggle = "selectionmod.toggle", Animal = "selectionmod.animal", AnimalBox = "selectionmod.animalBox",
        Stock = "selectionmod.stock";
    static readonly MapPos Castle = new(46, 56), Cutter = new(51, 60);

    [Fact]
    public void AModAddsABoxAndActionsByNameAndTakesThemAwayOnUnload()
    {
        BaseSelection.Ensure();
        var dir = kit.Mod("selectionmod", extra: "<Assemblies><Client>bin/SelectionMod.dll</Client></Assemblies>");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "testmods", "SelectionMod", "bin", "SelectionMod.dll"), Path.Combine(dir, "bin", "SelectionMod.dll"));
        var set = Load();
        Registered(true);
        if (MatchKit.Available) Play(withMod: true, set);
        if (MatchKit.Available) OwnKinds(withMod: true, set);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        Registered(false);
        if (MatchKit.Available) Play(withMod: false, set);
        if (MatchKit.Available) OwnKinds(withMod: false, set);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet Load()
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "selectionmod" });
        Assert.Empty(errors);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var set = ModSet.Load(new ModHost { Vfs = new VirtualFileSystem(), AssetLoaders = loaders, Log = kit.Log.Add, LoadClientCode = true }, order);
        Assert.Single(set.Mods.Single().ClientEntries);
        return set;
    }

    // the mod's box and action registered, and its action added to the store box (in a frame of its own, so nothing of the mod
    // stays referenced by the test's frame)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Registered(bool yes)
    {
        Assert.Equal(yes, InfoBoxes.Find(Box) is not null);
        Assert.Equal(yes, SelectionActions.Find(Toggle) is not null);
        Assert.Equal(yes, SelectionActions.AddedTo(SelectionKind.Depot).Contains(Toggle));
        Assert.Equal(yes, SelectableKinds.Find(Animal) is not null);
        string[] kinds = [SelectableKinds.Flag, SelectableKinds.Building, SelectableKinds.Ship, SelectableKinds.ShipRoute, SelectableKinds.Street];
        Assert.Equal(yes ? [.. kinds, Animal] : kinds, RegistrySet.Current.Get(SelectableKinds.Registry).Entries.Select(e => e.Name));
        string[] overlays = [InfoOverlayKinds.Building, InfoOverlayKinds.Fight, InfoOverlayKinds.Soldier];
        Assert.Equal(yes ? [.. overlays, Stock] : overlays, RegistrySet.Current.Get(InfoOverlayKinds.Registry).Entries.Select(e => e.Name));
    }

    // an animal clicked, and the store's goods asked for by the overlays, with the mod and after it
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void OwnKinds(bool withMod, ModSet set)
    {
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        var all = new GridRect(0, 0, world.Map!.Width - 1, world.Map.Height - 1);
        var animals = new List<EntityId>();
        world.Query(EntityKind.Animal, all, animals);
        var animal = animals.First(a => world.TryGet<IEntityView>(a, out var e) && !e.Cell.IsNone
            && SelectionRules.Pick(world, 0, e.Cell, WorldHits.None).IsNone);
        Assert.True(world.TryGet<IEntityView>(animal, out var entity));
        var target = SelectionTarget.Of(Animal, animal);
        Assert.Equal((GameSelection.Other, Animal), (target.Kind, target.KindName));
        Assert.NotEqual(SelectionTarget.Of("othermod.animal", animal), target);
        var hits = WorldHits.None with { Others = new SelectableHits(target) };
        var s = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => world.Execute(c, 0).Accepted, SelectionDecisions.From(set.PresentationRules));
        // the ray's hit is selected where nothing before it in the order lies, with the mod's box; a building still comes first
        Assert.Equal(withMod, s.SelectAt(entity.Cell, hits));
        Assert.Equal(withMod ? target : SelectionTarget.None, s.Target);
        Assert.Equal(withMod ? AnimalBox : SelectionKind.None, s.Kind);
        Assert.Equal(withMod, SelectionRules.Exists(world, target));
        string Text(string key) => $"[{key}]";
        var tip = HoverTipRules.For(world, 0, entity.Cell, EntityId.None, EntityId.None, _ => true, Text, hits: hits);
        var name = ((AnimalDef)entity.Type!.Definition).Name;
        Assert.Equal(withMod, name.Length > 0 && tip.Text == name);
        if (withMod)
        {
            Assert.Equal(name, InfoBoxes.Read(world, s.Kind, target, "")!.Headline);
            // the markers' question finds the animal by the kind's defaults
            var marks = new SelectionMarksQuery(target, SelectionTarget.None, 0).Answer(world);
            Assert.Equal((true, entity.Cell), (marks.Exists, marks.Cell));
            // the selection ends with the animal
            Assert.False(SelectionRules.Exists(world, SelectionTarget.Of(Animal, new EntityId(long.MaxValue))));
        }
        Assert.True(s.SelectAt(Castle, hits));
        Assert.Equal((GameSelection.Building, SelectableKinds.Building), (s.Target.Kind, s.Target.KindName));

        // the overlays: the store's goods in the mod's table, beside the base game's part for the same building
        Assert.True(world.TryGet<IBuildingView>(s.Target.Id, out var store));
        var starts = new OverlaySeedQuery(0).Answer(world);
        Assert.Contains(starts.Buildings, b => b.Id == store.Id && b.Cell == store.Cell);
        var question = new OverlayQuestion(0)
        {
            Wanted = new OverlayWanted([store.Id], [], []) { Others = new Dictionary<string, EntityId[]> { [Stock] = [store.Id] } },
        };
        var content = question.Answer(world, null);
        Assert.Equal(store.Type!.Definition is BuildingDef d ? d.Name : null, content.Buildings[store.Id].Input.Name);
        var stock = content.Of<int>(Stock);
        if (withMod) Assert.Equal((1, store.OutputStock.Sum(g => g.Value)), (stock.Count, stock[store.Id]));
        else Assert.Empty(stock);
        // the same content answered again starts empty
        question.Wanted = OverlayWanted.None;
        Assert.Same(content, question.Answer(world, content));
        Assert.Empty(content.Buildings);
        Assert.Empty(stock);
    }

    // the castle's store box and a wood cutter's site, with the mod and after it
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Play(bool withMod, ModSet set)
    {
        var rules = set.PresentationRules;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        // the set's selection.box: the mod's layer while it is loaded, the base game's after it
        if (withMod) Assert.Equal(new[] { "selectionmod:SelectionMod.CutterBox" }, rules.Find("selection.box")!.Layers.Select(l => l.ToString()));
        else Assert.Null(rules.Find("selection.box"));
        var s = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => world.Execute(c, 0).Accepted, SelectionDecisions.From(rules));
        // the store box: the mod's action on its first hidden button, sending core.game's typed production toggle
        Assert.True(s.SelectAt(Castle));
        Assert.Equal(SelectionKind.Depot, s.Kind);
        Assert.Equal(new[] { GameActions.BuildingDestroy, withMod ? Toggle : null, null, null }, s.Actions);
        if (withMod)
        {
            Assert.Equal(Toggle, s.Press(1));
            Assert.Equal(new ToggleProduction(s.Target.Id.Value), s.Sent[^1]);
        }
        // the wood cutter's site: the mod's box by its rule, else the original's construction box
        Assert.True(MatchKit.Registry.TryGet(BaseKinds.Building, "woodCutter", out var wood));
        Assert.True(world.Execute(new PlaceBuilding(wood.OriginalId!.Value, Cutter.X, Cutter.Y), 0).Accepted);
        Assert.True(s.SelectAt(Cutter));
        // the layer over the base game's buildings gives the wood cutter's tip, and leaves every other building's to the next source
        string TipAt(MapPos cell) => HoverTipRules.For(world, 0, cell, EntityId.None, EntityId.None, _ => true, key => $"[{key}]").Text;
        Assert.Equal(withMod, TipAt(Cutter) == "[!selectionmod.cutter]");
        Assert.NotEqual("[!selectionmod.cutter]", TipAt(Castle));
        if (!withMod)
        {
            Assert.Equal(SelectionKind.Construction, s.Kind);
            return;
        }
        Assert.Equal(Box, s.Kind);
        Assert.Equal("infoboxBuildingDefault", InfoBoxes.ElementOf(s.Kind));
        Assert.Equal(new[] { GameActions.BuildingDestroy, Toggle, null, null }, s.Actions);
        var part = InfoBoxes.Read(world, s.Kind, s.Target, "")!;
        Assert.Equal(wood.Definition, part.Building);
        Assert.Equal(((BuildingDef)wood.Definition).Name, part.Headline);
        Assert.Equal(world.TryGet<IBuildingView>(s.Target.Id, out var site) ? site.Requests.Count : -1,
            (int)part.GetType().GetProperty("Requests")!.GetValue(part)!);
        Assert.Equal(Toggle, s.Press(1));
        Assert.Equal(new ToggleProduction(s.Target.Id.Value), s.Sent[^1]);
    }
}
