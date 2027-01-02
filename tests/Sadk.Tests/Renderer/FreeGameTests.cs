using Core.Game.Rendering.FreeGame;
using Core.Game.Victory;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The free-game panel's rules without a scene tree (sadk-resurrected docs/sim/frontend-screens.md §3.4, §3.5): the setup a map
/// gives the rows (<c>SetMap</c> S 005e8410), the row controls' cycles, the start button rule, the start's copy of the rows into
/// the slots of their start positions (<c>StartFreeGame</c> S 005e7350), the intent the start emits and the world setup the
/// match mode makes of it, and the map chooser's list from the converted packages. They need the converted installation.
/// </summary>
public sealed class FreeGameTests
{
    static FreeGameSetup OnMap(string name)
    {
        var setup = new FreeGameSetup(MatchKit.Registry);
        var map = MatchKit.Map(name);
        setup.SetMap(map.Ref.Path, map.Map);
        return setup;
    }

    /// <summary>
    /// A row's portrait (PlayerRow_Refresh S 005e7830): a computer's is its tribe and level + 1, a human's its tribe and 3; a
    /// closed slot, one without a tribe and a row out of range show none and keep the name they had.
    /// </summary>
    [Fact]
    public void ARowsPortraitIsItsTribeAndLevel()
    {
        Assert.Equal((true, "Scots2"), FreeGamePanel.Portrait(true, new MatchSlot(SlotKind.Computer, 7, AiLevel: 1), "Scots", ""));
        Assert.Equal((true, "Bavarian3"), FreeGamePanel.Portrait(true, new MatchSlot(SlotKind.LocalHuman, 7, AiLevel: 0), "Bavarian", ""));
        Assert.Equal((false, "Egyptian1"), FreeGamePanel.Portrait(true, new MatchSlot(SlotKind.Closed, 7), "Scots", "Egyptian1"));
        Assert.Equal((false, ""), FreeGamePanel.Portrait(true, new MatchSlot(SlotKind.Computer, -1), "Scots", ""));
        Assert.Equal((false, ""), FreeGamePanel.Portrait(false, new MatchSlot(SlotKind.Computer, 7), "Scots", ""));
        // a tribe id is a hash: one with the top bit set (the Bavarians' 0xb0d378a3) is a tribe, not "none"
        Assert.Equal((true, "Bavarian1"), FreeGamePanel.Portrait(true, new MatchSlot(SlotKind.Computer, FreeGameSetup.FallbackTribe), "Bavarian", ""));
    }

    static int Tribe(string key) => MatchKit.Registry.Get(BaseKinds.Tribe, key).OriginalId!.Value;

    [MatchFact]
    public void SetMapTakesTheMapsSlotsAndResetsTribesTeamsAndStarts()
    {
        var map = MatchKit.Map("MP_4P_icicles");
        var fromMap = MatchSetups.MapSlots(map.Map);
        var setup = OnMap("MP_4P_icicles");
        Assert.Equal(4, setup.StartPositions.Count);
        Assert.Equal((map.Map.Info.Width, map.Map.Info.Height), (setup.Width, setup.Height));
        Assert.Equal(SlotKind.LocalHuman, setup.Slot(0).Kind);
        for (int r = 0; r < FreeGameSetup.Rows; r++)
        {
            var s = setup.Slot(r);
            Assert.Equal(r, setup.StartOf(r));
            Assert.Equal(r < Core.Game.Rendering.TeamEmblems.OriginalCount ? r : -1, s.Team);  // team = row index, none past the original's six rows
            Assert.Equal(Tribe("bavarians"), s.Tribe);                 // the combo's, or a computer's from the map (icicles: Bavarians)
            Assert.Equal(fromMap[r].Colour, s.Colour);                 // colours and levels stay the map's
            Assert.Equal(fromMap[r].AiLevel, s.AiLevel);
            if (r > 0) Assert.Equal(fromMap[r].Kind is SlotKind.LocalHuman or SlotKind.RemoteHuman ? SlotKind.Closed : fromMap[r].Kind, s.Kind);
        }
        Assert.Equal(FreeGameSetup.MapStartResources, setup.StartResources);
        Assert.Equal(unchecked((int)0xb0d378a3), FreeGameSetup.FallbackTribe);
        Assert.True(setup.InRange(3));
        Assert.False(setup.InRange(4));
        Assert.True(setup.Active(0));
        Assert.Equal(setup.Slot(1).Kind == SlotKind.Computer, setup.Active(1));
        Assert.True(setup.CanStart);
    }

