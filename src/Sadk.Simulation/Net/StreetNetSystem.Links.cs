using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;
using Sadk.Engine;

namespace Core.Game.Net;

/// <summary>
/// Links between flags, streets and carriers, and the net continents (streets-transport.md §3.5).
/// </summary>
public sealed partial class StreetNetSystem
{
    readonly List<Flag> collected = new();

    /// <summary>
    /// <c>StreetLink_LinkFlags(flagA, flagB, street)</c> S 0053c6a0: a link on both flags, the street's flag references set by
    /// position; the kind-1 continent re-flooded from <paramref name="a"/> when the two flags' kind-1 ids differ, and for a
    /// sea street (or one a mod's <c>net.routing</c> opens to goods without a carrier, <see cref="JoinsWithoutCarrier"/>) the
    /// kind-0 continent when those differ.
    /// [decision: closed — one side of the street-flag link that BuildStreet and RemoveStreet set whole]
    /// </summary>
    internal void LinkFlags(Flag a, Flag b, Street street)
    {
        TopologyChanged();
        a.AddLink(street, b);
        b.AddLink(street, a);
        SetFlagRefByPosition(street, a);
        SetFlagRefByPosition(street, b);
        if (a.NetContinent(1) != b.NetContinent(1)) RecomputeFlagContinent(a, 1);
        if (a.NetContinent(0) != b.NetContinent(0) && JoinsWithoutCarrier(a, b, street)) RecomputeFlagContinent(a, 0);
    }

    /// <summary>
    /// <c>StreetLink_UnlinkFlags</c> S 0053c720: both links removed, the street's flag references cleared, the kind-1
    /// continent re-flooded from <paramref name="a"/> only (and kind 0 for a sea street, or one of
    /// <see cref="JoinsWithoutCarrier"/>): a part cut off keeps its old id.
    /// [decision: closed — one side of the street-flag link that BuildStreet and RemoveStreet set whole]
    /// </summary>
    internal void UnlinkFlags(Flag a, Flag b, Street street)
    {
        TopologyChanged();
        bool goods = JoinsWithoutCarrier(a, b, street);
        a.RemoveLink(street, b);
        b.RemoveLink(street, a);
        ClearFlagRef(street, a);
        ClearFlagRef(street, b);
        RecomputeFlagContinent(a, 1);
        if (goods) RecomputeFlagContinent(a, 0);
    }

    /// <summary>
    /// Whether a link joins the continents of its flags for a net kind: when a search may step over it in one direction at least
    /// (the original's usable flag, S 00666250; a mod's <c>net.routing</c> when it layers it, asked both ways as it may close
    /// one). So two flags in different continents have no route, whichever flag a flood began at.
    /// [decision: closed — the flood's test over <c>net.routing</c>, which a mod layers]
    /// </summary>
    bool Joins(Flag from, Flag to, Street street, int netKind) =>
        LinkCosts.Usable(from, to, street, netKind) || LinkCosts.Layered && LinkCosts.Usable(to, from, street, netKind);

    /// <summary>
    /// Whether the street joins the goods continents of its flags whatever its carriers: a sea street, and one that a mod's
    /// <c>net.routing</c> opens although no carrier walks it. Any other joins and parts them with its carrier
    /// (<see cref="LinkCarrier"/>, <see cref="UnlinkCarrier"/>).
    /// </summary>
    bool JoinsWithoutCarrier(Flag a, Flag b, Street street) =>
        street.StreetKind.IsRoute || LinkCosts.Layered && !street.IsUsable(0) && Joins(a, b, street, 0);

    /// <summary>
    /// Tells the net that a mod's <c>net.routing</c> (<see cref="IRoutingRule"/>) answers otherwise for a street than before (a
    /// street closed or opened in play): the path-cost cache of its owner emptied, a repeated plan planned anew, and the
    /// continents of both nets flooded again from its ends. A rule whose answers follow the street, its kind and its carriers
    /// needs no call: the net asks it again whenever those change.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public void RefreshLink(Street street)
    {
        if (street.Start is not { } start || street.End is not { } end) return;
        for (int kind = 0; kind < 2; kind++)
        {
            RecomputeFlagContinent(start, kind);
            if (end.NetContinent(kind) != start.NetContinent(kind)) RecomputeFlagContinent(end, kind);
        }
    }

    /// <summary>
    /// NNet::Street::SetFlagRefByPosition S 00669050: the start reference for a flag on path[0], the end one on the last
    /// cell. [decision: closed — one side of the street-flag link that BuildStreet and RemoveStreet set whole]
    /// </summary>
    static void SetFlagRefByPosition(Street street, Flag flag)
    {
        if (flag.Cell == street.Path[0]) street.Start = flag;
        else if (flag.Cell == street.LastCell) street.End = flag;
    }

