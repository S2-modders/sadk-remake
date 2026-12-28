using System.Xml.Linq;
using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Core.Game.Settlers.Kernels;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Lobby;
using Sadk.Session;

namespace Sadk.Tests.Renderer;

/// <summary>
/// How a mod's settlers are drawn by data (<c>visuals/settlers.xml</c>, <see cref="SettlerLooks"/>, docs/remake/mod-api.md M12) and what
/// the settlers' feed makes of the moments of a mod's settler classes (<see cref="ActionTimerCut"/>, <see cref="SettlerPlaced"/>): over a
/// character layer that holds its records without Godot.
/// </summary>
public sealed class SettlerLookTests
{
    const string Document = """
        <SettlerLooks>
          <Settler good="test.guard" fights="true" wholeLook="true"/>
          <Settler good="test.miner" npc="Miner" scale="1.35" strike="Claymore"/>
          <Settler good="test.dog" animal="Marmot"/>
          <Settler good="test.both" npc="Miner" animal="Marmot" scale="big"/>
          <Settler npc="Miner"/>
        </SettlerLooks>
        """;

    // a flat map of 16 x 16 cells, a unit a step of the fine grid
    readonly MapGeometry geometry = new(new Sadk.Formats.Map.S2mMap
    {
        Width = 16, Height = 16, VertexWidth = 65, VertexHeight = 65, Heights = new int[65 * 65],
    }, (1f, 1f, 1f));
    readonly CharacterLayer layer = new();
    readonly List<string> calls = new();
    readonly SettlerFeed feed;
    readonly Sadk.Engine.Registry.Registry registry = new();
    readonly RegistryEntry guard, miner, plain, soldier, sword;
    int tick;

    public SettlerLookTests()
    {
        layer.Hold(calls);
        layer.Clock = () => new CharacterClock(tick, 1f, 0.1);
        feed = new SettlerFeed(layer, geometry)
        {
            DrawsItem = _ => true, Looks = SettlerLooks.Parse(XDocument.Parse(Document)),
        };
        registry.DefineKind<GoodDef>(BaseKinds.Good, "test");
        sword = Good("test.sword", "Sword", SettlerType.None);
        guard = Good("test.guard", "guard", SettlerType.Npc);
        miner = Good("test.miner", "miner", SettlerType.Npc, sword);
        plain = Good("test.plain", "plain", SettlerType.Npc);
        soldier = Good("test.soldier", "swordman", SettlerType.Soldier, sword);
    }

    RegistryEntry Good(string key, string name, SettlerType type, RegistryEntry? tool = null) => registry.Define(BaseKinds.Good, key,
        new GoodDef { Name = name, SettlerType = type, GfxGood = tool is null ? null : Ref<GoodDef>.To(tool) }, "test");

    void Tick(params SimEvent[] events) => Tick(default, events);

    void Tick(MotionSample[]? motion, params SimEvent[] events)
    {
        calls.Clear();
        feed.Apply(new TickRecord(++tick, false, events, null, 0, motion ?? []));
    }

    static EntityAdded Added(long id, RegistryEntry good) => new(new EntityId(id), EntityKind.Settler, good, 0, new MapPos(4, 4), new FinePos(16, 16), AddReason.Spawned);

    [Fact]
    public void TheDocumentReadsItsEntriesAndNamesWhatItGetsWrong()
    {
        var looks = feed.Looks;
        Assert.Equal(new[] { "test.both", "test.dog", "test.guard", "test.miner" }, looks.All.Select(l => l.Good));
        Assert.Equal(new SettlerLook("test.miner") { Npc = "Miner", Scale = 1.35f, Strike = "Claymore" }, looks.Of("test.miner"));
        Assert.Equal((true, true, false), (looks.Of("test.guard")!.Fights, looks.Of("test.guard")!.WholeLook, looks.Of("test.guard")!.HasModel));
        Assert.Equal(("Miner", "", 1f), (looks.Of("test.both")!.Npc, looks.Of("test.both")!.Animal, looks.Of("test.both")!.Scale));
        Assert.Equal(3, looks.Problems.Count);
        Assert.Null(looks.Of("test.plain"));
        // the base game's document has no entry
        Assert.Empty(SettlerLooks.Parse(XDocument.Load(Path.Combine(Root(), "src/Base/core.game/assets", SettlerLooks.Path))).All);
    }