    /// <summary>
    /// The remake's own (map-editor.md §4.3): a computer row takes the tribe the map stores for its slot, which the original's
    /// <c>SetMap</c> S 005e8410 writes over with the combo's; the player's row, a closed row and a slot without a tribe the list
    /// has keep the combo's.
    /// </summary>
    [MatchFact]
    public void SetMapTakesTheMapsTribes()
    {
        var map = MatchKit.Map("MP_4P_white_desert_sun");
        var fromMap = MatchSetups.MapSlots(map.Map);
        var setup = OnMap("MP_4P_white_desert_sun");
        Assert.Equal(Tribe("egyptians"), fromMap[1].Tribe);
        Assert.Equal(Tribe("egyptians"), fromMap[0].Tribe);
        Assert.Equal(Tribe("bavarians"), setup.Slot(0).Tribe);                  // the player: the combo's, entry 0 at first
        for (int r = 0; r < FreeGameSetup.Rows; r++)
        {
            var expected = setup.Slot(r).Kind == SlotKind.Computer ? fromMap[r].Tribe : Tribe("bavarians");
            Assert.Equal(expected, setup.Slot(r).Tribe);
            Assert.Equal(expected, setup.TribeOf(setup.TribeEntry(r)));        // the combo shows it
        }
        Assert.Equal(Tribe("egyptians"), setup.Slot(1).Tribe);
        // the player's choice stays on the next map
        setup.SetTribe(0, 1);
        setup.SetMap(map.Ref.Path, map.Map);
        Assert.Equal(Tribe("scots"), setup.Slot(0).Tribe);
        // a map slot without a tribe: the row's combo
        map.Map.Info.Players[1] = map.Map.Info.Players[1] with { Tribe = -1 };
        setup.SetTribe(1, 1);
        setup.SetMap(map.Ref.Path, map.Map);
        Assert.Equal(Tribe("scots"), setup.Slot(1).Tribe);
    }

    [MatchFact]
    public void RowControlsCycleAsTheOriginals()
    {
        var setup = OnMap("MP_4P_icicles");
        for (int r = 1; r < 4; r++) setup.SetType(r, 1);
        // team: + 1, −1 once it reaches the rows that play (four: −1 .. 3, a team each)
        Assert.Equal(4, setup.Occupied());
        setup.CycleTeam(2);
        Assert.Equal(3, setup.Slot(2).Team);
        setup.CycleTeam(2);
        Assert.Equal(-1, setup.Slot(2).Team);
        setup.CycleTeam(2);
        Assert.Equal(0, setup.Slot(2).Team);
        // colour: mod 8
        int colour = setup.Slot(1).Colour;
        for (int i = 0; i < 8; i++) setup.CycleColour(1);
        Assert.Equal(colour, setup.Slot(1).Colour);
        // start: mod the start positions
        setup.CycleStart(0);
        Assert.Equal(1, setup.StartOf(0));
        for (int i = 0; i < 3; i++) setup.CycleStart(0);
        Assert.Equal(0, setup.StartOf(0));
        // type: 0 closes, 1 a computer, whose difficulty is the row's own list; the start goes back to the row
        setup.CycleStart(3);
        setup.SetType(3, 0);
        setup.SetType(3, 1);
        setup.SetDifficulty(3, 2);
        Assert.Equal((SlotKind.Computer, 2, 3, 1, 2), (setup.Slot(3).Kind, setup.Slot(3).AiLevel, setup.StartOf(3), setup.TypeEntry(3), setup.DifficultyEntry(3)));
        setup.SetType(3, 0);
        Assert.Equal((SlotKind.Closed, 2, 0, -1), (setup.Slot(3).Kind, setup.Slot(3).AiLevel, setup.TypeEntry(3), setup.DifficultyEntry(3)));
        setup.SetType(0, 0);                                           // row 0's first entry: the player
        Assert.Equal(SlotKind.LocalHuman, setup.Slot(0).Kind);
        // tribe: the entry's property name
        setup.SetTribe(1, 2);
        Assert.Equal(Tribe("egyptians"), setup.Slot(1).Tribe);
        setup.SetTribe(1, 1);
        Assert.Equal(Tribe("scots"), setup.Slot(1).Tribe);
        Assert.Equal(1, setup.TribeEntry(1));
    }

