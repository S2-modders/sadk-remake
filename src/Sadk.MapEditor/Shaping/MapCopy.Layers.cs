using System.Runtime.InteropServices;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// What a copy holds of a mod's grid layer (<see cref="MapCopy.Layers"/>): the values of one plane that are not zero.
/// </summary>
/// <param name="Layer">the layer's name (<see cref="GridLayer.Layer"/>)</param>
/// <param name="Player">the player of a per-player layer's plane; −1 for a layer of the map</param>
/// <param name="Extent">whether <paramref name="At"/> counts <see cref="MapCopy.Cells"/> or <see cref="MapCopy.Vertices"/></param>
/// <param name="ElementBytes">the size of a value</param>
/// <param name="At">the copied places that hold a value, by their index in the copy's cells or vertices</param>
/// <param name="Values">their values, <paramref name="ElementBytes"/> each</param>
[ModApi(Since = "0.4.1")]
public sealed record CopyLayer(string Layer, int Player, GridExtent Extent, int ElementBytes, int[] At, byte[] Values);

/// <remarks>
/// The mods' grid layers (docs/remake/map-editor.md §6, "A mod's grid layers"; the remake's own, the original has none). A layer
/// whose values belong to the ground (<see cref="IGridLayerType.Carried"/>) goes along like the heights and the patterns: its values
/// lie on the copied cells or vertices, are switched as a layer of "What is copied" (<see cref="PasteOptions.Uses"/> with
/// <see cref="LayerSwitch"/>) and are turned by the layer's own rule (<see cref="IGridLayerType.Turn"/>). A paste that replaces
/// (<see cref="PasteOptions.Replace"/>, Mirror) empties the layer on its places first; one that only adds leaves what is there where
/// the copy holds zero.
/// </remarks>
public sealed partial class MapCopy
{
    /// <summary>
    /// The copied values of the mods' grid layers, a plane each, in the layers' name order and by player.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public List<CopyLayer> Layers { get; } = new();

    /// <summary>
    /// The switch of a grid layer in <see cref="PasteOptions.Uses"/> and <see cref="PasteOptions.Use"/>: the id of its map section.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public static string LayerSwitch(string layer) => GridLayerStore.MapSectionPrefix + layer;

    /// <summary>
    /// The grid layers of a world that a copy takes along (<see cref="IGridLayerType.Carried"/>).
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public static IEnumerable<GridLayer> CarriedLayers(World world) => world.GridLayers.Declared.Where(l => l.Type.Carried);

    // the carried layers' values at the source places of the copy's cells and vertices, which these lists name in the copy's order
    void CaptureLayers(World world, List<(MapPos At, int X, int Y)> cells, List<(FinePos At, int X, int Y)> vertices)
    {
        foreach (var layer in CarriedLayers(world))
        {
            int width = layer.Width, size = layer.ElementBytes, count = layer.Extent == GridExtent.Vertices ? vertices.Count : cells.Count;
            for (int p = 0; p < layer.PlaneCount; p++)
            {
                int player = layer.PerPlayer ? p : -1;
                if (!layer.Holds(player)) continue;
                var plane = layer.Bytes(player);
                var at = new List<int>();
                var values = new List<byte>();
                for (int i = 0; i < count; i++)
                {
                    int source = layer.Extent == GridExtent.Vertices ? vertices[i].At.Y * width + vertices[i].At.X : cells[i].At.Y * width + cells[i].At.X;
                    var value = plane.Slice(source * size, size);
                    if (!value.ContainsAnyExcept((byte)0)) continue;
                    at.Add(i);
                    values.AddRange(value);
                }
                if (at.Count > 0) Layers.Add(new CopyLayer(layer.Layer.Name, player, layer.Extent, size, at.ToArray(), values.ToArray()));
            }
        }
    }

    // the copy's layers put down; what the world does not declare, or declares with another value, is skipped
    int PutLayers(MapEditing edit, PasteOptions o, DirectionTurn turn, Func<int, int, FinePos> target, HashSet<MapPos> cells,
        Func<FinePos, bool> isReached, Func<int, MapPos, int>? owner)
    {
        if (Layers.Count == 0) return 0;
        int done = 0;
        var map = edit.Map;
        foreach (var layer in CarriedLayers(edit.World))
        {
            if (!o.Uses(LayerSwitch(layer.Layer.Name))) continue;
            int size = layer.ElementBytes, width = layer.Width;
            foreach (var part in Layers)
            {
                if (part.Layer != layer.Layer.Name || part.ElementBytes != size || part.Extent != layer.Extent || layer.PerPlayer == part.Player < 0) continue;
                // by the plane they go to: a mirror's copy gives a player's values to another, as it does his buildings
                var into = new SortedDictionary<int, (List<int> At, List<byte> Values)>();
                for (int k = 0; k < part.At.Length; k++)
                {
                    int index;
                    MapPos cell;
                    if (layer.Extent == GridExtent.Vertices)
                    {
                        if ((uint)part.At[k] >= (uint)Vertices.Count) continue;
                        var v = target(Vertices[part.At[k]].X, Vertices[part.At[k]].Y);
                        if (!map.InVertexGrid(v) || !isReached(v)) continue;
                        cell = HexGrid.CellOfVertex(v);
                        index = v.Y * width + v.X;
                    }
                    else
                    {
                        if ((uint)part.At[k] >= (uint)Cells.Count) continue;
                        cell = HexGrid.CellOfVertex(target(Cells[part.At[k]].X, Cells[part.At[k]].Y));
                        if (!map.InMap(cell) || !cells.Contains(cell)) continue;
                        index = cell.Y * width + cell.X;
                    }
                    int player = layer.PerPlayer && owner is not null ? owner(part.Player, cell) : part.Player;
                    if (layer.PerPlayer && (uint)player >= (uint)layer.PlaneCount) continue;
                    if (!into.TryGetValue(player, out var plane)) into[player] = plane = (new List<int>(), new List<byte>());
                    plane.At.Add(index);
                    plane.Values.AddRange(part.Values.AsSpan(k * size, size));
                    if (turn != DirectionTurn.None) layer.Type.Turn(CollectionsMarshal.AsSpan(plane.Values)[^size..], d => turn.Of(d) ?? d);
                }
                foreach (var (player, plane) in into)
                    done += edit.SetLayer(layer, player, CollectionsMarshal.AsSpan(plane.At), CollectionsMarshal.AsSpan(plane.Values));
            }
        }
        return done;
    }

