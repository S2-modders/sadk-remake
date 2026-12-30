using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Core.Game;
using League;
using Core.MapEditor;
using Sadk.Engine.Assets;
using Sadk.Engine.Data;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// Measures the balance of League of Settlers: whole matches between two computer heroes on the real map, every champ against every
/// other one from both sides and against itself, and a table of how they ended. A tool hosted by the test project like
/// <see cref="LeagueMapTool"/>; it runs only when asked, best in Release:
/// <code><![CDATA[
/// tools/build.sh -c Release
/// LEAGUE_BALANCE=before dotnet test tests/Sadk.Tests -c Release --no-build --filter "FullyQualifiedName~LeagueBalanceTool"
/// ]]></code>
/// <para>
/// The name in <c>LEAGUE_BALANCE</c> is the table's: <c>&lt;name&gt;.csv</c> has a line a match, <c>&lt;name&gt;.txt</c> the summary. The
/// numbers are read from <c>src/Mods/League/defs</c> at the start, so a changed number needs no build. Other switches, each
/// optional:
/// </para>
/// <list type="bullet">
/// <item><c>LEAGUE_BALANCE_MAP</c>: the map's package, else the one <see cref="LeagueMapTool"/> writes.</item>
/// <item><c>LEAGUE_BALANCE_DEFS</c>: another folder of definitions, to try numbers without touching the mod's.</item>
/// <item><c>LEAGUE_BALANCE_OUT</c>: the folder of the tables, else the map's.</item>
/// <item><c>LEAGUE_BALANCE_SEEDS</c>: the matches of a pairing and side (3).</item>
/// <item><c>LEAGUE_BALANCE_CHAMPS</c>: only these champs against the field (<c>miner kostas</c>), or <c>mirror</c> for the mirrors
/// alone.</item>
/// <item><c>LEAGUE_BALANCE_CORES</c>: the matches played at once (4).</item>
/// <item><c>LEAGUE_BALANCE_TRACE</c>: <c>garibald olympus 2</c>, one match's course every half minute instead of the table.</item>
/// </list>
/// </summary>
public sealed class LeagueBalanceTool(ITestOutputHelper output)
{
    static string? Switch(string name) => Environment.GetEnvironmentVariable("LEAGUE_BALANCE" + name) is { Length: > 0 } value ? value : null;

    static int Number(string name, int otherwise) => Switch(name) is { } text ? int.Parse(text, CultureInfo.InvariantCulture) : otherwise;

