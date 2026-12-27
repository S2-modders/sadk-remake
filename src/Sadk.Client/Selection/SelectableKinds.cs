using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What a click asks a selectable kind (<see cref="SelectableKind.Pick"/>), on the thread that holds the world.
/// </summary>
[ModApi(Since = "0.4.1")]
public readonly record struct SelectablePick
{
    /// <summary>
    /// The live world (valid while the question is answered).
    /// </summary>
    public required IWorldView World { get; init; }

    /// <summary>
    /// The local player.
    /// </summary>
    public int Local { get; init; }

    /// <summary>
    /// The clicked cell, inside the map.
    /// </summary>
    public MapPos Cell { get; init; }

    /// <summary>
    /// The object the kind's own ray test hit (<see cref="SelectableKind.Ray"/>), none without one.
    /// </summary>
    public EntityId Hit { get; init; }

    /// <summary>
    /// What the mouse ray hit, by kind.
    /// </summary>
    public WorldHits Hits { get; init; }

    /// <summary>
    /// Whether a building has a render instance (the click asks once as if it had, once as if not); null: every one has.
    /// </summary>
    public Func<EntityId, bool>? Drawn { get; init; }
}

/// <summary>
/// What a selectable kind reads of the shown map on the main thread: the presentation's services and where a cell lies.
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class SelectableView(RenderServices services, Func<MapPos, Vector3> cellCentre)
{
    /// <summary>
    /// The map renderer's services by type: the drawn figures' places (<see cref="ICharacterPlaces"/>), the map objects'
    /// (<see cref="IObjectPlaces"/>), the buildings' (<see cref="Buildings.IBuildingPlaces"/>).
    /// </summary>
    public RenderServices Services { get; } = services;

    /// <summary>
    /// A cell's centre on the ground.
    /// </summary>
    public Vector3 CellCentre(MapPos cell) => cellCentre(cell);
}

/// <summary>
/// The mouse ray a selectable kind is asked with (<see cref="SelectableKind.Ray"/>), on the main thread.
/// </summary>
[ModApi(Since = "0.4.1")]
public readonly record struct SelectableRay
{
    /// <summary>
    /// The shown map.
    /// </summary>
    public required SelectableView View { get; init; }

    /// <summary>
    /// The camera's place, where the ray begins.
    /// </summary>
    public Vector3 Origin { get; init; }

    /// <summary>
    /// The ray's direction, a unit vector.
    /// </summary>
    public Vector3 Direction { get; init; }

    // what the original's own picks need besides (WorldPicks): the first object of the map-object list the ray meets, that list,
    // the grids and the ships' ground places
    internal MapObjectPickList.Entry? MapObject { get; init; }
    internal MapObjectPickList? List { get; init; }
    internal IMapView? Map { get; init; }
    internal ShipFeed? Ships { get; init; }
}

/// <summary>
/// What the markers of a selected object are made of (<see cref="SelectableKind.Ring"/>), on the main thread.
/// </summary>
[ModApi(Since = "0.4.1")]
public readonly record struct SelectableRing
{
    /// <summary>
    /// The shown map.
    /// </summary>
    public required SelectableView View { get; init; }

    /// <summary>
    /// The selected object.
    /// </summary>
    public EntityId Id { get; init; }

    /// <summary>
    /// The local player.
    /// </summary>
    public int Local { get; init; }

    /// <summary>
    /// What the world says of the object (<see cref="SelectableKind.Marks"/>), as of the last answer.
    /// </summary>
    public SelectionMarks Marks { get; init; }
}

/// <summary>
/// How a kind's markers on the ground follow its object.
/// </summary>
[ModApi(Since = "0.4.1")]
public enum SelectableRingMode
{
    /// <summary>
    /// The kind has no marker of its own: the clicked cell is marked where the shown box marks one (a street's).
    /// </summary>
    None,

    /// <summary>
    /// The markers are made when the selection changes.
    /// </summary>
    Fixed,