    /// <summary>
    /// Empties the carried layers that the options switch on (<see cref="LayerSwitch"/>) on these cells and vertices, every player's
    /// plane, inside the open edit; returns how many values went.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public static int ClearLayers(MapEditing edit, PasteOptions o, IReadOnlyCollection<MapPos> cells, IReadOnlyCollection<FinePos> vertices)
    {
        int done = 0;
        foreach (var layer in CarriedLayers(edit.World))
        {
            if (!o.Uses(LayerSwitch(layer.Layer.Name))) continue;
            int width = layer.Width;
            int[]? at = null;
            for (int p = 0; p < layer.PlaneCount; p++)
            {
                int player = layer.PerPlayer ? p : -1;
                if (!layer.Holds(player)) continue;
                at ??= layer.Extent == GridExtent.Vertices
                    ? vertices.Where(edit.Map.InVertexGrid).Select(v => v.Y * width + v.X).Distinct().ToArray()
                    : cells.Where(edit.Map.InMap).Select(c => c.Y * width + c.X).Distinct().ToArray();
                done += edit.SetLayer(layer, player, at, new byte[at.Length * layer.ElementBytes]);
            }
        }
        return done;
    }

    /// <summary>
    /// Gives the per-player layers' planes to other players inside the open edit (Mirror's changed player numbers): each player's
    /// values go to <paramref name="to"/> of it, and a player whom another one's values replace loses its own unless they go on too.
    /// The layers the options switch off keep their planes.
    /// </summary>
    internal static int HandOverLayers(MapEditing edit, PasteOptions o, IReadOnlyDictionary<int, int> to)
    {
        int done = 0;
        if (to.All(t => t.Key == t.Value)) return 0;
        foreach (var layer in CarriedLayers(edit.World))
        {
            if (!layer.PerPlayer || !o.Uses(LayerSwitch(layer.Layer.Name))) continue;
            var all = Enumerable.Range(0, layer.Width * layer.Height).ToArray();
            var before = Enumerable.Range(0, layer.PlaneCount).Select(p => layer.Holds(p) ? layer.Bytes(p).ToArray() : null).ToArray();
            foreach (var (from, target) in to.OrderBy(t => t.Key))
                if (from != target && (uint)from < (uint)before.Length && (uint)target < (uint)before.Length && (before[from] ?? before[target]) is not null)
                    done += edit.SetLayer(layer, target, all, before[from] ?? new byte[all.Length * layer.ElementBytes]);
            // a player who left his number and whose number nobody took
            foreach (int from in to.Keys.Where(k => to[k] != k && !to.Values.Contains(k)))
                if ((uint)from < (uint)before.Length && before[from] is not null)
                    done += edit.SetLayer(layer, from, all, new byte[all.Length * layer.ElementBytes]);
        }
        return done;
    }

    // a kept copy's layers: <Layer name player on bytes at values/>, the places and values in base 64 (little-endian)
    IEnumerable<XElement> LayersXml() => Layers.Select(l => new XElement("Layer", new XAttribute("name", l.Layer), new XAttribute("player", l.Player),
        new XAttribute("on", l.Extent == GridExtent.Vertices ? "vertices" : "cells"), new XAttribute("bytes", l.ElementBytes),
        new XAttribute("at", Convert.ToBase64String(MemoryMarshal.AsBytes<int>(l.At))), new XAttribute("values", Convert.ToBase64String(l.Values))));

    // a damaged layer is left out: a kept copy's ground is still of use
    void ReadLayers(XElement root)
    {
        foreach (var e in root.Elements("Layer"))
        {
            if ((string?)e.Attribute("name") is not { Length: > 0 } name) continue;
            byte[] at, values;
            try
            {
                at = Convert.FromBase64String((string?)e.Attribute("at") ?? "");
                values = Convert.FromBase64String((string?)e.Attribute("values") ?? "");
            }
            catch (FormatException) { continue; }
            int bytes = I(e, "bytes");
            if (bytes <= 0 || at.Length % sizeof(int) != 0 || values.Length != (long)at.Length / sizeof(int) * bytes) continue;
            Layers.Add(new CopyLayer(name, I(e, "player"), (string?)e.Attribute("on") == "vertices" ? GridExtent.Vertices : GridExtent.Cells, bytes,
                MemoryMarshal.Cast<byte, int>(at).ToArray(), values));
        }
    }
}
