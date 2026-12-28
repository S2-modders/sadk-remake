using System.Xml.Linq;
using League;
using League.Client.Fx;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Xunit;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The lane's sounds and effects (src/Mods/League/Client/Fx/) without Godot: which moments the events make, what keeps them from being a
/// wall of noise, and that the table of the repository names only sounds, effects and moments there are.
/// </summary>
public sealed class PlayFxTests
{
    static readonly EntityId Me = new(100), Foe = new(200), Soldier = new(300), Tower = new(7);

    // the moments of a match in which player 0 is the local one, both heroes there already
    sealed class Heard
    {
        public Heard()
        {
            Moments = new FxMoments(0, ability => ability == "bolt" ? 8 : 0, All.Add) { Burns = (id, on) => Fires.Add((id, on)) };
            Tick(new HeroSpawned(Me, 0, "a"), new HeroSpawned(Foe, 1, "b"), new CoinChanged(0, 300), new LoadoutChanged(0, [], ["", "", "", ""]));
            Assert.Empty(All);
        }

        public FxMoments Moments { get; }

        public List<FxMoment> All { get; } = new();

        public List<(EntityId, bool)> Fires { get; } = new();

        public int Now { get; private set; }

        public string[] Tick(params SimEvent[] events)
        {
            All.Clear();
            Now++;
            foreach (var e in events) Moments.Hear(e, Now);
            Moments.Pass(Now);
            return All.Select(m => m.Name + (m.Own ? "!" : "")).ToArray();
        }
    }

    /// <summary>
    /// A hit is one with somebody who struck it, the own hero's on either side of it; a kill of his brings coin; life regained is none.
    /// </summary>
    [Fact]
    public void HitsAndDeaths()
    {
        var h = new Heard();
        Assert.Equal(["hit"], h.Tick(new LaneUnitLifeChanged(Soldier, 50, 100, Foe)));
        Assert.Equal(["hit!", "hit!"], h.Tick(new LaneUnitLifeChanged(Soldier, 40, 100, Me), new LaneUnitLifeChanged(Me, 40, 100, Soldier)));
        Assert.Empty(h.Tick(new LaneUnitLifeChanged(Me, 60, 100, EntityId.None)));
        Assert.Equal(["death!", "own.coin!"], h.Tick(new LaneUnitDied(Soldier, 1, false, Me, 0, new(3, 4))));
        Assert.Equal(["death"], h.Tick(new LaneUnitDied(Soldier, 1, false, Tower, 0, new(3, 4))));
        Assert.Equal(["death.hero!"], h.Tick(new LaneUnitDied(Me, 0, true, Foe, 1, new(3, 4))));
        Assert.Equal(new MapPos(3, 4), h.All[0].Cell);
        // he is back
        Assert.Equal(["spawn!"], h.Tick(new HeroSpawned(new(101), 0, "a")));
    }

    /// <summary>
    /// An ability is heard at its use and again when its time is over, there where it was aimed.
    /// </summary>
    [Fact]
    public void AStrikeLandsWhenItsTimeIsOver()
    {
        var h = new Heard();
        Assert.Equal(["cast.bolt"], h.Tick(new AbilityUsed(Foe, 1, "bolt", new(9, 9), EntityId.None, 0)));
        for (int i = 1; i < 8; i++) Assert.Empty(h.Tick());
        Assert.Equal(["land.bolt"], h.Tick());
        Assert.Equal(new MapPos(9, 9), h.All[0].Cell);
        Assert.Empty(h.Tick());
    }

    /// <summary>
    /// A recall is heard until it ends; home is only who stood it through.
    /// </summary>
    [Fact]
    public void ARecallEndsAtHomeOrBeforeIt()
    {
        var h = new Heard();
        Assert.Equal(["recall!"], h.Tick(new HeroRecalls(Me, 0, h.Now + 3)));
        Assert.Contains(Me, h.Moments.Recalls.Keys);
        Assert.Empty(h.Tick(new HeroRecalls(Me, 0, 0)));
        Assert.Empty(h.Moments.Recalls);
        h.Tick(new HeroRecalls(Me, 0, h.Now + 3));
        h.Tick();
        Assert.Equal(["home!"], h.Tick(new HeroRecalls(Me, 0, 0)));
    }

    /// <summary>
    /// What the local player buys: a good, an item, a meal (coin gone and nothing in the bag); another player's purchase is not heard.
    /// </summary>
    [Fact]
    public void PurchasesAreTheLocalPlayers()
    {
        var h = new Heard();
        Assert.Equal(["own.buy!"], h.Tick(new CoinChanged(0, 250), new LoadoutChanged(0, ["plank"], ["", "", "", ""])));
        h.Tick(new CoinChanged(0, 200), new LoadoutChanged(0, ["plank", "leather"], ["", "", "", ""]));
        Assert.Equal(["own.item!"], h.Tick(new CoinChanged(0, 100), new LoadoutChanged(0, [], ["topHat", "", "", ""])));
        Assert.Equal(["own.meal!"], h.Tick(new CoinChanged(0, 80), new LaneUnitLifeChanged(Me, 90, 100, EntityId.None)));
        Assert.Empty(h.Tick(new CoinChanged(0, 81)));
        Assert.Empty(h.Tick(new CoinChanged(1, 10), new LoadoutChanged(1, ["plank"], ["", "", "", ""])));
    }