    [MatchFact]
    public void StartRuleWantsDistinctPositionsColoursAndTwoSides()
    {
        var setup = OnMap("MP_2P_steinfjord");
        Assert.True(setup.CanStart);
        setup.CycleStart(0);                                           // both on start position 1
        Assert.False(setup.CanStart);
        setup.CycleStart(0);
        Assert.True(setup.CanStart);
        while (setup.Slot(1).Colour != setup.Slot(0).Colour) setup.CycleColour(1);
        Assert.False(setup.CanStart);
        setup.CycleColour(1);
        // one side: both on team 0; endless allows it, the other win conditions do not
        while (setup.Slot(1).Team != 0) setup.CycleTeam(1);
        setup.WinCondition = 0;
        Assert.True(setup.CanStart);
        setup.WinCondition = 1;
        Assert.False(setup.CanStart);
        setup.CycleTeam(1);
        Assert.True(setup.CanStart);
    }

    [MatchFact]
    public void AVictoryConditionSaysHowManySidesItsMatchNeeds()
    {
        var catalog = MatchKit.Catalog(new SimulationSource("sidesmod", Array.Empty<System.Reflection.Assembly>(),
            new[] { typeof(AloneVictory), typeof(ThreeSidesVictory), typeof(OldVictory), typeof(StricterEndless) }));
        int Of(int win, string? chosen = null) => VictoryConditionNames.MinimumSides(catalog, new VictoryConditionQuery(win, chosen));
        // the original's: every condition but the endless one wants more than one side (S 005e77c0)
        var original = MatchKit.Catalog();
        for (int win = 0; win < 4; win++)
            Assert.Equal(FreeGameSetup.OriginalMinimumSides(win, null), VictoryConditionNames.MinimumSides(original, new VictoryConditionQuery(win)));
        // a mod's own answer, the original's for a condition that gives none, and a layer over a base condition
        Assert.Equal((1, 3, 2, 2, 2), (Of(0, "sides.alone"), Of(0, "sides.three"), Of(0, "sides.old"), Of(1), Of(0)));

        // the start button asks it: two rows on one team, then on two
        var map = MatchKit.Map("MP_2P_steinfjord");
        var setup = new FreeGameSetup(MatchKit.Registry) { MinimumSides = Of };
        setup.SetMap(map.Ref.Path, map.Map);
        setup.SetType(1, 1);
        while (setup.Slot(1).Team != setup.Slot(0).Team) setup.CycleTeam(1);
        foreach (var (name, one) in new[] { ("sides.alone", true), ("sides.three", false), ("sides.old", false) })
        {
            setup.Victory = name;
            Assert.Equal(one, setup.CanStart);
        }
        setup.CycleTeam(1);
        setup.Victory = "sides.old";
        Assert.True(setup.CanStart);
        setup.Victory = "sides.three";
        Assert.False(setup.CanStart);
    }

    [SlotImplementation("sides.alone")]
    public sealed class AloneVictory : VictoryCondition
    {
        public override int MinimumSides => 1;
    }

    [SlotImplementation("sides.three")]
    public sealed class ThreeSidesVictory : VictoryCondition
    {
        public override int MinimumSides => 3;
    }

    // a condition written on the interface before it had the member
    [SlotImplementation("sides.old")]
    public sealed class OldVictory : IVictoryCondition
    {
        public void Begin(in VictoryContext c) { }
        public bool IsEliminated(in VictoryContext c, int player) => false;
        public void UpdateProgress(in VictoryContext c, int player) { }
        public bool IsReached(in VictoryContext c, int player) => false;
        public (int Current, int Goal) Progress(in VictoryContext c, int player) => (0, 0);
        public bool ShowsProgress(in VictoryContext c) => false;
        public void UpdateLocalQuest(in VictoryContext c, int local) { }
    }

    [SlotImplementation(VictoryConditionNames.Endless)]
    public sealed class StricterEndless(IVictoryCondition below) : VictoryCondition(below)
    {
        public override int MinimumSides => base.MinimumSides + 2;
    }

