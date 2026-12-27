using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Mirror;
using Core.MapEditor.Shaping;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using SimTestTypes;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// A mod's grid layers in Copy, Rotate and Mirror (docs/remake/map-editor.md §6, "A mod's grid layers"): their values go with the
/// ground, are turned by the layer's own rule, switched as a layer of "What is copied", and undone with the edit.
/// </summary>
public sealed class CarriedLayersTests
{
    static World Open() => EditorWorlds.Build(MatchKit.Catalog(SimulationSource.Of("gridtest", typeof(HeatLayer), typeof(ScentLayer),
        typeof(WetLayer), typeof(CartObjects), typeof(WindLayer))), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));

    static byte[][] Planes(World world) => world.GridLayers.Declared
        .SelectMany(l => Enumerable.Range(0, l.PlaneCount).Select(p => l.Holds(p) ? l.Bytes(p).ToArray() : [])).ToArray();

    // where a cell of a copy taken around `from` lands when it is put down around `to` as it is
    static MapPos Moved(MapPos c, MapPos from, MapPos to) => HexGrid.CellOfVertex(new FinePos(
        c.SampleVertex.X - from.SampleVertex.X + to.SampleVertex.X, c.SampleVertex.Y - from.SampleVertex.Y + to.SampleVertex.Y));

    /// <summary>
    /// A copy, kept in its file and read back, brings the values of the map's, the players' and the vertices' layers, leaves an
    /// object layer alone and adds without emptying; with Replace the place holds the source's values alone, also its zeros. Each
    /// paste undone and redone gives the layers back to the byte, and a plane it made is not held after the undo.
    /// </summary>
    [Fact]
    public void ACopyBringsTheLayersAndIsUndone()
    {
        if (!MatchKit.Available) return;
        var world = Open();
        var edit = new MapEditing(world);
        var (heat, scent) = (world.GridLayers.Layer<int>(HeatLayer.Name), world.GridLayers.Layer<ushort>(ScentLayer.Name));
        var (wet, carts) = (world.GridLayers.Layer<byte>(WetLayer.Name), world.GridLayers.Layer<EntityId>(CartObjects.Name));
        MapPos from = new(20, 20), to = new(50, 41), a = new(21, 20), b = new(20, 22);
        heat.Set(a, 7);
        heat.Set(b, -3);
        scent.Set(a, 9, player: 1);
        wet.Set(from.SampleVertex.X + 1, from.SampleVertex.Y, 5);
        carts.Set(a, new EntityId(77));
        var untouched = Moved(new MapPos(19, 20), from, to);
        heat.Set(untouched, 40);
        var before = Planes(world);

        var copy = MapCopy.FromXml(XElement.Parse(MapCopy.Capture(world, WholeDisc.Instance, from.SampleVertex, 10).ToXml().ToString()));
        Assert.Equal([(HeatLayer.Name, -1), (ScentLayer.Name, 1), (WetLayer.Name, -1)], copy.Layers.Select(l => (l.Layer, l.Player)));
        // the copy lands on a plane nobody has written: another player's
        edit.Begin("paste");
        copy.Paste(edit, WholeDisc.Instance, to, new PasteOptions());
        var pasted = edit.End();
        Assert.Equal((7, -3, 40), (heat.At(Moved(a, from, to)), heat.At(Moved(b, from, to)), heat.At(untouched)));
        Assert.Equal((ushort)9, scent.At(Moved(a, from, to), 1));
        Assert.Equal((byte)5, wet.At(to.SampleVertex.X + 1, to.SampleVertex.Y));
        Assert.Equal(default, carts.At(Moved(a, from, to)));
        var after = Planes(world);
        edit.Undo(pasted);
        Assert.Equal(before, Planes(world));
        edit.Redo(pasted);
        Assert.Equal(after, Planes(world));
        edit.Undo(pasted);

        edit.Begin("replace");
        copy.Paste(edit, WholeDisc.Instance, to, new PasteOptions { Replace = true });
        var replaced = edit.End();
        Assert.Equal((7, 0), (heat.At(Moved(a, from, to)), heat.At(untouched)));
        edit.Undo(replaced);
        Assert.Equal(before, Planes(world));

        // switched off: left alone
        var o = new PasteOptions { Replace = true };
        o.Use(MapCopy.LayerSwitch(HeatLayer.Name), false);
        edit.Begin("without heat");
        copy.Paste(edit, WholeDisc.Instance, to, o);
        edit.Undo(edit.End());
        Assert.Equal(before, Planes(world));
        edit.Begin("without heat");
        copy.Paste(edit, WholeDisc.Instance, to, o);
        var without = edit.End();
        Assert.Equal((0, 40), (heat.At(Moved(a, from, to)), heat.At(untouched)));
        Assert.Equal((ushort)9, scent.At(Moved(a, from, to), 1));
        edit.Undo(without);
    }

    /// <summary>
    /// A write that makes a plane is taken back with it: the layer is not held after the undo, so the world hashes and saves as
    /// before; a write that changes nothing makes none.
    /// </summary>
    [Fact]
    public void APlaneAnEditMadeGoesWithItsUndo()
    {
        if (!MatchKit.Available) return;
        var world = Open();
        var edit = new MapEditing(world);
        var scent = world.GridLayers.Layer<ushort>(ScentLayer.Name);
        edit.Begin("nothing");
        Assert.Equal(0, edit.SetLayer(scent, 3, [5, 6], new byte[4]));
        Assert.True(edit.End().IsEmpty);
        Assert.False(scent.Holds(3));
        edit.Begin("write");
        Assert.Equal(1, edit.SetLayer(scent, 3, [5, 6], [0, 0, 1, 2]));
        var record = edit.End();
        Assert.Equal((ushort)0x0201, scent.At(6, 0, 3));
        edit.Undo(record);
        Assert.False(scent.Holds(3));
        edit.Redo(record);
        Assert.Equal((ushort)0x0201, scent.At(6, 0, 3));
    }

    /// <summary>
    /// A layer that holds a direction has it turned with the ground: mirrored from left to right by a flipped copy, turned by 60° by
    /// Rotate's copies; the strength beside it stays.
    /// </summary>
    [Fact]
    public void ADirectionInALayerTurnsWithTheGround()
    {
        if (!MatchKit.Available) return;
        var world = Open();
        var edit = new MapEditing(world);
        var wind = world.GridLayers.Layer<Wind>(WindLayer.Name);
        MapPos from = new(20, 20), to = new(50, 40);
        wind.Set(from, new Wind(30, 4));
        var copy = MapCopy.Capture(world, WholeDisc.Instance, from.SampleVertex, 6);
        edit.Begin("flip");
        copy.Paste(edit, WholeDisc.Instance, to, new PasteOptions { FlipX = true });
        edit.End();
        Assert.Equal(new Wind(330, 4), wind.At(to));
        edit.Begin("turn");
        copy.PasteTurned(edit, to.SampleVertex, new PasteOptions(), 1);
        edit.End();
        Assert.Equal(DirectionTurn.Of((x, y) => MapTurn.Rotated(x, y, 1)).Of(30), wind.At(to).Degrees);
        Assert.NotEqual(30, wind.At(to).Degrees);
        Assert.Equal(4, wind.At(to).Strength);
    }

    /// <summary>
    /// A mirror gives every cell of the copy's part the value of its source, zeros too, and a player's plane to the player his start
    /// position becomes; undone, every plane is as it was.
    /// </summary>
    [Fact]
    public void AMirrorCarriesTheLayersToThePlayersOfItsCopies()
    {
        if (!MatchKit.Available) return;
        using var spawnKind = TestScope.With(new SpawnPointEditKind());
        var world = Open();
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var (heat, scent) = (world.GridLayers.Layer<int>(HeatLayer.Name), world.GridLayers.Layer<ushort>(ScentLayer.Name));
        var plan = new MirrorPlan(map.Width, map.Height, map.Height % 2 == 0 ? MirrorPreset.HalfTurn : MirrorPreset.TopBottom);
        var starts = edit.StartPositions.ToList();
        plan.Original = plan.PartOf(starts[0]);
        var copies = plan.Make(map.VertexWidth, map.VertexHeight);
        var originals = starts.Where(s => plan.PartOf(s) == plan.Original).ToList();
        copies[0].Numbers = Enumerable.Range(originals.Count + 1, originals.Count).ToList();
        var rows = new MirrorRows();
        for (int i = 0, n = 1; i < starts.Count; i++)
            if (plan.PartOf(starts[i]) == plan.Original) rows.Kept[i] = n++;
        // every third cell of the map warm, the first player's scent over his part
        for (int i = 0; i < map.Width * map.Height; i += 3) heat.Set(i % map.Width, i / map.Width, i + 1);
        foreach (var (_, source) in copies[0].Cells) scent.Set(source, 6, player: 0);
        var before = Planes(world);
        var values = heat.Values().ToArray();
        edit.Begin("mirror");
        MirrorApply.Run(edit, copies, new PasteOptions(), rows);
        var record = edit.End();
        // the slot of the start position the copy made of the first player's
        int other = edit.StartPositions.ToList().IndexOf(copies[0].Forward(starts[0]));
        Assert.True(other > 0);
        foreach (var (target, source) in copies[0].Cells)
        {
            Assert.Equal(values[source.Y * map.Width + source.X], heat.At(target));
            Assert.Equal(((ushort)0, (ushort)6), (scent.At(target, 0), scent.At(target, other)));
            Assert.Equal((ushort)6, scent.At(source, 0));
        }
        edit.Undo(record);
        Assert.Equal(before, Planes(world));
    }
}