    static string Root()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir!, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir!;
    }

    [Fact]
    public void AGoodWithAModelOfItsOwnIsDrawnByTheFigureFamilyWithItsTool()
    {
        Tick(Added(1, miner), Added(2, plain));
        Assert.Equal((CharacterFamily.Figure, CoreGameFigureClass.TypeOf("test.miner", "Sword"), "miner"),
            (layer.Get(1)!.Spec.Family, layer.Get(1)!.Spec.Type, layer.Get(1)!.Spec.Profession));
        Assert.Equal(CharacterFamily.Settler, layer.Get(2)!.Spec.Family);
        // the look of a good with a model is drawn as that model, and the settler as itself again without it
        Tick(new SettlerLookChanged(new EntityId(2), 0, miner));
        Assert.Equal((CharacterFamily.Figure, "test.miner|"), (layer.Get(2)!.Spec.Family, layer.Get(2)!.Spec.Type));
        Tick(new SettlerLookChanged(new EntityId(2), 0, null));
        Assert.Equal(CharacterFamily.Settler, layer.Get(2)!.Spec.Family);
    }

    [Fact]
    public void AWholeLookTakesTheToolAndTheClipsAndFacesTheOpponent()
    {
        var before = new SettlerRenderInputsChanged(new EntityId(1), SettlerRenderInputs.None with { Opponent = new FinePos(40, 16) });
        Tick(Added(1, guard), Added(2, plain), before, before with { Settler = new EntityId(2) });
        Tick();
        float stood = layer.Get(2)!.Current.Heading;
        Tick(new SettlerLookChanged(new EntityId(1), 0, soldier), new SettlerLookChanged(new EntityId(2), 0, soldier));
        // the figure drawn anew stands as it stood
        Assert.Equal(stood, layer.Get(2)!.Current.Heading);
        // the guard plays with the soldier's sword as that soldier; the other keeps its empty hand and its own clips
        Assert.Contains(calls, c => c.StartsWith("type 1 0 ", StringComparison.Ordinal) && c.Contains(" Sword "));
        Assert.DoesNotContain(calls, c => c.StartsWith("type 2 ", StringComparison.Ordinal) && c.Contains("Sword"));
        Assert.Null(layer.Get(1)!.Spec.Profession);
        Assert.Equal("plain", layer.Get(2)!.Spec.Profession);
        // both stand beside their opponent: the one that fights turns to it, tick by tick, the other stays as it stands
        float Heading(long id) => layer.Get(id)!.Current.Heading;
        float other = Heading(2);
        for (int i = 0; i < 12; i++) Tick();
        float at = CharacterPose.HeadingTowards(geometry.Vertex(16, 16), geometry.Vertex(40, 16));
        Assert.True(Mathf.Abs(Mathf.AngleDifference(Heading(1), at)) < 0.02f, $"{Heading(1)} instead of {at}");
        Assert.Equal(other, Heading(2));
    }

    [Fact]
    public void AnActionCutShortEndsItsClipAndASettlerPutDownElsewhereIsNotGlided()
    {
        Tick(Added(1, guard));
        Tick(new ActionTimerStarted(new EntityId(1), ActionKinds.Work, 30));
        Assert.Contains(calls, c => c.StartsWith("type 1 4 ", StringComparison.Ordinal));
        Tick();
        Assert.DoesNotContain(calls, c => c.StartsWith("type ", StringComparison.Ordinal));
        Tick(new ActionTimerCut(new EntityId(1)));
        Assert.Contains(calls, c => c.StartsWith("type 1 0 ", StringComparison.Ordinal));

        MotionSample At(int x) => new(new EntityId(1), new FinePos(x, 16), new FinePos(x, 16), -1f, EntityId.None, 0, MotionFlags.None) { Cell = new MapPos(x / 4, 4) };
        Tick([At(20)]);
        Assert.NotEqual(layer.Get(1)!.Previous.Position, layer.Get(1)!.Current.Position);        // the feed's own step glides
        Tick([At(48)], new SettlerPlaced(new EntityId(1), new MapPos(12, 4), new FinePos(48, 16)));
        Assert.Equal(geometry.Vertex(48, 16), layer.Get(1)!.Current.Position);
        Assert.Equal(layer.Get(1)!.Previous.Position, layer.Get(1)!.Current.Position);
    }

    [Fact]
    public void AFigureIsPlacedOverTheFeedAndTheFlashIsAWholeNumberAHalfFloatHolds()
    {
        Tick(Added(1, guard));
        ICharacterStage stage = layer;
        var pose = new CharacterPose(new Vector3(3, 0, 5), 1.5f);
        Assert.True(stage.Place(1, tick, pose, pose with { Heading = 1f }));
        Assert.Equal((pose, 1f), (layer.Get(1)!.Current, layer.Get(1)!.Previous.Heading));
        Assert.False(stage.Place(9, tick, pose));
        // it is out of the picture: where it would be in it now, a quarter of the tick's way on
        ICharacterPlaces places = layer;
        layer.Clock = () => new CharacterClock(tick, 0.25f, 0.1);
        Assert.True(stage.Place(1, tick, pose, pose with { Position = new Vector3(7, 0, 5) }));
        Assert.Equal((false, pose.Position), (places.IsDrawn(1), places.Position(1)));
        Assert.True(places.TryPlace(1, out var place));
        Assert.True(place.DistanceTo(new Vector3(6, 0, 5)) < 1e-4f, $"{place}");
        Assert.False(places.TryPlace(9, out _));
        // without a model there is no clip and no light (a figure without a visual)
        Assert.False(stage.PlayClip(1, "WorkLoop0", tick));
        Assert.False(stage.Flash(1, Colors.White, 0.2f));

        Assert.Equal(0f, CharacterInstance.Glow(Colors.White, 0f));
        var seen = new HashSet<float>();
        foreach (var colour in new[] { Colors.White, Colors.Red, new Color(0, 0.5f, 1), Colors.Black })
            for (int s = 1; s <= 15; s++)
            {
                float v = CharacterInstance.Glow(colour, s / 15f);
                Assert.Equal((float)(Half)v, v);
                Assert.True(seen.Add(v));
            }
        // the shader's way back (character_glow of settler.gdshaderinc)
        int packed = (int)CharacterInstance.Glow(new Color(0.25f, 0.5f, 1f), 0.6f), levels = packed / 16;
        Assert.Equal((9, 1, 2, 4), (packed % 16, levels % 5, levels / 5 % 5, levels / 25));
    }

    [Fact]
    public void AFigureHoldsAToolNobodyStrikesWithAsASoldiersWeapon()
    {
        var clips = new Sadk.Formats.Settings.AnimationList();
        foreach (string name in new[] { "Stand", "StandPickaxe", "StandClaymore0", "Walk", "WorkLoop0", "WorkLoop0Claymore", "WorkLoop0Sword" })
            clips.Add(new Sadk.Formats.Settings.CharacterAnimation(name, name + ".KEX", 0, []));
        Assert.Same(clips, FigureModels.AnimationsOf(clips, "Pickaxe", ""));
        var own = FigureModels.AnimationsOf(clips, "Pickaxe", "Claymore");
        Assert.Equal("WorkLoop0Claymore.KEX", own.Find("WorkLoop0Pickaxe")!.File);
        Assert.Equal("StandClaymore0.KEX", own.Find("StandPickaxe")!.File);                        // not over his shoulder
        Assert.Null(own.Find("WalkPickaxe"));                                                      // the soldier has no walk of his own
        Assert.Same(clips, FigureModels.AnimationsOf(clips, "Sword", "Claymore"));                 // a sword has its strike
        Assert.Null(clips.Find("WorkLoop0Pickaxe"));                                              // the settlers' list as it was
    }

    [Fact]
    public void AFiguresPaletteTakesBlocksOfItsOwnByAnAttribute()
    {
        var palette = Enumerable.Range(0, NpcFile.PaletteBytes).Select(i => (byte)(i / 64)).ToArray();
        var npc = new NpcFile { Kind = "male", Skeleton = "s", Parts = [new NpcPart("m", "c", palette), new NpcPart("n", "d", palette)] };
        var xml = npc.ToXml().Root!;
        Assert.Equal(palette, NpcFile.FromXml(xml).Parts[0].Palette);
        xml.SetAttributeValue("paletteBlocks", "0=8 7=8 16=1 nonsense");
        xml.Elements("part").Last().SetAttributeValue("paletteBlocks", "8=0 0=8");
        var read = NpcFile.FromXml(xml);
        Assert.Equal((8, 1, 8, 8), (read.Parts[0].Palette[0], read.Parts[0].Palette[64], read.Parts[0].Palette[7 * 64], read.Parts[0].Palette[8 * 64]));
        Assert.Equal((8, 0), (read.Parts[1].Palette[0], read.Parts[1].Palette[8 * 64]));               // each from the palette as it was
    }

    [Fact]
    public void ARecordWithOtherEventsKeepsTheRest()
    {
        var motion = new[] { new MotionSample(new EntityId(3), default, default, -1f, EntityId.None, 0, MotionFlags.None) };
        var record = new TickRecord(5, true, new SimEvent[] { Added(1, guard) }, null, 2, motion);
        var other = record.With(new SimEvent[] { new ActionTimerCut(new EntityId(1)) });
        Assert.Equal((5, true, 2, false), (other.Tick, other.BetweenTicks, other.NetTick, other.MoreFollow));
        Assert.Equal(motion, other.Motion.ToArray());
        Assert.IsType<ActionTimerCut>(Assert.Single(other.Events.ToArray()));
        Assert.Single(record.Events.ToArray());
    }
}
