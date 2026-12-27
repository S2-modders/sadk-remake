using System.Numerics;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Mirror;
using Core.MapEditor.Objects;
using Core.MapEditor.Shaping;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Gltf;
using Sadk.Formats.Settings;
using Sadk.Tests.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The objects whose models face a way (docs/remake/map-editor.md §3.4): the front read off a mesh, and a fingerpost, a wreck, a duck
/// or a cave put down mirrored or turned by Mirror, Copy and Rotate, in the Remake format by its direction, in the Original format
/// by the type of its family that faces the new way.
/// </summary>
public sealed class ModelFrontTests(ITestOutputHelper output)
{
    const string Map = "MP_2P_steinfjord";

    static double Apart(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 360));

    // the converted settings and models, as the editor's own ModelFronts reads them
    static readonly Lazy<ModelFronts?> Shipped = new(() =>
    {
        if (MatchKit.Conversion is not { } conversion) return null;
        var settings = GameSettings.Load(Path.Combine(conversion, "data"));
        var files = Directory.EnumerateFiles(Path.Combine(conversion, "data", "game", "map"), "*.glb", SearchOption.AllDirectories)
            .GroupBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var data = new ObjectData();
        data.Add(XDocument.Load(Path.Combine(TestPaths.Repository, "src", "Base", "core.mapeditor", "assets", "mapeditor", "objects.xml")).Root);
        LandscapeElement? Element(RegistryEntry type) => type.Definition switch
        {
            DoodadDef d => settings.Elements.GetValueOrDefault(d.GfxName ?? ""),
            DepositDef d => settings.Elements.GetValueOrDefault(d.GfxName ?? ""),
            SpawnPointTypeDef d => settings.Elements.GetValueOrDefault(d.GfxName ?? ""),
            _ => null,
        };
        return new ModelFronts(type => Element(type) is { } e ? ((int)e.Rot[0], (int)e.Rot[1]) : null,
            type => Element(type) is { } e && files.TryGetValue(Path.GetFileNameWithoutExtension(e.Mesh.Replace('\\', '/')), out var file)
                ? GlbReader.Read(File.ReadAllBytes(file)) : null, data);
    });

    static RegistryEntry Doodad(string key) => MatchKit.Registry.Get(BaseKinds.Doodad, key);

    static RegistryEntry Post(int i) => Doodad($"doodad_fingerpost_{i}");

    // an arrow of boxes in the plane: a shaft from the origin and a head at its end, turned to a direction, with a part on one side
    static SadkModel Arrow(double front, float beside)
    {
        var mesh = new SadkMesh();
        var positions = new List<Vector3>();
        var indices = new List<uint>();
        double a = front * Math.PI / 180;
        var ahead = new Vector3((float)Math.Sin(a), 0, -(float)Math.Cos(a));
        var right = new Vector3((float)Math.Cos(a), 0, (float)Math.Sin(a));
        void Quad(float from, float to, float left, float to2)
        {
            uint n = (uint)positions.Count;
            positions.AddRange([ahead * from + right * left, ahead * from + right * to2, ahead * to + right * to2, ahead * to + right * left]);
            indices.AddRange([n, n + 1, n + 2, n, n + 2, n + 3]);
        }
        Quad(-1, 5, -0.3f, 0.3f);
        Quad(4, 5, -1.5f, 1.5f + beside);
        mesh.Positions = positions.ToArray();
        mesh.Primitives.Add(new SadkPrimitive { Material = new SadkMaterial(), Indices = indices.ToArray() });
        // a helper mesh without a material, which nothing draws
        var helper = new SadkMesh { Positions = [new(0, 0, 0), new(50, 0, 0), new(50, 0, 50)] };
        helper.Primitives.Add(new SadkPrimitive { Indices = [0, 1, 2] });
        var model = new SadkModel();
        model.Meshes.Add(mesh);
        model.Meshes.Add(helper);
        return model;
    }

    /// <summary>
    /// An arrow's front is the way it points, whichever way that is; one with a small part on one side still points along its shaft; a
    /// model with nothing to see has none.
    /// </summary>
    [Fact]
    public void AFrontIsTheWayTheModelPoints()
    {
        foreach (double front in new[] { 0, 17.5, 90, 133, 180, 250.25, 359 })
        {
            Assert.InRange(Apart(front, ModelFront.Of(Arrow(front, 0))), 0, 0.6);
            Assert.InRange(Apart(front, ModelFront.Of(Arrow(front, 0.3f))), 0, 4);
        }
        Assert.Equal(0, ModelFront.Of(new SadkModel()));
    }

    /// <summary>
    /// The direction after a turn with a front: what the model faces is turned and mirrored; without a front, or without a mirror, as
    /// before; none stays none.
    /// </summary>
    [Fact]
    public void AMirroredDirectionTakesTheFrontAlong()
    {
        var over = new DirectionTurn(true, 0);
        foreach (int d in new[] { 0, 40, 200, 355 })
            foreach (double front in new[] { 0, 30, 79.9, 180, 300.4 })
            {
                Assert.InRange(Apart(over.Of(d, front)!.Value + front, -(d + front)), 0, 0.5001);
                Assert.Equal(over.Of(d), over.Of(d, 0));
                Assert.Equal(MapDirections.Wrap(d + 60), new DirectionTurn(false, 60).Of(d, front));
            }
        Assert.Null(over.Of(null, 30));
    }

    /// <summary>
    /// The shipped models: the eight fingerposts (<c>doodads.lua</c> "FINGERPOST": E, SE, S, SW, W, NW, N, NE) point 45° apart, each some
    /// 10° before its compass point; the ducks have the way to the middle of the circle they swim (<c>duck_shader.fx</c>: 4.5 along x),
    /// from the data; all of them, the wrecks, the anchor and the caves always stand one way (no <c>rot</c> in <c>map_objects.xml</c>),
    /// a tree does not.
    /// </summary>
    [Fact]
    public void TheShippedModelsFaceTheirWays()
    {
        if (!MatchKit.Available || Shipped.Value is not { } fronts) return;
        for (int i = 0; i < 8; i++)
        {
            Assert.Equal(0, fronts.StandingOf(Post(i)));
            double front = fronts.FrontOf(Post(i));
            output.WriteLine($"post {i}: {front:0.0}");
            Assert.InRange(Apart(front, 79.7 + 45 * i), 0, 1);
        }
        foreach (var e in MatchKit.Registry.Entries(BaseKinds.Doodad))
            if (e.Definition is DoodadDef { GfxName: { } gfx } && (gfx.StartsWith("duck") || gfx.StartsWith("wreck") || gfx.StartsWith("Anchor")))
            {
                Assert.Equal(0, fronts.StandingOf(e));
                output.WriteLine($"{e.Key}: {fronts.FrontOf(e):0.0}");
                if (gfx.StartsWith("duck")) Assert.Equal(90, fronts.FrontOf(e));
            }
        foreach (var e in MatchKit.Registry.Entries(BaseKinds.SpawnPointType))
            if (e.Definition is SpawnPointTypeDef { Type: SpawnType.Animal } && fronts.StandingOf(e) is { } standing)
                output.WriteLine($"{e.Key}: stands {standing}, front {fronts.FrontOf(e):0.0}");
        Assert.Contains(MatchKit.Registry.Entries(BaseKinds.Deposit), e => fronts.StandingOf(e) is null);
    }

    /// <summary>
    /// Mirrored from left to right each post faces the compass point across: E ↔ W, SE ↔ SW, NE ↔ NW, S and N themselves; from top to
    /// bottom N ↔ S; a sixth of a turn goes to the nearest post; a type of no family stays.
    /// </summary>
    [Fact]
    public void AFamilyTurnsByItsTypes()
    {
        if (!MatchKit.Available || Shipped.Value is not { } fronts) return;
        int[] Turned(DirectionTurn turn) => Enumerable.Range(0, 8).Select(i => int.Parse(fronts.Facing(Post(i), turn).Key[^1..])).ToArray();
        Assert.Equal([4, 3, 2, 1, 0, 7, 6, 5], Turned(new DirectionTurn(true, 0)));
        Assert.Equal([0, 7, 6, 5, 4, 3, 2, 1], Turned(new DirectionTurn(true, 180)));
        Assert.Equal([4, 5, 6, 7, 0, 1, 2, 3], Turned(new DirectionTurn(false, 180)));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 0], Turned(new DirectionTurn(false, 60)));
        Assert.Equal([5, 6, 7, 0, 1, 2, 3, 4], Turned(new DirectionTurn(false, 240)));
        Assert.Equal(Enumerable.Range(0, 8), Turned(DirectionTurn.None));
        var other = Doodad("doodad_anchor");
        Assert.Same(other, fronts.Facing(other, new DirectionTurn(true, 0)));
    }

    /// <summary>
    /// The eight posts put down by Mirror, by Copy turned over and by Rotate: in the Remake format the same type with the direction that
    /// makes its arm point the mirrored or turned way to the degree; in the Original format the type that faces it, without a
    /// direction. A plain copy keeps type and (no) direction, a given direction is mirrored about the model's front, and all of it is
    /// undone.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PostsPointTheOtherWayInAMirrorACopyAndARotation(bool original)
    {
        if (!MatchKit.Available || Shipped.Value is not { } fronts) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(Map));
        s.Format = original ? MapFormat.Original : MapFormat.Remake;
        var (world, edit, map) = (s.World, s.Edit, s.Edit.Map);
        var centre = Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width)).First(c =>
            HexGrid.Spiral(c, 6).All(n => map.InMap(n) && edit.ObjectsIn(EntityKind.Doodad, new GridRect(n.X, n.Y, n.X, n.Y)).Count == 0));
        FinePos At(int x, int y) => new(centre.SampleVertex.X + x, centre.SampleVertex.Y + y);
        // on even rows of vertices, right of the centre's column
        var places = Enumerable.Range(0, 8).Select(i => (X: 3 + 2 * (i % 4), Y: i < 4 ? 2 : -4)).ToArray();
        edit.Begin("posts");
        for (int i = 0; i < 8; i++) edit.AddDoodad(Post(i), At(places[i].X, places[i].Y));
        edit.End();

        // the way a doodad's arm points: its direction, or 0, and its model's front
        void Check(string what, Func<int, int, (int X, int Y)> to, Func<double, double> way, int[] types)
        {
            for (int i = 0; i < 8; i++)
            {
                var (x, y) = to(places[i].X, places[i].Y);
                var d = edit.DoodadAt(At(x, y));
                Assert.True(d is not null, $"{what}: post {i} missing");
                double points = (edit.DirectionOf(d!.Id) ?? 0) + fronts.FrontOf(d.Type!), wanted = way(fronts.FrontOf(Post(i)));
                if (original)
                {
                    Assert.Null(edit.DirectionOf(d.Id));
                    Assert.Equal($"{what} {i}: {Post(types[i]).Key}", $"{what} {i}: {d.Type!.Key}");
                }
                else
                {
                    Assert.Same(Post(i), d.Type);
                    Assert.InRange(Apart(points, wanted), 0, 0.51);
                }
            }
        }
        void Do(string what, Action act, Func<int, int, (int X, int Y)> to, Func<double, double> way, int[] types)
        {
            edit.Begin(what);
            act();
            var done = edit.End();
            Check(what, to, way, types);
            edit.Undo(done);
        }
        int[] across = [4, 3, 2, 1, 0, 7, 6, 5], over = [0, 7, 6, 5, 4, 3, 2, 1], same = [0, 1, 2, 3, 4, 5, 6, 7];
        PasteOptions Options(bool x, bool y) => new()
            { Height = HeightPaste.Off, Patterns = false, Deposits = false, Animals = false, FlipX = x, FlipY = y, Replace = true, Fronts = fronts };

        var copy = MapCopy.Capture(world, WholeDisc.Instance, centre.SampleVertex, 14);
        Do("flip x", () => copy.Paste(edit, WholeDisc.Instance, centre, Options(true, false)), (x, y) => (-x, y), f => -f, across);
        Do("flip y", () => copy.Paste(edit, WholeDisc.Instance, centre, Options(false, true)), (x, y) => (x, -y), f => 180 - f, over);
        Do("plain", () => copy.Paste(edit, WholeDisc.Instance, centre, Options(false, false)), (x, y) => (x, y), f => f, same);
        Assert.All(places, p => Assert.Null(edit.DirectionOf(edit.DoodadAt(At(p.X, p.Y))!.Id)));
        // three sixths are a half turn
        Do("half turn", () => copy.PasteTurned(edit, centre.SampleVertex, Options(false, false), 3), (x, y) => MapTurn.Rotated(x, y, 3), f => f + 180, [4, 5, 6, 7, 0, 1, 2, 3]);
        // the cell rectangle around the centre turned over onto itself
        var part = new PartTurn { From = new(centre.X - 3, centre.Y - 3), To = new(centre.X + 3, centre.Y + 3), FlipX = false, FlipY = true };
        var copies = new[] { part.Make(map.Width, map.Height, map.VertexWidth, map.VertexHeight, edit.StartPositions) };
        Do("mirror", () =>
        {
            Assert.Equal(original ? 0 : 8, MirrorApply.KeepStanding(edit, copies, _ => 0));
            MirrorApply.Run(edit, copies, new PasteOptions { Fronts = fronts }, new MirrorRows());
        }, (x, y) => (x, -y), f => 180 - f, over);

        // without the fronts, as a caller that knows no models: the types stay, and no direction comes from nowhere
        edit.Begin("bare");
        var bare = Options(true, false);
        bare.Fronts = null;
        copy.Paste(edit, WholeDisc.Instance, centre, bare);
        Assert.Equal((Post(0), (int?)null), (edit.DoodadAt(At(-places[0].X, places[0].Y))!.Type, edit.DirectionOf(edit.DoodadAt(At(-places[0].X, places[0].Y))!.Id)));
        edit.Undo(edit.End());
    }
}
