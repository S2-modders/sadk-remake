using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// An entry of a buff kind whose tests travel as <see cref="CarriedBuffs"/>: a settler's (<see cref="Settlers.Kernels.ISettlerBuff"/>)
/// or a ship's (<see cref="Navy.IShipBuff"/>).
/// </summary>
[ModApi(Since = "0.4.1")]
public interface IBuffKind
{
    /// <summary>
    /// The buff's number, which orders the buffs of a mod set and so gives each its place (the bit of
    /// <see cref="CarriedBuffs"/>): the base game's from 0, a mod's above them. Unique in the mod set.
    /// </summary>
    int Id { get; }
}

/// <summary>
/// The buffs of one kind in a mod set, in the order of their ids; a buff's place here is its bit in
/// <see cref="CarriedBuffs"/>. The simulation and the presentation resolve the same from the match's pieces
/// (<see cref="World.Named"/>, <c>SimHost.Named</c>).
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class BuffSet<TBuff> where TBuff : class, IBuffKind
{
    readonly (string Name, TBuff Buff)[] all;

    BuffSet((string, TBuff)[] all) => this.all = all;

    /// <summary>
    /// How many buffs the set has.
    /// </summary>
    public int Count => all.Length;

    /// <summary>
    /// The buff at a place.
    /// </summary>
    public TBuff this[int place] => all[place].Buff;

    /// <summary>
    /// The name of the buff at a place.
    /// </summary>
    public string NameAt(int place) => all[place].Name;

    /// <summary>
    /// The place of the buff registered under <paramref name="name"/>, or −1.
    /// </summary>
    public int IndexOf(string name) => Array.FindIndex(all, b => b.Name == name);

    /// <summary>
    /// The buffs a mod set registers under <paramref name="registry"/>; <paramref name="baseNames"/> the base game's, whose
    /// ids are their places from 0.
    /// </summary>
    /// <exception cref="InvalidOperationException">a base buff is missing or under another id, two buffs share an id, or the
    /// set has more than <see cref="CarriedBuffs.MaxBuffs"/></exception>
    public static BuffSet<TBuff> Resolve(NamedImplementations named, string registry, IReadOnlyList<string> baseNames)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentNullException.ThrowIfNull(baseNames);
        var kinds = new List<(string Name, TBuff Buff)>();
        if (named.Registry(registry) is { } entries)
            foreach (var e in entries.Entries)
                if (named.TryGet<TBuff>(registry, e.Name, out var buff)) kinds.Add((e.Name, buff));
        kinds.Sort((a, b) => a.Buff.Id.CompareTo(b.Buff.Id));
        for (int i = 1; i < kinds.Count; i++)
            if (kinds[i].Buff.Id == kinds[i - 1].Buff.Id)
                throw new InvalidOperationException($"{registry}: {kinds[i - 1].Name} and {kinds[i].Name} share the id {kinds[i].Buff.Id}");
        for (int id = 0; id < baseNames.Count; id++)
            if (id >= kinds.Count || kinds[id].Buff.Id != id || kinds[id].Name != baseNames[id])
                throw new InvalidOperationException($"{registry}: {baseNames[id]} (id {id}) of the base game is missing or has another id (a mod's buff needs an id of {baseNames.Count} or more)");
        if (kinds.Count > CarriedBuffs.MaxBuffs)
            throw new InvalidOperationException($"{registry}: the mod set has {kinds.Count} buffs, more than {CarriedBuffs.MaxBuffs}");
        return new BuffSet<TBuff>(kinds.ToArray());
    }
}

/// <summary>
/// A player's sacrifice modifiers as a buff test reads them (<see cref="Settlers.Kernels.ISettlerBuff"/>,
/// <see cref="Navy.IShipBuff"/>): the row of the sacrifices view (<see cref="ISacrificesView"/>) through the match's handles.
/// </summary>
[ModApi(Since = "0.4.1")]
public readonly record struct OwnerModifiers
{
    readonly ISacrificesView? sacrifices;

    /// <summary>
    /// The modifiers of <paramref name="owner"/> in a view; without a view (a match without sacrifices) every factor is 1 and
    /// every flag 0.
    /// </summary>
    public OwnerModifiers(SacrificeModifierSet kinds, ISacrificesView? sacrifices, int owner)
    {
        Kinds = kinds;
        this.sacrifices = sacrifices;
        Owner = owner;
    }

    /// <summary>
    /// The match's modifiers: the handles a test reads (<see cref="SacrificeModifierSet.ArcherHitChance"/> …, a mod's own by
    /// <see cref="SacrificeModifierSet.Named"/>).
    /// </summary>
    public SacrificeModifierSet Kinds { get; }

    /// <summary>
    /// The player.
    /// </summary>
    public int Owner { get; }

    /// <summary>
    /// The player's <c>effective[type]</c> of a modifier.
    /// </summary>
    public float Effective(SacrificeModifier modifier) => sacrifices?.Effective(Owner, modifier.Index) ?? 1f;

    /// <summary>
    /// The player's <c>flags[type]</c> of a modifier.
    /// </summary>
    public int Flag(SacrificeModifier modifier) => sacrifices?.Flag(Owner, modifier.Index) ?? 0;
}