    /// <summary>
    /// A tower that is hit, burns at the end of its life and falls; one that crumbles by itself; an arrow is a tower's when no unit
    /// shot it. A match decided by a verdict brings no headquarters down.
    /// </summary>
    [Fact]
    public void BuildingsBurnAndFall()
    {
        var h = new Heard();
        Assert.Equal(["hit.building!"], h.Tick(new LaneBuildingHit(Tower, 1, false, 500, 800, Me)));
        Assert.Equal(["crumble"], h.Tick(new LaneBuildingHit(Tower, 1, false, 460, 800, EntityId.None)));
        Assert.Empty(h.Fires);
        h.Tick(new LaneBuildingHit(Tower, 1, false, 200, 800, Soldier));
        h.Tick(new LaneBuildingHit(Tower, 1, false, 100, 800, Soldier));
        Assert.Equal([(Tower, true)], h.Fires);
        Assert.Equal(["hit.building", "fall.tower!"], h.Tick(new LaneBuildingHit(Tower, 1, false, 0, 800, Soldier), new TowerFell(1)));
        Assert.Equal([(Tower, true), (Tower, false)], h.Fires);

        Assert.Equal(["hit.building"], h.Tick(new LaneBuildingHit(new(8), 1, true, 300, 600, Soldier)));
        Assert.Empty(h.Tick(new LeagueDecided(0)));
        Assert.Equal(["hit.building", "fall.headquarters!"], h.Tick(new LaneBuildingHit(new(8), 1, true, 0, 600, Soldier), new LeagueDecided(0)));
    }

    /// <summary>
    /// The others' moments keep their distance and are only so many at once; the own hero's always pass.
    /// </summary>
    [Fact]
    public void TwoWavesAreNoWallOfNoise()
    {
        var gate = new FxGate(crowd: 3, crowdTicks: 10);
        Assert.True(gate.Passes("hit", 3, 1, own: false));
        Assert.False(gate.Passes("hit", 3, 3, own: false));
        Assert.True(gate.Passes("hit", 3, 3, own: true));
        Assert.False(gate.Passes("hit", 3, 3, own: true));
        Assert.True(gate.Passes("hit", 3, 4, own: false));
        Assert.True(gate.Passes("death", 0, 4, own: false));
        // three of the others' within ten ticks
        Assert.False(gate.Passes("shot", 0, 5, own: false));
        Assert.True(gate.Passes("shot", 0, 5, own: true));
        Assert.True(gate.Passes("shot", 0, 11, own: false));
    }

    /// <summary>
    /// The repository's table: each of its sounds is a record of the game or of the mod with a file there is, each effect one of the
    /// game's, each moment one the code knows, each ability and effect one of the definitions; every ability is heard.
    /// </summary>
    [Fact]
    public void TheTableNamesWhatThereIs()
    {
        if (!HeroKit.Available) return;
        var table = new FxTable(XDocument.Load(Path.Combine(HeroKit.ModFolder, "assets", FxTable.File)));
        Assert.NotEmpty(table.Looks);
        var own = Sadk.Presentation.Audio.SoundLibrary.ReadDocument(new XDocument(new XElement("Sounds", XDocument.Load(Path.Combine(HeroKit.ModFolder, "patches", "league.xml")).Descendants("Sound"))))
            .ToDictionary(s => s.Key);
        string data = Path.Combine(Simulation.MatchKit.Conversion!, "data");
        var simple = typeof(FxMoments).GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).Where(m => !m.EndsWith('.')).Append("burns").ToHashSet();
        foreach (var (moment, look) in table.Looks)
        {
            string? kind = new[] { FxMoments.Cast, FxMoments.Land, FxMoments.On }.FirstOrDefault(p => moment.StartsWith(p, StringComparison.Ordinal));
            if (kind is null) Assert.Contains(moment, simple);
            else Assert.True(HeroKit.Registry.TryGet(HeroNames.AbilityKind, moment[kind.Length..], out _) || kind == FxMoments.On && HeroKit.Registry.TryGet(HeroNames.EffectKind, moment[kind.Length..], out _), moment);
            foreach (string sound in look.Sounds)
            {
                IReadOnlyList<string> files = own.TryGetValue(sound, out var mine) ? mine.Files
                    : HeroKit.Registry.TryGet("sound", sound, out var e) ? ((Sadk.Engine.Content.SoundDef)e.Definition).FileNames.Select(f => f.Replace(@"[data]", "game").Replace('\\', '/')).ToArray() : [];
                Assert.True(files.Count > 0, $"{moment}: no sound {sound}");
                Assert.All(files, f => Assert.True(File.Exists(Path.Combine(data, f)) || File.Exists(Path.Combine(HeroKit.ModFolder, "assets", f)), $"{sound}: no file {f}"));
                // the mod's own in the world are positional and heard as far as the picture goes, the interface's are not
                if (mine is not null) Assert.Equal((!look.Interface, !look.Interface), (mine.Is3D, mine.AudibleDistanceSq >= 400f * 400f));
                else Assert.False(look.Interface);
            }
            if (look.Effect.Length == 0) continue;
            // a burning building has several
            Assert.All(look.Effect.Split(' '), name => Assert.True(File.Exists(Path.Combine(data, "game/scripts/effects", name + ".pfx.json")), $"{moment}: no effect {name}"));
            // one that never ends by itself needs its seconds; a building burns until it falls
            if (moment != "burns" && File.ReadAllText(Path.Combine(data, "game/scripts/effects", look.Effect + ".pfx.json")).Contains("\"maxLoops\": 0", StringComparison.Ordinal)) Assert.True(look.Seconds > 0, $"{moment}: {look.Effect} has no end");
        }
        foreach (var e in HeroKit.Registry.Entries(HeroNames.AbilityKind))
            Assert.Contains(table.Looks, l => l.Value.Sounds.Length > 0 && (l.Key == FxMoments.Cast + e.Key || l.Key == FxMoments.Land + e.Key));
    }
}
