using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Selection;

// The base game's selectable kinds (SelectableKinds.Register), each the original's test of its kind: the click's
// (Cursor::SelectAtCursor S 00788370), the box's (MenuSelection_ComputeSelectionKind S 006156a0, ingame-ui.md §3.6) and the
// markers' (CMapRenderer::UpdateSelectionMarkers S 00689500, SelectionRingRules). Their hover tips are sources of their own
// (HoverTips), in the original's order.

/// <summary>
/// A flag: the local player's on the clicked cell (<c>FindLocalPlayerFlagAtCell</c> S 00787bf0, <c>NNet::System::FindFlagAt</c>);
/// its cell is marked.
/// </summary>
sealed class FlagSelectable : SelectableKind
{
    [ReadsWorld]
    public override EntityId Pick(in SelectablePick pick)
    {
        var flag = pick.World.Map!.ObjectAt(pick.Cell, EntityKind.Flag);
        return flag.IsValid && pick.World.TryGet<IFlagView>(flag, out var f) && f.Owner == pick.Local ? flag : EntityId.None;
    }

    [ReadsWorld]
    public override bool Exists(IWorldView world, EntityId id) => world.TryGet<IFlagView>(id, out _);

    [ReadsWorld]
    public override string? Box(in SelectionBoxQuery q) =>
        q.World.TryGet<IFlagView>(q.Target.Id, out var f) && f.Owner == q.Local ? SelectionKind.Flag : SelectionKind.None;

    [ReadsWorld]
    public override SelectionMarks Marks(IWorldView world, EntityId id, int local) =>
        world.TryGet<IFlagView>(id, out var f) ? SelectionMarks.None with { Exists = true, Cell = f.Cell } : SelectionMarks.None;

    public override void Ring(in SelectableRing ring, List<SelectionRingRules.Marker> into)
    {
        if (ring.Marks.Exists) into.Add(CellMarker(ring.View, ring.Marks.Cell));
    }
}

/// <summary>
/// A building of any owner: the one the ray hits (<c>PickVisibleEntityAtMouse</c> S 00787cc0), else the one on or next to the
/// clicked cell that has a render instance (<c>PickSelectableEntityAtCell</c> S 00787f40, <see cref="SelectionRules.BuildingAtOrAdjacent"/>);
/// its render instance's box is marked, another player's in the enemies' style.
/// </summary>
sealed class BuildingSelectable : SelectableKind
{
    public override EntityId Ray(in SelectableRay ray) =>
        ray.List is { } list ? WorldPicks.Building(ray.MapObject, list, ray.Map) : EntityId.None;

    [ReadsWorld]
    public override EntityId Pick(in SelectablePick pick)
    {
        if (pick.Hit.IsValid) return pick.Hit;
        var building = SelectionRules.BuildingAtOrAdjacent(pick.World, pick.Cell);
        return building.IsValid && (pick.Drawn?.Invoke(building) ?? true) ? building : EntityId.None;
    }

    [ReadsWorld]
    public override bool Exists(IWorldView world, EntityId id) => world.TryGet<IBuildingView>(id, out _);

    [ReadsWorld]
    public override string? Box(in SelectionBoxQuery q) =>
        q.World.TryGet<IBuildingView>(q.Target.Id, out var b) ? SelectionRules.BuildingKind(q.World, q.Local, b) : SelectionKind.None;

    [ReadsWorld]
    public override SelectionMarks Marks(IWorldView world, EntityId id, int local) =>
        world.TryGet<IBuildingView>(id, out var b) ? SelectionMarks.None with { Exists = true, Owner = b.Owner } : SelectionMarks.None;

    public override Aabb? Bounds(SelectableView view, EntityId id) => view.Services.Get<IBuildingPlaces>()?.WorldBounds(id.Value);

    public override void Ring(in SelectableRing ring, List<SelectionRingRules.Marker> into)
    {
        if (Bounds(ring.View, ring.Id) is not { } box) return;
        var m = ring.Marks;
        into.Add(BoxMarker(box, SelectionRingRules.Style(m.Exists && m.Owner >= 0 && m.Owner != ring.Local)));
    }
}

/// <summary>
/// A ship of any owner the ray hits (<c>PickShipAtMouse</c> S 00787a30, <c>NNavy::System::FindShipByUnique</c>); it stays marked
/// while its route's or its slipway's box is shown.
/// </summary>
sealed class ShipSelectable : SelectableKind
{
    public override EntityId Ray(in SelectableRay ray) => ray.View.Services.Get<ICharacterPlaces>() is { } characters
        ? WorldPicks.Ship(characters, ray.Ships, ray.Origin, ray.Direction, PresentationClock.Current.Game) : EntityId.None;

    [ReadsWorld]
    public override bool Exists(IWorldView world, EntityId id) => world.TryGet<IShipView>(id, out _);