    /// <summary>
    /// The object moves: its markers are made every frame.
    /// </summary>
    Following,
}

/// <summary>
/// A kind of object a click on the world selects, an entry of <see cref="SelectableKinds.Registry"/>. The base game's five are
/// the original's (<c>Cursor::SelectAtCursor</c> S 00788370); a mod registers its own beside them, or puts another in the place
/// of one by its name.
/// <para>
/// Two threads ask a kind: <see cref="Pick"/>, <see cref="Exists"/>, <see cref="Owner"/>, <see cref="Cell"/>,
/// <see cref="Resolve"/>, <see cref="Box"/>, <see cref="Tip"/> and <see cref="Marks"/> read the live world on the thread that
/// holds it and touch nothing of Godot; <see cref="Ray"/>, <see cref="Bounds"/> and <see cref="Ring"/> run on the main thread and
/// read the shown map alone. A kind keeps no state between them.
/// </para>
/// <code><![CDATA[
/// public sealed class Animals : SelectableKind
/// {
///     public override EntityId Ray(in SelectableRay ray) => NearestAnimal(ray);
///     public override string? Box(in SelectionBoxQuery q) => "mymod.animal";
/// }
/// ctx.Register(SelectableKinds.Registry, "mymod.animal", new Animals(), after: SelectableKinds.Street);
/// ]]></code>
/// A target of the kind is <see cref="SelectionTarget.Of"/> with its name; <see cref="SelectionTarget.KindName"/> tells it from
/// another's.
/// </summary>
[ModApi(Since = "0.4.1")]
public abstract class SelectableKind
{
    /// <summary>
    /// The object of this kind a click selects, none to leave the click to the next kind. The default: the object the kind's ray
    /// test hit, while it exists.
    /// </summary>
    [ReadsWorld]
    public virtual EntityId Pick(in SelectablePick pick) => pick.Hit.IsValid && Exists(pick.World, pick.Hit) ? pick.Hit : EntityId.None;

    /// <summary>
    /// Whether the object is in the world: the selection of one that is gone ends. The default: an entity of that id.
    /// </summary>
    [ReadsWorld]
    public virtual bool Exists(IWorldView world, EntityId id) => world.TryGet<IEntityView>(id, out _);

    /// <summary>
    /// The object's owner, −1 for none. The default: the entity's.
    /// </summary>
    [ReadsWorld]
    public virtual int Owner(IWorldView world, EntityId id) => world.TryGet<IEntityView>(id, out var e) ? e.Owner : -1;

    /// <summary>
    /// The object's cell, <see cref="MapPos.None"/> for none. The default: the entity's.
    /// </summary>
    [ReadsWorld]
    public virtual MapPos Cell(IWorldView world, EntityId id) => world.TryGet<IEntityView>(id, out var e) ? e.Cell : MapPos.None;

    /// <summary>
    /// What the menu selects when an object of this kind is the game's selection. The default: the object itself; the base game's
    /// ship becomes its route or its building site.
    /// </summary>
    [ReadsWorld]
    public virtual SelectionTarget Resolve(IWorldView world, SelectionTarget target) => target;

    /// <summary>
    /// The info box the object opens by its name in <see cref="InfoBoxes.Registry"/>, null for none: what the base game's
    /// <c>selection.box</c> answers for the kind (<see cref="ISelectionBoxRule"/>, whose layers come before it). An object without
    /// a box stays selected, with its marker.
    /// </summary>
    [ReadsWorld]
    public virtual string? Box(in SelectionBoxQuery query) => null;

    /// <summary>
    /// The hover tip of the object a click here would select, null to leave the tip to the other sources
    /// (<see cref="HoverTips.Selectable"/>).
    /// </summary>
    [ReadsWorld]
    public virtual HoverTip? Tip(in HoverTipQuery query, EntityId id) => null;

