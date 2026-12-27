using Core.Game.Rendering.Characters;
using Core.Game.Rendering.InfoMaps;
using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace SelectionMod;

/// <summary>
/// A selectable kind of the mod's own (<see cref="SelectableKinds.Registry"/>): a click on an animal selects it. The mouse ray
/// meets the figure by its place and its top, a marker follows it, the hover tip names it, and it opens the mod's box
/// <see cref="Box"/> with its name as the headline.
/// </summary>
public sealed class AnimalSelectable : SelectableKind
{
    public const string Name = "selectionmod.animal", BoxName = "selectionmod.animalBox";

    // how near the ray must pass a figure's middle, in the world's units (a cell is six wide)
    const float Reach = 2.5f;

    public override EntityId Ray(in SelectableRay ray)
    {
        if (ray.View.Services.Get<ICharacterPlaces>() is not { } places) return EntityId.None;
        var hit = EntityId.None;
        float nearest = float.MaxValue;
        foreach (var figure in places.Records)
        {
            if (figure.Spec.Family != CharacterFamily.Animal || !figure.Drawn || !places.TryTop(figure.Id, out var top)) continue;
            var to = (figure.Transform.Origin + top) / 2 - ray.Origin;
            float along = to.Dot(ray.Direction);
            if (along <= 0 || along >= nearest || (to - ray.Direction * along).Length() > Reach) continue;
            (hit, nearest) = (new EntityId(figure.Id), along);
        }
        return hit;
    }

    [ReadsWorld]
    public override string? Box(in SelectionBoxQuery query) => BoxName;

    [ReadsWorld]
    public override HoverTip? Tip(in HoverTipQuery query, EntityId id) => new HoverTip(NameOf(query.World, id), true, EntityId.None);

    public override SelectableRingMode RingMode => SelectableRingMode.Following;

    public override void Ring(in SelectableRing ring, List<SelectionRingRules.Marker> into)
    {
        if (ring.View.Services.Get<ICharacterPlaces>()?.Position(ring.Id.Value) is { } at)
            into.Add(new(at, SelectionRingRules.CellSize, 1, EntityId.None));
    }

    [ReadsWorld]
    internal static string NameOf(IWorldView world, EntityId id) =>
        world.TryGet<IEntityView>(id, out var e) && e.Type?.Definition is AnimalDef animal ? animal.Name : "";
}

/// <summary>
/// A layer over the base game's buildings: a wood cutter's hover tip is the mod's text, everything else what the kind below says.
/// </summary>
public sealed class CutterTip(SelectableKind below) : SelectableKindLayer(below)
{
    public const string Text = "!selectionmod.cutter";

    [ReadsWorld]
    public override HoverTip? Tip(in HoverTipQuery query, EntityId id) =>
        query.World.TryGet<IBuildingView>(id, out var b) && b.Type?.Key == "woodCutter"
            ? new HoverTip(query.Text(Text), true, EntityId.None) : base.Tip(in query, id);
}

/// <summary>
/// A layer over the base game's building overlays: they stand on the layer <c>btInfoMap3</c> switches, all of them.
/// </summary>
public sealed class MilitaryLayer(InfoOverlayKind below) : InfoOverlayKindLayer(below)
{
    public override Control? Make(InfoOverlay overlay, in OverlayStart start)
    {
        var view = base.Make(overlay, in start);
        overlay.Category = InfoOverlayKinds.Military;
        return view;
    }
}

/// <summary>
/// The animal box's content: the animal's name as the headline.
/// </summary>
public sealed class AnimalShown : BoxContent
{
    [ReadsWorld]
    public override void Read(IWorldView world, SelectionTarget target, int local)
    {
        base.Read(world, target, local);
        Headline = AnimalSelectable.NameOf(world, target.Id);
    }
}

/// <summary>
/// The animal box's shown part.
/// </summary>
public sealed class AnimalPart : InfoBoxPart<AnimalShown>;

/// <summary>
/// An info overlay kind of the mod's own (<see cref="InfoOverlayKinds.Registry"/>): over every store of the local player the
/// number of goods in it, always on.
/// </summary>
public sealed class StockOverlays : InfoOverlayKind
{
    public const string Name = "selectionmod.stock";

    public override void Apply(SimEvent e, IInfoOverlays overlays)
    {
        if (e is BuildingAdded b && b.Owner == Scene!.Local && b.Type?.Definition is BuildingDef { Depot: true })
            overlays.Add(new OverlayStart { Id = b.Id, Cell = b.Cell });
    }

    public override Control Make(InfoOverlay overlay, in OverlayStart start)
    {
        overlay.Lift = 0.12f;
        var label = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", 28);
        label.AddThemeConstantOverride("outline_size", 8);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        return label;
    }

    public override void Fill(InfoOverlay overlay, OverlayContent content)
    {
        if (content.Of<int>(Name).TryGetValue(overlay.Id, out int goods) && overlay.View is Label label && label.Text != $"{goods}") label.Text = $"{goods}";
    }

    [ReadsWorld]
    public override void Seed(IWorldView world, int local, List<OverlayStart> into)
    {
        if (world.Map is not { } map) return;
        var ids = new List<EntityId>();
        world.Query(EntityKind.Building, new GridRect(0, 0, map.Width - 1, map.Height - 1), ids);
        foreach (var id in ids)
            if (world.TryGet<IBuildingView>(id, out var b) && b.Owner == local && b.Type?.Definition is BuildingDef { Depot: true })
                into.Add(new OverlayStart { Id = id, Cell = b.Cell });
    }

    [ReadsWorld]
    public override void Answer(in OverlayAsk ask)
    {
        var stock = ask.Content.Of<int>(Name);
        foreach (var id in ask.Ids)
            if (ask.World.TryGet<IBuildingView>(id, out var b)) stock[id] = b.OutputStock.Sum(s => s.Value);
    }
}