    // MenuSelection_MakeUniqueFromState S 00615a10: a ship on a route (Movement +0x80 valid) selects the route
    // (Selection::SelectShipRoute); else one whose construction names a building (Construction +0x28, the ship-building site while
    // it is on the slipway) that building (Selection::SelectBuilding)
    [ReadsWorld]
    public override SelectionTarget Resolve(IWorldView world, SelectionTarget target)
    {
        if (!world.TryGet<IShipView>(target.Id, out var ship)) return target;
        if (ship.Route.IsValid) return new(GameSelection.ShipRoute, ship.Route);
        if (ship.Shipyard.IsValid) return new(GameSelection.Building, ship.Shipyard);
        return target;
    }

    [ReadsWorld]
    public override string? Box(in SelectionBoxQuery q) =>
        q.World.TryGet<IShipView>(q.Target.Id, out var ship) && ship.Owner == q.Local ? SelectionKind.Ship : SelectionKind.None;

    [ReadsWorld]
    public override SelectionMarks Marks(IWorldView world, EntityId id, int local)
    {
        if (!world.TryGet<IShipView>(id, out var ship)) return SelectionMarks.None;
        return world.TryGet<IShipRouteView>(ship.Route, out var r) && r.Path.Count > 0
            ? new SelectionMarks(true, -1, MapPos.None, true, r.Path[0], r.Path[^1], Array.Empty<EntityId>())
            : SelectionMarks.None with { Exists = true };
    }

    public override SelectableRingMode RingMode => SelectableRingMode.Following;

    public override bool MarksClicked => true;

    public override void Ring(in SelectableRing ring, List<SelectionRingRules.Marker> into) => NavyRing.Add(GameSelection.Ship, ring, into);
}

/// <summary>
/// A sea route one of whose buoys the ray hits (<c>PickShipRouteAtMouse</c> S 00787b00).
/// </summary>
sealed class ShipRouteSelectable : SelectableKind
{
    public override EntityId Ray(in SelectableRay ray) => WorldPicks.Route(ray.MapObject);

    [ReadsWorld]
    public override bool Exists(IWorldView world, EntityId id) => world.TryGet<IShipRouteView>(id, out _);

    // its harbour A is set and the local player's, or else its harbour B
    [ReadsWorld]
    public override string? Box(in SelectionBoxQuery q)
    {
        if (!q.World.TryGet<IShipRouteView>(q.Target.Id, out var route)) return SelectionKind.None;
        return OwnsHarbour(q.World, route.HarbourA, q.Local) || OwnsHarbour(q.World, route.HarbourB, q.Local) ? SelectionKind.ShipRoute : SelectionKind.None;
    }

    // a set harbour whose owner (Harbor +0x08) is the player
    [ReadsWorld]
    static bool OwnsHarbour(IWorldView world, EntityId harbour, int player) =>
        harbour.IsValid && world.TryGet<IEntityView>(harbour, out var h) && h.Owner == player;

    [ReadsWorld]
    public override SelectionMarks Marks(IWorldView world, EntityId id, int local)
    {
        if (!world.TryGet<IShipRouteView>(id, out var route) || route.Path.Count == 0) return SelectionMarks.None;
        var own = new List<EntityId>();
        foreach (var ship in route.Ships)
            if (world.TryGet<IShipView>(ship, out var s) && s.Owner == local) own.Add(ship);
        return new SelectionMarks(true, -1, MapPos.None, true, route.Path[0], route.Path[^1], own);
    }

    public override SelectableRingMode RingMode => SelectableRingMode.Following;

    public override bool MarksClicked => true;

    public override void Ring(in SelectableRing ring, List<SelectionRingRules.Marker> into) => NavyRing.Add(GameSelection.ShipRoute, ring, into);
}

/// <summary>
/// The local player's street on the clicked cell when it has both flags (<c>NNet::Street::HasBothFlags</c>); the clicked cell is
/// marked, by the street's box.
/// </summary>
sealed class StreetSelectable : SelectableKind
{
    [ReadsWorld]
    public override EntityId Pick(in SelectablePick pick)
    {
        var street = pick.World.Map!.ObjectAt(pick.Cell, EntityKind.Street);
        return street.IsValid && pick.World.View<IStreetNetView>()?.Street(street) is { } s && s.Owner == pick.Local ? street : EntityId.None;
    }

    [ReadsWorld]
    public override bool Exists(IWorldView world, EntityId id) => world.View<IStreetNetView>()?.Street(id) is not null;

    [ReadsWorld]
    public override string? Box(in SelectionBoxQuery q) =>
        q.World.View<IStreetNetView>()?.Street(q.Target.Id) is { } s && s.Owner == q.Local ? SelectionKind.Street : SelectionKind.None;

    public override SelectableRingMode RingMode => SelectableRingMode.None;
}

// the markers of a ship or a sea route with the ships' drawn places
static class NavyRing
{
    public static void Add(GameSelection kind, in SelectableRing ring, List<SelectionRingRules.Marker> into)
    {
        var view = ring.View;
        // a ship's drawn place: its world matrix's translation (the character record's)
        Vector3? ShipAt(EntityId ship) => view.Services.Get<ICharacterPlaces>()?.Get(ship.Value) is { } r ? r.Transform.Origin : null;
        if (SelectionRingRules.NavyMarkers(ring.Marks, new SelectionTarget(kind, ring.Id), ShipAt, view.CellCentre) is { } markers) into.AddRange(markers);
    }
}