    static string MapFile => Switch("_MAP") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), $"scratch/league/map/{LeagueMapTool.Name}.sadkmap");

    static string Out => Switch("_OUT") ?? Path.GetDirectoryName(MapFile)!;

    // a match nobody decides is a bug of the rules (the time limit): it ends here all the same
    const int LastTick = 30000;

    const int TicksPerMinute = 600;

    [Fact]
    public void Measure()
    {
        if (Switch("") is not { } name) return;
        Assert.True(MatchKit.Available, "the tool needs the converted installation");
        Directory.CreateDirectory(Out);
        var field = new Field(MapFile, Switch("_DEFS"));
        if (Switch("_TRACE") is { } trace)
        {
            Trace(field, name, trace.Split(' '));
            return;
        }
        var watch = Stopwatch.StartNew();
        var results = new ConcurrentBag<Result>();
        var pairs = Pairings(field.Champs, Number("_SEEDS", 3), Switch("_CHAMPS")).ToList();
        Parallel.ForEach(pairs, new ParallelOptions { MaxDegreeOfParallelism = Number("_CORES", 4) }, p => results.Add(new Watched(field.Match(p.Left, p.Right, p.Seed), p).Play()));
        var table = results.OrderBy(r => r.Of.Left, StringComparer.Ordinal).ThenBy(r => r.Of.Right, StringComparer.Ordinal).ThenBy(r => r.Of.Seed).ToList();
        File.WriteAllLines(Path.Combine(Out, name + ".csv"), table.Select(r => r.Line).Prepend(Result.Header));
        string summary = Summary(table, field.Champs) + $"{table.Count} matches in {watch.Elapsed.TotalSeconds:0} s, {table.Sum(r => (long)r.Tick) / 1000} thousand ticks\n";
        File.WriteAllText(Path.Combine(Out, name + ".txt"), summary);
        output.WriteLine(summary);
    }

    /// <summary>
    /// A match to play: team 0's champ, team 1's, the seed of the world's dice.
    /// </summary>
    sealed record Pairing(string Left, string Right, int Seed);

    // every two champs from both sides, every champ against itself; only those with a named one when some are named
    static IEnumerable<Pairing> Pairings(IReadOnlyList<string> champs, int seeds, string? only)
    {
        var named = only?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (string left in champs)
            foreach (string right in champs)
                if (named is null || (named is ["mirror"] ? left == right : named.Contains(left) || named.Contains(right)))
                    for (int seed = 1; seed <= seeds; seed++) yield return new(left, right, seed);
    }

    // ── a match ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// What all the matches share: the map with its script and the definitions.
    /// </summary>
    sealed class Field
    {
        const string Prefix = "league.";

        readonly LoadedMap map;
        readonly Sadk.Engine.Registry.Registry registry;

        public Field(string file, string? defs)
        {
            Assert.True(File.Exists(file), $"no map {file}: LeagueMapTool makes it");
            byte[] package = File.ReadAllBytes(file);
            registry = MatchKit.RegistryWith(to =>
            {
                foreach (var (mod, content) in OwnGrounds(package)) Assert.Empty(XmlDefinitions.Apply(to, mod, DataSubStage.Definitions, [("defs/content.xml", content)]));
                HeroKit.Define(to, defs);
            })!;
            using var vfs = new VirtualFileSystem();
            vfs.Mount(new MemoryLayer("maps", new Dictionary<string, byte[]> { [EditorMaps.LogicalPath(LeagueMapTool.Name)] = package }));
            map = MatchMaps.Load(vfs, registry, EditorMaps.LogicalPath(LeagueMapTool.Name));
            Champs = registry.Entries(LeagueNames.ChampKind).Select(e => e.Key[Prefix.Length..]).ToList();
        }

        /// <summary>
        /// The champs' keys without the mod's name.
        /// </summary>
        public IReadOnlyList<string> Champs { get; }

        // the grounds the map brings beside the mod: the data-only mod it carries (docs/remake/map-editor.md §4.4)
        static IEnumerable<(string Mod, byte[] Content)> OwnGrounds(byte[] package)
        {
            using var zip = new ZipArchive(new MemoryStream(package));
            foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith("/defs/content.xml", StringComparison.Ordinal)))
            {
                using var to = new MemoryStream();
                using (var from = entry.Open()) from.CopyTo(to);
                yield return (entry.FullName.Split('/')[^3], to.ToArray());
            }
        }

        public World Match(string left, string right, int seed)
        {
            var setup = MatchKit.Setup(map, (i, slot) => i < LeagueNames.Teams ? slot with { Kind = SlotKind.Computer } : slot) with { RandomSeed = (uint)seed * 2654435761u };
            var world = new World(HeroKit.Catalog, setup, new WorldInputs(registry, map.Map, map.ScriptSource(MatchKit.Vfs, MatchKit.SupportFor(map), null, runCode: true)));
            var heroes = world.System<HeroSystem>();
            heroes.Pick(0, Prefix + left);
            heroes.Pick(1, Prefix + right);
            world.TakeEvents();
            return world;
        }
    }

    /// <summary>
    /// What a side did in a match.
    /// </summary>
    sealed class Side
    {
        public int Kills, Deaths, Soldiers, Uses, HeroDamage, SoldierDamage, BuildingDamage, TowerFell;

        public int Level, Coin, Items, TowerLife, HeadquartersLife;
    }

    /// <summary>
    /// How a match ended.
    /// </summary>
    sealed record Result(Pairing Of, int Winner, bool Verdict, int Tick, Side[] Sides)
    {
        public const string Header = "left,right,seed,winner,end,tick,minutes,"
            + "kills0,deaths0,soldiers0,level0,coin0,items0,uses0,dmgHero0,dmgSoldier0,dmgBuilding0,tower0,hq0,towerFell0,"
            + "kills1,deaths1,soldiers1,level1,coin1,items1,uses1,dmgHero1,dmgSoldier1,dmgBuilding1,tower1,hq1,towerFell1";

        public float Minutes => Tick / (float)TicksPerMinute;

        public string Line => string.Join(',', new object[] { Of.Left, Of.Right, Of.Seed, Winner, Verdict ? "verdict" : "headquarters", Tick, Minutes.ToString("0.0", CultureInfo.InvariantCulture) }
            .Concat(Sides.SelectMany(s => new object[]
            {
                s.Kills, s.Deaths, s.Soldiers, s.Level, s.Coin, s.Items, s.Uses, s.HeroDamage, s.SoldierDamage, s.BuildingDamage, s.TowerLife, s.HeadquartersLife, s.TowerFell,
            })));
    }

    /// <summary>
    /// A match that is played and counted.
    /// </summary>
    sealed class Watched
    {
        readonly Dictionary<EntityId, int> life = new();
        readonly Side[] sides = [new(), new()];
        readonly Pairing of;

        public Watched(World world, Pairing of)
        {
            (World, this.of) = (world, of);
            Heroes = world.System<HeroSystem>();
            Lane = world.System<LaneSystem>();
        }

        public World World { get; }

        public HeroSystem Heroes { get; }

        public LaneSystem Lane { get; }

        public IReadOnlyList<Side> Sides => sides;

        public Result Play()
        {
            while (Lane.Winner < 0 && World.Tick < LastTick) Tick();
            return End();
        }

        public void Tick()
        {
            World.BeginTick();
            World.UpdateSystems();
            foreach (var e in World.TakeEvents()) Count(e);
        }

        // the side whose hero it is, or -1
        int HeroSide(EntityId id) => id.IsValid ? Heroes.Players[0].Hero == id ? 0 : Heroes.Players[1].Hero == id ? 1 : -1 : -1;

        void Count(SimEvent e)
        {
            switch (e)
            {
                case LaneUnitLifeChanged c:
                    int before = life.GetValueOrDefault(c.Unit, c.MaxLife);
                    life[c.Unit] = c.Life;
                    if (HeroSide(c.By) is >= 0 and var by && before > c.Life)
                    {
                        if (HeroSide(c.Unit) >= 0) sides[by].HeroDamage += before - c.Life;
                        else sides[by].SoldierDamage += before - c.Life;
                    }
                    break;
                case LaneUnitDied d:
                    life.Remove(d.Unit);
                    if (d.Hero) sides[d.Player].Deaths++;
                    if (HeroSide(d.By) is >= 0 and var killer)
                    {
                        if (d.Hero) sides[killer].Kills++;
                        else sides[killer].Soldiers++;
                    }
                    break;
                case LaneBuildingHit b:
                    int stood = life.GetValueOrDefault(b.Building, b.MaxLife);
                    life[b.Building] = b.Life;
                    if (HeroSide(b.By) is >= 0 and var sieger) sides[sieger].BuildingDamage += stood - b.Life;
                    break;
                case AbilityUsed u:
                    sides[u.Player].Uses++;
                    break;
                case TowerFell t:
                    sides[t.Team].TowerFell = World.Tick;
                    break;
            }
        }

        Result End()
        {
            for (int team = 0; team < LeagueNames.Teams; team++)
            {
                var (side, p) = (sides[team], Heroes.PlayerOf(team)!);
                (side.Level, side.Coin, side.Items) = (p.Level, p.Coin, p.Worn.Count(w => w.Length > 0));
                (side.TowerLife, side.HeadquartersLife) = (Lane.Sides[team].TowerLife, Lane.Sides[team].HeadquartersLife);
            }
            // with a headquarters' fall its life is none; a verdict leaves both standing
            return new Result(of, Lane.Winner, sides[0].HeadquartersLife > 0 && sides[1].HeadquartersLife > 0, World.Tick, sides);
        }
    }

    // ── the summary ──────────────────────────────────────────────────────────────────────────────────────────────────

    static string Summary(List<Result> table, IReadOnlyList<string> champs)
    {
        var s = new StringBuilder();
        var field = table.Where(r => r.Of.Left != r.Of.Right).ToList();
        var mirrors = table.Where(r => r.Of.Left == r.Of.Right).ToList();
        s.AppendLine("champ        | win % |  west  east | min. | verdict % | kills deaths | level items uses | dmg hero soldier building | mirror west/east");
        foreach (string champ in champs)
        {
            var of = field.Where(r => r.Of.Left == champ || r.Of.Right == champ).ToList();
            if (of.Count == 0) continue;
            int Team(Result r) => r.Of.Left == champ ? 0 : 1;
            double Mean(Func<Side, int> what) => of.Average(r => what(r.Sides[Team(r)]));
            double Wins(int team) => 100 * of.Where(r => Team(r) == team).Select(r => r.Winner == team ? 1.0 : 0).DefaultIfEmpty().Average();
            var own = mirrors.Where(r => r.Of.Left == champ).ToList();
            s.AppendLine(FormattableString.Invariant($"{champ,-12} | {100 * of.Average(r => r.Winner == Team(r) ? 1.0 : 0),5:0} | {Wins(0),5:0} {Wins(1),5:0} | {of.Average(r => r.Minutes),4:0.0} | {100 * of.Average(r => r.Verdict ? 1.0 : 0),9:0} | {Mean(x => x.Kills),5:0.0} {Mean(x => x.Deaths),6:0.0} | {Mean(x => x.Level),5:0.0} {Mean(x => x.Items),5:0.0} {Mean(x => x.Uses),4:0} | {Mean(x => x.HeroDamage),8:0} {Mean(x => x.SoldierDamage),7:0} {Mean(x => x.BuildingDamage),8:0} | {own.Count(r => r.Winner == 0)}/{own.Count(r => r.Winner == 1)}, {(own.Count == 0 ? 0 : own.Average(r => r.Minutes)),4:0.0} min., {own.Count(r => r.Verdict)} by verdict"));
        }
        s.AppendLine();
        foreach (var (what, rows) in new[] { ("pairings", field), ("mirrors", mirrors) })
        {
            if (rows.Count == 0) continue;
            var minutes = rows.Select(r => r.Minutes).Order().ToList();
            double Share(Func<Result, bool> which) => 100 * rows.Average(r => which(r) ? 1.0 : 0);
            s.AppendLine(FormattableString.Invariant($"{what}: {rows.Count}; west wins {Share(r => r.Winner == 0):0} %, east {Share(r => r.Winner == 1):0} %; by verdict {Share(r => r.Verdict):0} %; by a headquarters' fall in 12 to 25 minutes {Share(r => !r.Verdict && r.Minutes is >= 12 and <= 25):0} %, before {Share(r => !r.Verdict && r.Minutes < 12):0} %, after {Share(r => !r.Verdict && r.Minutes > 25):0} %; minutes: tenth {minutes[minutes.Count / 10]:0.0}, median {minutes[minutes.Count / 2]:0.0}, nine tenths {minutes[minutes.Count * 9 / 10]:0.0}"));
        }
        s.AppendLine();
        s.AppendLine("wins of the row's champ against the column's, both sides, in percent:");
        s.AppendLine($"{"",-12} {string.Join(' ', champs.Select(c => $"{c[..Math.Min(5, c.Length)],5}"))}");
        foreach (string row in champs)
        {
            var cells = champs.Select(column =>
            {
                var both = field.Where(r => r.Of.Left == row && r.Of.Right == column || r.Of.Left == column && r.Of.Right == row).ToList();
                return both.Count == 0 ? "    -" : FormattableString.Invariant($"{100 * both.Average(r => r.Winner == (r.Of.Left == row ? 0 : 1) ? 1.0 : 0),5:0}");
            }).ToList();
            if (cells.Any(c => c != "    -")) s.AppendLine($"{row,-12} {string.Join(' ', cells)}");
        }
        s.AppendLine();
        return s.ToString();
    }

    // ── one match's course ───────────────────────────────────────────────────────────────────────────────────────────

    void Trace(Field field, string name, string[] of)
    {
        var match = new Watched(field.Match(of[0], of[1], of.Length > 2 ? int.Parse(of[2], CultureInfo.InvariantCulture) : 1), new(of[0], of[1], 1));
        var s = new StringBuilder("min. | where the fight is (0 west's tower .. 100 east's) | soldiers | tower life | headquarters | heroes: where, life, level, coin, kills, items\n");
        while (match.Lane.Winner < 0 && match.World.Tick < LastTick)
        {
            match.Tick();
            if (match.World.Tick % 300 == 0) s.AppendLine(Row(match));
        }
        s.AppendLine(Row(match) + $"  winner {match.Lane.Winner}");
        File.WriteAllText(Path.Combine(Out, name + ".trace.txt"), s.ToString());
        output.WriteLine(s.ToString());
    }

    static string Row(Watched m)
    {
        var lane = m.Lane.LanePoints;
        int from = lane[0].X, to = lane[^1].X;
        int At(MapPos cell) => (cell.X - from) * 100 / (to - from);
        var units = m.Lane.UnitsNear(lane[lane.Count / 2], 1000).OfType<WaveSoldier>().ToList();
        string Front(int team) => units.Where(u => u.Team == team).Select(u => At(u.Cell)).DefaultIfEmpty(team == 0 ? -99 : 199).Aggregate(team == 0 ? Math.Max : Math.Min).ToString(CultureInfo.InvariantCulture);
        string Hero(int team)
        {
            var p = m.Heroes.PlayerOf(team)!;
            var side = m.Sides[team];
            string rest = $"L{p.Level} {p.Coin}c {side.Kills}k {p.Worn.Count(w => w.Length > 0)}i {side.Uses}u";
            return m.Heroes.HeroOf(team) is { } h ? $"{At(h.Cell),4} {h.Life,4}/{h.MaxLife,-4} {(h.Recalling ? "recall" : p.Retreating ? "flees" : h.Order.ToString()),-10} {rest}" : $"dead {rest}";
        }
        var (a, b) = (m.Lane.Sides[0], m.Lane.Sides[1]);
        return FormattableString.Invariant($"{m.World.Tick / (float)TicksPerMinute,4:0.0} | {Front(0),4} {Front(1),4} | {units.Count(u => u.Team == 0),2} {units.Count(u => u.Team == 1),2} | {a.TowerLife,4} {b.TowerLife,4} | {a.HeadquartersLife,4} {b.HeadquartersLife,4} | {Hero(0),-52} | {Hero(1)}");
    }
}