    /// <summary>
    /// What the object's markers need of the world, asked again with every tick while it is selected. The default: whether it
    /// exists, its owner and its cell.
    /// </summary>
    [ReadsWorld]
    public virtual SelectionMarks Marks(IWorldView world, EntityId id, int local) =>
        Exists(world, id) ? SelectionMarks.None with { Exists = true, Owner = Owner(world, id), Cell = Cell(world, id) } : SelectionMarks.None;

    /// <summary>
    /// The object of this kind the mouse ray hits, none without one: asked every frame while the mouse is over the world. The
    /// default: none (a kind picked by its cell alone).
    /// </summary>
    public virtual EntityId Ray(in SelectableRay ray) => EntityId.None;

    /// <summary>
    /// The object's box in the world, null when it is not drawn: what the selection's picture frames. The default: the box of the
    /// map object of that id.
    /// </summary>
    public virtual Aabb? Bounds(SelectableView view, EntityId id) => view.Services.Get<IObjectPlaces>()?.WorldBounds(new ObjectId(id.Value));

    /// <summary>
    /// How the object's markers follow it.
    /// </summary>
    public virtual SelectableRingMode RingMode => SelectableRingMode.Fixed;

    /// <summary>
    /// The object's markers on the ground, added to <paramref name="into"/> (the scene shows the first
    /// <see cref="SelectionRingRules.MaxMarkers"/>). The default, for an object that exists: one around its box, else one on its
    /// cell, in the enemies' style for another player's.
    /// </summary>
    public virtual void Ring(in SelectableRing ring, List<SelectionRingRules.Marker> into)
    {
        if (!ring.Marks.Exists) return;
        int style = SelectionRingRules.Style(ring.Marks.Owner >= 0 && ring.Marks.Owner != ring.Local);
        if (Bounds(ring.View, ring.Id) is { } box) into.Add(BoxMarker(box, style));
        else if (!ring.Marks.Cell.IsNone) into.Add(CellMarker(ring.View, ring.Marks.Cell, style));
    }

    /// <summary>
    /// Whether the markers stay on the object that was clicked when <see cref="Resolve"/> makes another the selection (the base
    /// game's ship, marked while its route's box is shown).
    /// </summary>
    public virtual bool MarksClicked => false;

    /// <summary>
    /// A marker around a box: at its centre, as wide as the larger of its x and z sizes.
    /// </summary>
    protected static SelectionRingRules.Marker BoxMarker(Aabb box, int style = 1)
    {
        var (centre, size) = SelectionRingRules.OfBox(box);
        return new(centre, size, style, EntityId.None);
    }

    /// <summary>
    /// A marker on a cell, of the original's size for one (<see cref="SelectionRingRules.CellSize"/>).
    /// </summary>
    protected static SelectionRingRules.Marker CellMarker(SelectableView view, MapPos cell, int style = 1) =>
        new(view.CellCentre(cell), SelectionRingRules.CellSize, style, EntityId.None);
}

/// <summary>
/// A selectable kind over another, every answer the one below's: a mod changes a kind of the base game by overriding what it
/// changes.
/// <code><![CDATA[
/// public sealed class CutterTip(SelectableKind below) : SelectableKindLayer(below)
/// {
///     public override HoverTip? Tip(in HoverTipQuery q, EntityId id) => IsCutter(q.World, id) ? new HoverTip(...) : base.Tip(q, id);
/// }
/// ctx.Wrap(SelectableKinds.Registry, SelectableKinds.Building, below => new CutterTip(below));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4.1")]
public abstract class SelectableKindLayer(SelectableKind below) : SelectableKind
{
    /// <summary>
    /// The kind below.
    /// </summary>
    protected SelectableKind Below { get; } = below;

    /// <inheritdoc/>
    [ReadsWorld]
    public override EntityId Pick(in SelectablePick pick) => Below.Pick(in pick);

    /// <inheritdoc/>
    [ReadsWorld]
    public override bool Exists(IWorldView world, EntityId id) => Below.Exists(world, id);