    [MatchFact]
    public void StartCopiesEachRowIntoTheSlotOfItsStartPosition()
    {
        var setup = OnMap("MP_4P_icicles");
        setup.SetType(1, 1);
        setup.SetDifficulty(1, 0);
        setup.SetType(2, 1);
        setup.SetDifficulty(2, 1);
        setup.SetType(3, 0);
        // rows 1 and 2 exchange their positions
        setup.CycleStart(1);
        setup.CycleStart(2);
        setup.CycleStart(2);
        setup.CycleStart(2);
        Assert.Equal((2, 1), (setup.StartOf(1), setup.StartOf(2)));
        var slots = setup.Slots();
        Assert.Equal((SlotKind.Computer, 1, 2), (slots[1].Kind, slots[1].AiLevel, slots[1].Team));   // row 2's data on position 1
        Assert.Equal((SlotKind.Computer, 0, 1), (slots[2].Kind, slots[2].AiLevel, slots[2].Team));   // row 1's on position 2
        // row 1 takes the closed row 3's position: the closed row, written later, overwrites it; row 1 stays on its own
        // slot (frontend-screens.md §3.4); the refined variant writes active rows only and closes the rest
        setup.CycleStart(1);
        Assert.Equal(3, setup.StartOf(1));
        setup.CycleStart(2);
        Assert.Equal(2, setup.StartOf(2));
        slots = setup.Slots();
        Assert.Equal(SlotKind.Closed, slots[3].Kind);
        Assert.Equal((SlotKind.Computer, 0), (slots[1].Kind, slots[1].AiLevel));
        var refined = setup.Slots(activeOnly: true);
        Assert.Equal((SlotKind.Computer, 0), (refined[3].Kind, refined[3].AiLevel));
        Assert.Equal(SlotKind.Closed, refined[1].Kind);
        Assert.All(refined.Skip(4), s => Assert.Equal(SlotKind.Closed, s.Kind));
    }

    [MatchFact]
    public void TheStartsIntentBuildsTheSetupTheRowsShow()
    {
        var setup = OnMap("MP_4P_icicles");
        setup.SetType(1, 1);
        setup.SetDifficulty(1, 2);
        setup.SetTribe(1, 2);
        setup.CycleTeam(1);
        setup.SetType(2, 0);
        setup.StartResources = 0;
        setup.WinCondition = 2;
        setup.FogOfWar = 1;
        var intent = setup.ToIntent("core.mainmenu.main");
        Assert.Equal("core.game.match", intent.Key);
        var p = IntentParams.Create<Core.Game.Rendering.MatchParams>(intent);
        Assert.Equal((0, 2, true, true, "core.mainmenu.main"), (p.Resources, p.Win, p.Reveal, p.Loading, p.Back));
        Assert.Equal(setup.Map, p.Map);
        Assert.True(string.IsNullOrEmpty(p.Victory));
        // a mod's condition chosen in the lobby goes with the intent by its name
        setup.Victory = "hill.hold";
        Assert.Equal("hill.hold", IntentParams.Create<Core.Game.Rendering.MatchParams>(setup.ToIntent("core.mainmenu.main")).Victory);
        // the match mode's setup from the intent: the rows' slots, names left to the map
        var loaded = MatchKit.Map(p.Map!);
        var built = MatchSetups.ForMap(loaded, MatchKit.Registry, p.Slots);
        var expected = setup.Slots();
        for (int i = 0; i < MatchSetup.SlotCount; i++)
        {
            var (a, b) = (expected[i], built.Slots[i]);
            Assert.Equal((a.Kind, a.Team, a.AiLevel, a.Colour), (b.Kind, b.Team, b.AiLevel, b.Colour));
            if (a.Tribe != -1) Assert.Equal(a.Tribe, b.Tribe);
        }
        Assert.Equal((SlotKind.Computer, 2, Tribe("egyptians"), 2), (built.Slots[1].Kind, built.Slots[1].AiLevel, built.Slots[1].Tribe, built.Slots[1].Team));
        Assert.Equal(SlotKind.Closed, built.Slots[2].Kind);
    }

