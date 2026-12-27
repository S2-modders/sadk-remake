using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    // ── The mods' grid layers (World.GridLayers; mod-api.md M7) ──────────────────────────────────────────────────────

    /// <summary>
    /// Writes values into a declared grid layer's plane inside the open edit, so they are undone with it: <paramref name="at"/>
    /// names the places (<c>y · width + x</c>, each once), <paramref name="values"/> holds the bytes of one value for each. A place
    /// outside the plane is an error. Returns how many values changed; a call that changes none leaves the plane as it is, also
    /// one that is not held.
    /// </summary>
    /// <param name="layer">the layer, one of this world's (<see cref="GridLayerStore.Declared"/>)</param>
    /// <param name="player">the player of a per-player layer; any for a layer of the map</param>
    /// <param name="at">the places</param>
    /// <param name="values">their new values, <see cref="GridLayer.ElementBytes"/> each</param>
    [ModApi(Since = "0.4.1")]
    public int SetLayer(GridLayer layer, int player, ReadOnlySpan<int> at, ReadOnlySpan<byte> values)
    {
        Require();
        int size = layer.ElementBytes;
        if (values.Length != (long)at.Length * size)
            throw new ArgumentException($"{at.Length} places of the grid layer {layer.Layer} need {(long)at.Length * size} bytes, not {values.Length}", nameof(values));
        var now = layer.Bytes(player);
        int changed = 0;
        for (int i = 0; i < at.Length; i++)
            if (!now.Slice(at[i] * size, size).SequenceEqual(values.Slice(i * size, size))) changed++;
        if (changed == 0) return 0;
        var places = new int[changed];
        byte[] before = new byte[changed * size], after = new byte[changed * size];
        for (int i = 0, k = 0; i < at.Length; i++)
        {
            var old = now.Slice(at[i] * size, size);
            var value = values.Slice(i * size, size);
            if (old.SequenceEqual(value)) continue;
            places[k] = at[i];
            old.CopyTo(before.AsSpan(k * size));
            value.CopyTo(after.AsSpan(k * size));
            k++;
        }
        Apply(new LayerChange(layer.Layer.Name, layer.PerPlayer ? player : -1, layer.Holds(player), places, before, after));
        return changed;
    }

    // values of a declared layer's plane; a plane the change made goes again with its undo, so the world is as it was
    sealed class LayerChange(string name, int player, bool held, int[] at, byte[] before, byte[] after) : IEditChange
    {
        public long Bytes => 96 + at.Length * 4L + before.Length + after.Length;

        public void Undo(World world)
        {
            if (Layer(world) is not { } layer) return;
            Write(layer, before);
            if (!held) layer.Release(player);
        }

        public void Redo(World world)
        {
            if (Layer(world) is { } layer) Write(layer, after);
        }

        GridLayer? Layer(World world) => world.GridLayers.Declared.FirstOrDefault(l => l.Layer.Name == name);

        void Write(GridLayer layer, byte[] values)
        {
            int size = layer.ElementBytes, width = layer.Width;
            var changed = GridRect.Empty;
            foreach (int i in at) changed = changed.Union(new GridRect(i % width, i / width, i % width, i / width));
            var plane = layer.WriteBytes(changed, player);
            for (int k = 0; k < at.Length; k++) values.AsSpan(k * size, size).CopyTo(plane[(at[k] * size)..]);
        }
    }
}
