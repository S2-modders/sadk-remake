using Sadk.Engine.Simulation;

namespace Core.Game.Military;

public sealed partial class PathLengthCache
{
    /// <summary>
    /// <c>NMilitary::Attack::Store</c> S 00575740 (save-format.md §3.3 item 6, military.md §7): the tag <c>Military Attack</c>
    /// v1, the u32 stamp, the u32 entry count, per entry in ascending key order the u32 key and the i32 path length. Only the
    /// persistent cache is written (<c>DAT_0088a4d0</c>, <c>DAT_0088a4e0</c>).
    /// [decision: closed — format]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        // the original's section keeps its layout: its u32 key holds both cell indices (from * 0x10000 + to, less one each),
        // which names a pair of cells for certain only on a map of up to 65,536 cells. The exact keys are the tail's
        var packed = new SortedDictionary<uint, int>();
        foreach (var (key, length) in lengths) packed[Packed(key)] = length;
        w.Section("Military Attack", 1);
        w.UInt32(Stamp);
        w.Count(packed.Count);
        foreach (var (key, length) in packed)
        {
            w.UInt32(key);
            w.Int32(length);
        }
        // a writer that keeps no tails apart (the state hash, the inline form) has the packed keys alone
        if (w.Tails is null) return;
        var tail = w.Tail(KeysTail, 0);
        tail.Count(lengths.Count);
        foreach (var (key, length) in lengths)
        {
            tail.UInt64(key);
            tail.Int32(length);
        }
    }

    const string KeysTail = "military.pathLengths";

    /// <summary>
    /// The original's key of a walk (S 00575b70: <c>from * 0x10000 + to</c>, each index less one); <see cref="Unpacked"/> is the
    /// walk such a key names when each index fits its 16 bits.
    /// [decision: closed — format]
    /// </summary>
    static uint Packed(ulong key) => unchecked(((uint)(key >> 32) - 1) * 0x10000u + ((uint)key - 1));

    static ulong Unpacked(uint key) => Key((int)(key >> 16) + 1, (int)(key & 0xffff) + 1);

    /// <summary>
    /// <c>NMilitary::Attack::Load</c> S 00576600: the map emptied, then the stamp and the entries; a version 0 record has no
    /// cache: it is left empty and stamped with <paramref name="tick"/> (military.md §7).
    /// [decision: closed — format]
    /// </summary>
    internal void LoadFrom(SaveReader r, int tick)
    {
        int v = r.Section("Military Attack", 0, 1);
        lengths.Clear();
        if (v < 1)
        {
            Stamp = unchecked((uint)tick);
            return;
        }
        Stamp = r.UInt32();
        int n = r.Count(8);
        for (int i = 0; i < n; i++)
        {
            uint key = r.UInt32();
            lengths[Unpacked(key)] = r.Int32();
        }
        // a save of the remake carries the exact keys: they replace what the packed ones gave
        if (r.Tails is null || r.Tail(KeysTail, 0) is not { } tail) return;
        lengths.Clear();
        for (int i = tail.Count(12); i > 0; i--)
        {
            ulong key = tail.UInt64();
            lengths[key] = tail.Int32();
        }
    }
}