    /// <inheritdoc/>
    [ReadsWorld]
    public override int Owner(IWorldView world, EntityId id) => Below.Owner(world, id);

    /// <inheritdoc/>
    [ReadsWorld]
    public override MapPos Cell(IWorldView world, EntityId id) => Below.Cell(world, id);

    /// <inheritdoc/>
    [ReadsWorld]
    public override SelectionTarget Resolve(IWorldView world, SelectionTarget target) => Below.Resolve(world, target);

    /// <inheritdoc/>
    [ReadsWorld]
    public override string? Box(in SelectionBoxQuery query) => Below.Box(in query);

    /// <inheritdoc/>
    [ReadsWorld]
    public override HoverTip? Tip(in HoverTipQuery query, EntityId id) => Below.Tip(in query, id);

    /// <inheritdoc/>
    [ReadsWorld]
    public override SelectionMarks Marks(IWorldView world, EntityId id, int local) => Below.Marks(world, id, local);

    /// <inheritdoc/>
    public override EntityId Ray(in SelectableRay ray) => Below.Ray(in ray);

    /// <inheritdoc/>
    public override Aabb? Bounds(SelectableView view, EntityId id) => Below.Bounds(view, id);

    /// <inheritdoc/>
    public override SelectableRingMode RingMode => Below.RingMode;

    /// <inheritdoc/>
    public override void Ring(in SelectableRing ring, List<SelectionRingRules.Marker> into) => Below.Ring(in ring, into);

    /// <inheritdoc/>
    public override bool MarksClicked => Below.MarksClicked;
}

/// <summary>
/// The kinds of objects a click selects, in the order a click tries them (docs/remake/mods.md §14.5): core.game registers the
/// original's five (<see cref="Register"/>, orders 100 to 500), a mod its own by a number or by <c>before</c> and <c>after</c>.
/// </summary>
[ModApi(Since = "0.4.1")]
public static class SelectableKinds
{
    /// <summary>
    /// The kinds by name, lower order tried first.
    /// </summary>
    public static readonly RegistryKey<SelectableKind> Registry = new("core.game.selectableKinds");

    /// <summary>
    /// The names of the base game's kinds (<see cref="GameSelection"/>'s members that a click selects).
    /// </summary>
    public const string Flag = "core.game.flag", Building = "core.game.building", Ship = "core.game.ship", ShipRoute = "core.game.shipRoute",
        Street = "core.game.street";

    /// <summary>
    /// The name of <see cref="GameSelection.Settler"/>, which the original's selection can hold and no click selects: no entry.
    /// </summary>
    public const string Settler = "core.game.settler";

    /// <summary>
    /// Registers the base game's kinds for <paramref name="to"/> (core.game's client entry point; a test or a tool without a client
    /// mod set for an owner of its choice), in the order of <c>Cursor::SelectAtCursor</c> S 00788370.
    /// </summary>
    public static void Register(Registrar to)
    {
        foreach (var (name, kind, order) in Base) to.Register(Registry, name, kind, order);
    }

    static readonly (string Name, SelectableKind Kind, int Order)[] Base =
    [
        (Flag, new FlagSelectable(), 100), (Building, new BuildingSelectable(), 200), (Ship, new ShipSelectable(), 300),
        (ShipRoute, new ShipRouteSelectable(), 400), (Street, new StreetSelectable(), 500),
    ];

    /// <summary>
    /// The kind of a selected object, null for none selected and for a kind that is not registered (its mod is gone).
    /// </summary>
    public static SelectableKind? Of(SelectionTarget target) => target.KindName is { } name ? Find(name) : null;

    /// <summary>
    /// The kind of a name, null when none has it.
    /// </summary>
    public static SelectableKind? Find(string name) => Now.ByName.GetValueOrDefault(name);

    // the name of a member of the enum, null for none and for a mod's kind, whose target carries its name
    internal static string? NameOf(GameSelection kind) => kind switch
    {
        GameSelection.Building => Building,
        GameSelection.Flag => Flag,
        GameSelection.Settler => Settler,
        GameSelection.Street => Street,
        GameSelection.Ship => Ship,
        GameSelection.ShipRoute => ShipRoute,
        _ => null,
    };