    /// <summary>
    /// The set-up's eight rows (core.game's <c>patches/free-game-rows.xml</c>, <see cref="FreeGameSetup.Rows"/>): a map offers the
    /// rows of its start positions, two, six, seven or eight (MP_6P_ship_ahoi cut down or given two more); every row it offers can
    /// be a computer that starts, a row past them is disabled and carries nothing into the match's set-up (a kind or a value set
    /// on it); with eight the match's world is built with eight players and runs.
    /// </summary>
    [MatchTheory]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void AMapOffersTheRowsOfItsStartPositionsUpToEight(int starts)
    {
        Assert.Equal(MatchSetup.SlotCount, FreeGameSetup.Rows);
        Assert.Equal(FreeGameSetup.Rows, FreeGamePanel.RowNames.Count);
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        var positions = map.Map.Info.StartPositions;
        while (positions.Count > starts) positions.RemoveAt(positions.Count - 1);
        // a seventh and eighth start beside the first and second
        for (int i = 0; positions.Count < starts; i++) positions.Add(new Sadk.Formats.Map.Cell(positions[i].X + 6, positions[i].Y + 6));
        var setup = new FreeGameSetup(MatchKit.Registry);
        setup.SetMap(map.Ref.Path, map.Map);
        Assert.Equal(Enumerable.Range(0, FreeGameSetup.Rows).Select(r => r < starts), Enumerable.Range(0, FreeGameSetup.Rows).Select(setup.InRange));
        for (int r = 1; r < starts; r++) setup.SetType(r, 1);
        // each row its own colour (the map's data may give two rows one)
        for (int r = 0; r < starts; r++)
            while (setup.Slot(r).Colour != r) setup.CycleColour(r);
        // a row past the map's start positions takes no value and, made a computer's anyway, starts nobody
        if (starts < FreeGameSetup.Rows)
        {
            setup.SetValue(starts, "core.game.aiProfile", "ai_strong");
            Assert.Empty(setup.Slot(starts).Values);
            setup.SetType(starts, 1);
        }
        Assert.True(setup.CanStart);
        var slots = setup.Slots(activeOnly: true);
        Assert.Equal(starts, slots.Count(s => s.Kind != SlotKind.Closed));
        Assert.All(slots.Skip(starts), s => Assert.Equal(SlotKind.Closed, s.Kind));
        Assert.All(slots.Skip(starts), s => Assert.Empty(s.Values));

        // the start's intent builds that set-up
        var p = IntentParams.Create<Core.Game.Rendering.MatchParams>(setup.ToIntent("core.mainmenu.main", activeOnly: true));
        var built = MatchSetups.ForMap(map, MatchKit.Registry, p.Slots);
        Assert.Equal(slots.Select(s => s.Kind), built.Slots.Select(s => s.Kind));
        if (starts != FreeGameSetup.Rows) return;
        // eight players: the world has them and runs
        var world = MatchKit.Build(map, built);
        Assert.Equal(8, Enumerable.Range(0, MatchSetup.SlotCount).Count(i => world.System<Core.Game.PlayerTable>()[i].Kind != SlotKind.Closed));
        var host = MatchKit.Host(world);
        int first = world.Tick;
        host.Step(100);
        Assert.Equal(first + 100, world.Tick);
    }

    [Fact]
    public void TheStartResourcesOfferTheDiamondAsTheFourthLevel()
    {
        // core.game's patch adds the hardcore level (3, the campaign's diamond) to the install's three; the entry's index is the level
        if (TestPaths.Conversion() is not { } conversion) return;
        using var vfs = new Sadk.Engine.Assets.VirtualFileSystem();
        vfs.Mount(new Sadk.Engine.Assets.DirectoryLayer("install", Path.Combine(conversion, "data")));
        var mod = new Sadk.Engine.Assets.DirectoryLayer("mod:core.game", Path.Combine(TestPaths.Repository, "src", "Base", "core.game"));
        var docs = new Sadk.Engine.Mods.PresentationDocuments(vfs, new[] { ("core.game", (Sadk.Engine.Assets.VfsLayer)mod) }, _ => { });
        var combo = docs.Get(FreeGamePanel.LayoutFile)!.Root!.Element("Dialog")!.Element("GameSettingsPanel")!.Element("StartResources")!;
        Assert.False(docs.Problems.HasErrors, string.Join("\n", docs.Problems.Select(p => p.Message)));
        int size = (int)combo.Attribute("size")!;
        Assert.Equal(new[] { "HIGH", "MEDIUM", "LOW", "HARDCORE" },
            Enumerable.Range(0, size).Select(i => ((string)combo.Attribute($"string{i}")!).Replace("!LOBBY_MATCHMAKING_STARTRESOURCES_", "")));
        Assert.Equal(Core.Game.StartResourceLevels.Hardcore, size - 1);
        // the rooms between players keep the original's three
        var room = docs.Get("lobby/ui/layout/lobbySetupGameDialog.xml")!.Descendants("StartResources").Single();
        Assert.Equal(("3", null), ((string?)room.Attribute("size"), (string?)room.Attribute("string3")));
        // the level goes with the start's intent to the match
        if (!MatchKit.Available) return;
        var setup = OnMap("MP_4P_icicles");
        setup.StartResources = Core.Game.StartResourceLevels.Hardcore;
        Assert.Equal(3, IntentParams.Create<Core.Game.Rendering.MatchParams>(setup.ToIntent("core.mainmenu.main")).Resources);
    }