    /// <summary>
    /// NNet::Street::ClearFlagRef S 00668cb0.
    /// [decision: closed — one side of the street-flag link that BuildStreet and RemoveStreet set whole]
    /// </summary>
    static void ClearFlagRef(Street street, Flag flag)
    {
        if (ReferenceEquals(street.Start, flag)) street.Start = null;
        if (ReferenceEquals(street.End, flag)) street.End = null;
    }

    /// <summary>
    /// <c>StreetLink_LinkCarrierSlot78</c> S 0053ca20 (slot 1) and <c>StreetLink_LinkCarrierSlot98</c> S 0053cb20 (slot 2): the
    /// settler's side (<see cref="IStreetNetHooks.CarrierLinked"/>), the slot and <c>usable[0] = 1</c>; for slot 1 the
    /// kind-0 continent re-flooded from the start flag when the end flags' kind-0 ids differ (slot 2 never re-floods).
    /// </summary>
    [ModApi]
    public void LinkCarrier(Street street, EntityId carrier, int slot)
    {
        foreach (var h in hooks) h.CarrierLinked(street, carrier, slot);
        if (slot == 1) street.Carrier = carrier;
        else street.SecondCarrier = carrier;
        street.Usable[0] = true;
        if (slot == 1 && street.Start is { } start && street.End is { } end && start.NetContinent(0) != end.NetContinent(0))
            RecomputeFlagContinent(start, 0);
    }

    /// <summary>
    /// <c>StreetLink_UnlinkCarrierSlot78</c> S 0053ca80 / <c>...Slot98</c> S 0053cb40: the slot cleared, <c>usable[0]</c> = the
    /// other slot valid, both end flags' <c>lastServedTicket = −1</c>; when the other slot is empty too, the kind-0
    /// continent re-flooded from the start flag and then from the end flag (two ids); then the settler's side and, when
    /// asked, his package discarded (<see cref="IStreetNetHooks.CarrierUnlinked"/>).
    /// </summary>
    [ModApi]
    public void UnlinkCarrier(Street street, int slot, bool discardPackage)
    {
        var carrier = slot == 1 ? street.Carrier : street.SecondCarrier;
        if (slot == 1) street.Carrier = EntityId.None;
        else street.SecondCarrier = EntityId.None;
        var other = slot == 1 ? street.SecondCarrier : street.Carrier;
        street.Usable[0] = other.IsValid;
        if (street.Start is { } start) start.LastServedTicket = -1;
        if (street.End is { } end) end.LastServedTicket = -1;
        if (!other.IsValid)
        {
            if (street.Start is { } s) RecomputeFlagContinent(s, 0);
            if (street.End is { } e) RecomputeFlagContinent(e, 0);
        }
        foreach (var h in hooks) h.CarrierUnlinked(street, carrier, slot, discardPackage);
    }

    /// <summary>
    /// <c>NNet::System::RecomputeFlagContinent(flag, kind)</c> S 00667a30 (nothing while the net is cleared, which a load
    /// does; [TODO] S 00667a30: that early-out is not ported): the owner's path-cost cache of the kind emptied, the owner's
    /// search marks reset, every flag reachable through streets that join their flags for the kind (<see cref="Joins"/>: usable
    /// ones) collected depth first in link order (<c>NNet_CollectConnectedFlags</c> S 00666250), one new id drawn, each collected flag's old continent removed from the
    /// index and the new id stored, the new id entered with the collected flags.
    /// [decision: closed — a cache of the link operations, recomputed by them]
    /// </summary>
    internal void RecomputeFlagContinent(Flag flag, int netKind)
    {
        cache.Clear(flag.Owner, netKind);
        SearchStamps.Reset(flag.Owner);                     // every flag of the owner reads −1
        TopologyChanged();
        collected.Clear();
        Collect(flag, netKind);
        var id = World.Ids.NewId();
        foreach (var f in collected)
        {
            NetContinents.RemoveNetContinent(f.NetContinent(netKind));
            f.SetNetContinent(netKind, id);
        }
        NetContinents.AddNetContinent(id, collected, Map);
    }

    void Collect(Flag flag, int netKind)
    {
        if (flag.SearchMark >= 0) return;
        flag.SearchMark = 1;
        collected.Add(flag);
        var links = flag.Links;                             // by index: an interface's enumerator is an allocation
        for (int i = 0; i < links.Count; i++)
            if (Joins(flag, links[i].Other, links[i].Street, netKind)) Collect(links[i].Other, netKind);
    }
}