    // the enum's member of a base game's name, None for a mod's
    internal static GameSelection MemberOf(string name) => name switch
    {
        Building => GameSelection.Building,
        Flag => GameSelection.Flag,
        Settler => GameSelection.Settler,
        Street => GameSelection.Street,
        Ship => GameSelection.Ship,
        ShipRoute => GameSelection.ShipRoute,
        _ => GameSelection.None,
    };

    /// <summary>
    /// What the scene's markers are made for: the menu's target, or the object clicked for a kind that keeps it marked
    /// (<see cref="SelectableKind.MarksClicked"/>).
    /// </summary>
    internal static SelectionTarget Marked(SelectionTarget target, SelectionTarget scene) => Of(scene) is { MarksClicked: true } ? scene : target;

    // the kinds of the current scope's registry, made once per snapshot; the base game's where none are registered (a test or a
    // tool without core.game's client mod). Read by both threads
    internal sealed class Kinds
    {
        public readonly (string Name, SelectableKind Kind)[] InOrder;
        public readonly Dictionary<string, SelectableKind> ByName;

        // every kind is the base game's own, so none has a tip here (HoverTips.Selectable)
        public readonly bool BaseOnly;

        public Kinds(IReadOnlyList<RegistryEntry<SelectableKind>> entries)
        {
            InOrder = entries.Count > 0 ? entries.Select(e => (e.Name, e.Value)).ToArray() : Base.Select(b => (b.Name, b.Kind)).ToArray();
            ByName = InOrder.ToDictionary(e => e.Name, e => e.Kind, StringComparer.Ordinal);
            BaseOnly = InOrder.All(e => Array.Exists(Base, b => ReferenceEquals(b.Kind, e.Kind)));
        }
    }

    // held by the registry's list of entries, so that nothing here keeps a mod's kind after it is unloaded
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<RegistryEntry<SelectableKind>>, Kinds> made = new();

    internal static Kinds Now => made.GetValue(RegistrySet.Current.Get(Registry).Entries, static e => new Kinds(e));
}

/// <summary>
/// The objects of kinds beyond the base game's that the mouse ray hit (<see cref="WorldHits.Others"/>), in the kinds' order, one
/// at most of each kind: a value, equal to another with the same objects.
/// </summary>
[ModApi(Since = "0.4.1")]
public readonly struct SelectableHits : IEquatable<SelectableHits>
{
    readonly SelectionTarget[]? hits;

    public SelectableHits(params ReadOnlySpan<SelectionTarget> targets) => hits = targets.Length == 0 ? null : targets.ToArray();

    /// <summary>
    /// How many kinds were hit.
    /// </summary>
    public int Count => hits?.Length ?? 0;

    /// <summary>
    /// The hit at a place of the order.
    /// </summary>
    public SelectionTarget this[int index] => (hits ?? [])[index];

    /// <summary>
    /// The object of a kind that was hit, none without one.
    /// </summary>
    public EntityId Of(string kind)
    {
        if (hits is not null)
            foreach (var h in hits)
                if (h.KindName == kind) return h.Id;
        return EntityId.None;
    }

    internal bool Same(List<SelectionTarget> targets) =>
        targets.Count == Count && (hits is null || System.Runtime.InteropServices.CollectionsMarshal.AsSpan(targets).SequenceEqual(hits));

    /// <inheritdoc/>
    public bool Equals(SelectableHits other) => hits.AsSpan().SequenceEqual(other.hits);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is SelectableHits h && Equals(h);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var h in hits.AsSpan()) hash.Add(h);
        return hash.ToHashCode();
    }

    public static bool operator ==(SelectableHits a, SelectableHits b) => a.Equals(b);

    public static bool operator !=(SelectableHits a, SelectableHits b) => !a.Equals(b);
}