    [MatchFact]
    public void MapListHoldsTheFreeGameMapsInTheOriginalsOrder()
    {
        var maps = FreeGameMaps.List(MatchKit.Vfs, "de", "de");
        Assert.Equal(MatchKit.FreeGameMaps.Order(StringComparer.Ordinal), maps.Select(m => m.Name).Order(StringComparer.Ordinal));
        // names without MP_ first (MapListEntry::Less S 00612ec0), then by player count (the remake's own), then by title, ordinal
        Assert.Equal(5, maps.TakeWhile(m => !m.IsMp).Count());
        Assert.All(maps.Skip(5), m => Assert.True(m.IsMp));
        foreach (var part in new[] { maps.Take(5).ToList(), maps.Skip(5).ToList() })
            Assert.Equal(part.OrderBy(m => m.Players).ThenBy(m => m.Title, StringComparer.Ordinal).Select(m => m.Name), part.Select(m => m.Name));
        var steinfjord = maps.Single(m => m.Name == "MP_2P_steinfjord");
        Assert.Equal("Der steinerne Fjord (2 Spieler)", steinfjord.Title);
        Assert.Equal("Der steinerne Fjord ", steinfjord.ShortTitle);
        Assert.Equal("2 · Der steinerne Fjord", steinfjord.ListTitle);
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        Assert.Equal((loaded.Map.Info.StartPositions.Count, loaded.Map.Width, loaded.Map.Height), (steinfjord.Players, steinfjord.Width, steinfjord.Height));
        Assert.NotNull(FreeGameMaps.Preview(MatchKit.Vfs, steinfjord.Path));
        // a campaign map is not a free-game map
        Assert.DoesNotContain(maps, m => m.Name == "C01");
    }

    [Fact]
    public void MapListSortsByPlayerCountThenTitleAndShowsTheCountFirst()
    {
        var maps = FreeGameMaps.Sort(new[]
        {
            new FreeGameMap("maps/MP_4P_b.sadkmap", "MP_4P_b", "Bastion", 4, 64, 64),
            new FreeGameMap("maps/MP_2P_c.sadkmap", "MP_2P_c", "Catapult Duel", 2, 64, 64),
            new FreeGameMap("maps/sp01.sadkmap", "sp01", "Valley (4 players)", 4, 64, 64),
            new FreeGameMap("maps/MP_2P_a.sadkmap", "MP_2P_a", "Bridge", 2, 64, 64),
            new FreeGameMap("maps/MP_6P_e.sadkmap", "MP_6P_e", "Elimination", 6, 64, 64),
            new FreeGameMap("maps/sp02.sadkmap", "sp02", "Alpine (2 players)", 2, 64, 64),
        });
        Assert.Equal(new[] { "sp02", "sp01", "MP_2P_a", "MP_2P_c", "MP_4P_b", "MP_6P_e" }, maps.Select(m => m.Name));
        Assert.Equal("4 · Valley", maps[1].ListTitle);
        Assert.Equal("2 · Bridge", maps[2].ListTitle);
        Assert.Equal("Untitled", new FreeGameMap("maps/x.sadkmap", "x", "Untitled", 0, 64, 64).ListTitle);
    }

