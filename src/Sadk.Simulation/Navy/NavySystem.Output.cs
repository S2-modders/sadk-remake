using Core.Game.Sacrifices;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Navy;

/// <remarks>
/// <para>
/// What the presentation draws of the ships and routes besides the ships' motion (docs/remake/sim-boundary.md §4.4): each
/// ship's render inputs (<see cref="ShipRenderInputsChanged"/>) and whether a route is served
/// (<see cref="ShipRouteServedChanged"/>), announced where they changed. A ship is marked where its inputs are written (the
/// setters of <see cref="Ship.State"/>, <see cref="Ship.RemainingMain"/> and <see cref="Ship.RemainingFrame"/>, and its added
/// event), and every ship where the sacrifice tables changed, which its buffs follow; the routes are compared every time: a
/// route's ship list is an open list a mod may write directly, and there are as many routes as the harbours allow, not as the
/// match grows.
/// </para>
/// </remarks>
public sealed partial class NavySystem : IRenderInputSource, IStreamSource<ShipRenderInputs>
{
    StreamAnnouncer<ShipRenderInputs>? inputsStream;

    // the ships' render-input stream (docs/remake/mod-api.md §5.3): announced by the navy's own walk, the direct path
    StreamAnnouncer<ShipRenderInputs> InputsStream => inputsStream ??= World.Stream<ShipRenderInputs>();

    /// <inheritdoc/>
    public bool TryValuesOf(EntityId ship, out ShipRenderInputs values)
    {
        if (shipById.TryGetValue(ship, out var s))
        {
            values = RenderInputsOf(s);
            return true;
        }
        values = default;
        return false;
    }

    /// <inheritdoc/>
    public void ListStreamed(List<EntityId> into)
    {
        for (int i = 0; i < ships.Count; i++) into.Add(ships[i].Id);
    }

    /// <summary>
    /// The navy announces its ships' render inputs itself, from its marks (<see cref="AnnounceMarkedRenderInputs"/>).
    /// </summary>
    public bool AnnouncesItself => true;

    // the ships marked since the last announcement, in the order they were marked: the presentation's bookkeeping, neither saved
    // nor hashed
    readonly List<Ship> marked = new();

    /// <summary>
    /// Marks a ship for the next announcement: a source of its render inputs was written (what a mod's buff tests,
    /// <see cref="IShipBuff"/>). Only bookkeeping.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public void MarkRenderInputs(Ship s)
    {
        if (s.RenderMarked) return;
        s.RenderMarked = true;
        marked.Add(s);
    }

    /// <summary>
    /// A ship's render inputs now, each as <see cref="IShipView"/> answers it. Only reads.
    /// </summary>
    [ModApi(Since = "0.3")]
    public static ShipRenderInputs RenderInputsOf(Ship s) => new(s.State, s.RemainingMain, s.RemainingFrame)
    {
        Buffs = s.Navy?.BuffsOf(s) ?? default,
    };

    BuffSet<IShipBuff>? buffKinds;
    SacrificeModifierSet? buffModifiers;
    // the sacrifice tables' version at the last announcement
    int sacrificeVersion;

    /// <summary>
    /// The ship buffs of the match (<see cref="IShipBuff"/>, resolved once): the original's two and a mod's after them.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public BuffSet<IShipBuff> BuffKinds => buffKinds ??= BuffSet<IShipBuff>.Resolve(World.Named, ShipBuffNames.Registry, ShipBuffNames.Base);

    /// <summary>
    /// The buffs a ship has now: every <see cref="IShipBuff"/> of the match over its owner's sacrifice modifiers. Only reads.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public CarriedBuffs BuffsOf(Ship s)
    {
        var kinds = BuffKinds;
        var sacrifices = World.TryGetSystem<SacrificeSystem>(out var system) ? system : null;
        buffModifiers ??= sacrifices?.ModifierKinds ?? SacrificeModifierSet.Resolve(World.Named);
        var modifiers = new OwnerModifiers(buffModifiers, sacrifices, s.Owner);
        ulong holds = 0;
        for (int i = 0; i < kinds.Count; i++)
            if (kinds[i].Holds(s, modifiers)) holds |= 1ul << i;
        return new CarriedBuffs(holds);
    }

    /// <summary>
    /// Whether a route is served now: one of the ships assigned to it is a live ship (what <c>S2CG::RouteBuoy::Tick</c>
    /// S 006dbd10 tests of the route's references at +0x58 for every buoy on every logic tick). Only reads.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool IsServed(ShipRoute route)
    {
        var assigned = route.Ships;
        for (int i = 0; i < assigned.Count; i++)
            if (shipById.ContainsKey(assigned[i])) return true;
        return false;
    }

    /// <summary>
    /// <see cref="ShipRenderInputsChanged"/> for every ship, in the ships' order, whose inputs differ from those it announced
    /// last, then <see cref="ShipRouteServedChanged"/> for every route, in the routes' order, whose being served changed
    /// (<see cref="Ship.InputsSlot"/>, <see cref="ShipRoute.AnnouncedServed"/>, the presentation's bookkeeping: neither saved
    /// nor hashed). Only reads the world.
    /// </summary>
    public void AnnounceRenderInputs()
    {
        for (int i = 0; i < marked.Count; i++) marked[i].RenderMarked = false;
        marked.Clear();
        for (int i = 0; i < ships.Count; i++) Announce(ships[i]);
        AnnounceRoutes();
    }

    /// <summary>
    /// <see cref="AnnounceRenderInputs"/> for the ships marked since the last announcement, in the order they were marked, those
    /// still afloat in the navy (all of them when the sacrifice tables changed: the buffs); then every route. With
    /// <see cref="World.CheckRenderInputMarks"/> the other ships are compared as well.
    /// </summary>
    public void AnnounceMarkedRenderInputs()
    {
        if (World.TryGetSystem<SacrificeSystem>(out var sacrifices) && sacrifices.ModifiersVersion is var version && version != sacrificeVersion)
        {
            sacrificeVersion = version;
            for (int i = 0; i < ships.Count; i++) MarkRenderInputs(ships[i]);
        }
        for (int i = 0; i < marked.Count; i++)
        {
            var s = marked[i];
            s.RenderMarked = false;
            if (shipById.TryGetValue(s.Id, out var live) && live == s) Announce(s);
        }
        marked.Clear();
        AnnounceRoutes();
        if (!World.CheckRenderInputMarks) return;
        for (int i = 0; i < ships.Count; i++)
        {
            var s = ships[i];
            if (!s.InputsSlot.Holds(RenderInputsOf(s)))
                throw new InvalidOperationException($"after tick {World.Tick}: {s} has the render inputs {RenderInputsOf(s)}, announced {s.InputsSlot.Last}, unmarked");
        }
    }

    void Announce(Ship s) => InputsStream.Announce(s.Id, ref s.InputsSlot, RenderInputsOf(s));

    void AnnounceRoutes()
    {
        for (int i = 0; i < routes.Count; i++)
        {
            var r = routes[i];
            bool served = IsServed(r);
            if (served == r.AnnouncedServed) continue;
            r.AnnouncedServed = served;
            World.Emit(new ShipRouteServedChanged(r.Id, served));
        }
    }
}