    [Theory]
    [InlineData(0, 0, 100, 100, 0f, 118.8f)]
    [InlineData(50, 99, 100, 100, 60f, 0f)]
    [InlineData(55, 30, 110, 110, 60f, 86.181816f)]
    public void StartMarkersStandInThePreviewFromTheBottom(int x, int y, int w, int h, float px, float py)
    {
        var (mx, my) = FreeGameSetup.MarkerAt(new MapPos(x, y), w, h, 120, 120);
        Assert.Equal(px, mx, 3);
        Assert.Equal(py, my, 3);
    }

    /// <summary>
    /// The remake's own: row 0's type offers the computer after the player; a computer plays the row, the match is
    /// watched as row 0's slot (its start position) with the map revealed whatever the fog option says, the option kept for
    /// when the player takes the row back; another map keeps the choice and its difficulty.
    /// </summary>
    [MatchFact]
    public void ARowZeroComputerIsWatchedWithTheMapRevealed()
    {
        var setup = OnMap("MP_4P_icicles");
        Assert.Equal([FreeGameSetup.AiEntry], setup.WatchEntries);
        Assert.False(setup.Watching);
        Assert.False(setup.ShowsDifficulty(0));
        setup.FogOfWar = 0;
        setup.CycleStart(0);
        setup.CycleStart(0);
        setup.SetType(2, 0);                                           // row 2 closed: its start position is row 0's now
        setup.SetType(0, 1);
        setup.SetDifficulty(0, 2);
        Assert.Equal((SlotKind.Computer, 2, 1, true, true, 2), (setup.Slot(0).Kind, setup.Slot(0).AiLevel, setup.TypeEntry(0), setup.Watching, setup.RevealsMap, setup.StartOf(0)));
        Assert.Equal(0, setup.FogOfWar);
        var intent = setup.ToIntent("core.mainmenu.main", activeOnly: true);
        Assert.Equal((2, true), (intent.Int("watch", -1), intent.Params["reveal"] is true));
        Assert.Equal((SlotKind.Computer, 2), (setup.Slots(activeOnly: true)[2].Kind, setup.Slots(activeOnly: true)[2].AiLevel));
        Assert.DoesNotContain(setup.Slots(activeOnly: true), s => s.Kind == SlotKind.LocalHuman);
        Assert.True(setup.CanStart);

        var map = MatchKit.Map("MP_2P_steinfjord");
        setup.SetMap(map.Ref.Path, map.Map);
        Assert.Equal((SlotKind.Computer, 2, 1, 2), (setup.Slot(0).Kind, setup.Slot(0).AiLevel, setup.TypeEntry(0), setup.DifficultyEntry(0)));

        setup.SetType(0, 0);
        Assert.Equal((SlotKind.LocalHuman, 0, false, false), (setup.Slot(0).Kind, setup.TypeEntry(0), setup.Watching, setup.RevealsMap));
        Assert.Equal(-1, setup.ToIntent("core.mainmenu.main").Int("watch", -1));
    }

    /// <summary>
    /// The seat (<see cref="Core.Game.Rendering.MatchSeat"/>): the first local human plays; without one the slot the start names is
    /// watched when it has a player, else the first slot with one.
    /// </summary>
    [Fact]
    public void TheSeatIsTheHumanOrTheWatchedSlot()
    {
        MatchSetup Of(params SlotKind[] kinds) => new() { Slots = kinds.Select(k => new MatchSlot(k)).ToArray() };
        Assert.Equal(new Core.Game.Rendering.MatchSeat(1, true), Core.Game.Rendering.MatchSeat.Of(Of(SlotKind.Computer, SlotKind.LocalHuman), 0));
        Assert.Equal(new Core.Game.Rendering.MatchSeat(2, false), Core.Game.Rendering.MatchSeat.Of(Of(SlotKind.Computer, SlotKind.Closed, SlotKind.Computer), 2));
        Assert.Equal(new Core.Game.Rendering.MatchSeat(0, false), Core.Game.Rendering.MatchSeat.Of(Of(SlotKind.Computer, SlotKind.Closed, SlotKind.Computer), 1));
        Assert.Equal(new Core.Game.Rendering.MatchSeat(2, false), Core.Game.Rendering.MatchSeat.Of(Of(SlotKind.Closed, SlotKind.Closed, SlotKind.Computer)));
    }
}
