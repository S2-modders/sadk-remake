using System.Runtime.CompilerServices;
using Core.Game.Settlers;
using League;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The abilities of the three champs, their ends, a save in the middle of each, the commands and the screen's question through the
/// match's host, and the mod loaded as a player's mod is.
/// </summary>
public sealed class HeroAbilityTests
{
    static readonly MapPos Field = HeroKit.Field;

    static MapPos East(int cells) => new(Field.X + cells, Field.Y);

    static LeagueAbilityDef Ability(string key) => HeroKit.Registry.Get<LeagueAbilityDef>(key);

    /// <summary>
    /// Rally: armour and speed for the own soldiers around, not for the enemy's, the far ones or the hero, and exactly gone at its end.
    /// </summary>
    [Fact]
    public void RallyStrengthensTheSoldiersForAWhile()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.garibald", Field);
        var def = Ability("league.ability.rally");
        var near = m.Dummy(0, East(2), armour: 7);
        var far = m.Dummy(0, East(def.Radius + 1), armour: 7);
        var foe = m.Dummy(1, East(1), armour: 7);
        m.Do(0, new UseAbility(Field.X, Field.Y));
        Assert.Equal((7 + def.Armour, 100 + def.Speed), (near.Armour, near.SpeedPercent));
        foreach (var other in new[] { far, foe }) Assert.Equal((7, 100), (other.Armour, other.SpeedPercent));
        Assert.Equal(HeroKit.Registry.Get<LeagueChampDef>("league.garibald").Armour, hero.Armour);
        var used = Assert.Single(m.Seen<AbilityUsed>());
        Assert.Equal((hero.Id, 0, "league.ability.rally", m.World.Tick + 250), (used.Hero, used.Player, used.Ability, used.ReadyAtTick));
        m.Refused(0, new UseAbility(Field.X, Field.Y), "cooldown");
        near.Armour += 5;   // what else changes it meanwhile stays
        Assert.Equal(def.Ticks, m.Until(() => near.SpeedPercent == 100, def.Ticks + 1));
        Assert.Equal(12, near.Armour);
        m.Until(() => m.World.Tick >= used.ReadyAtTick, 300);
        m.Do(0, new UseAbility(Field.X, Field.Y));
    }

    /// <summary>
    /// Thunderbolt: not farther than its range; its strike falls after its delay on one enemy unit there, singes the others beside it,
    /// and falls on the tower.
    /// </summary>
    [Fact]
    public void ThunderboltStrikesAFarCell()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.olympus", Field);
        var def = Ability("league.ability.thunderbolt");
        var foe = m.Dummy(1, East(def.Range));
        var beside = m.Dummy(1, East(def.Range + 1));
        var friend = m.Dummy(0, East(def.Range));
        var clear = m.Dummy(1, East(def.Range + 2));
        m.Refused(0, new UseAbility(Field.X + def.Range + 1, Field.Y), "too-far");
        m.Do(0, new UseAbility(Field.X + def.Range, Field.Y));
        Assert.Equal(def.Ticks, m.Until(() => foe.Life < foe.MaxLife, 50));
        Assert.Equal(500 - def.Damage, foe.Life);
        Assert.Equal(500 - def.Damage * def.Singe / 100, beside.Life);
        Assert.Equal((500, 500), (friend.Life, clear.Life));
        Assert.Contains(m.Seen<LaneUnitLifeChanged>(), e => e.Unit == foe.Id && e.By == hero.Id);

        var lane = m.World.System<LaneSystem>();
        var tower = lane.Tower(1)!;
        HeroMatch.Put(hero, new(tower.Cell.X - 6, tower.Cell.Y + 5));
        m.Heroes.PlayerOf(0)!.AbilityReadyAtTick = 0;
        int before = lane.LifeOf(tower.Id).Life;
        m.Do(0, new UseAbility(tower.Cell.X, tower.Cell.Y));
        m.Tick(def.Ticks);
        Assert.Contains(m.Seen<LaneBuildingHit>(), e => e.Building == tower.Id && e.By == hero.Id);
        Assert.True(lane.LifeOf(tower.Id).Life < before);
    }

    /// <summary>
    /// Run for it: twice as fast, unseen by soldiers and tower though a hero can still strike her, and each enemy she comes past rooted
    /// once; over at its end.
    /// </summary>
    [Fact]
    public void RunForItRootsWhomShePasses()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, "league.moppet", Field);
        var def = Ability("league.ability.run");
        int speed = hero.SpeedPercent;
        var passed = m.Dummy(1, new(Field.X + 4, Field.Y + 1));
        var away = m.Dummy(1, new(Field.X + 4, Field.Y + 4));
        var enemy = m.Hero(1, "league.olympus", new(Field.X + 9, Field.Y + 1));
        m.Do(0, new MoveHero(Field.X + 14, Field.Y));
        m.Do(0, new UseAbility(Field.X, Field.Y));
        int until = m.World.Tick + def.Ticks;
        Assert.Equal((2 * speed, false), (hero.SpeedPercent, hero.Targetable));
        Assert.True(m.Order(1, new AttackWithHero(hero.Id.Value)).Accepted);
        m.Do(1, new MoveHero(enemy.Cell.X, enemy.Cell.Y));
        m.Until(() => passed.RootedUntilTick > m.World.Tick, def.Ticks);
        int root = passed.RootedUntilTick;
        Assert.Equal(m.World.Tick + def.Root, root);
        Assert.Equal(1, HexGrid.Distance(hero.Cell, passed.Cell));
        m.Until(() => enemy.RootedUntilTick > m.World.Tick, def.Ticks);
        // a rooted hero stays where it is and goes on after it
        m.Do(1, new MoveHero(enemy.Cell.X, enemy.Cell.Y + 6));
        var held = enemy.Cell;
        m.Tick(def.Root - 1);
        Assert.Equal(held, enemy.Cell);
        m.Until(() => enemy.Cell != held, 30);
        Assert.Equal(root, passed.RootedUntilTick);
        Assert.Equal(0, away.RootedUntilTick);
        m.Until(() => m.World.Tick >= until, def.Ticks);
        Assert.Equal((speed, true), (hero.SpeedPercent, hero.Targetable));
    }

    /// <summary>
    /// A save in the middle of each ability, of an attack, a slow, a root, a ward and a hero's absence: the loaded match goes on
    /// tick for tick as the unbroken one.
    /// </summary>
    [Theory]
    [InlineData("league.garibald")]
    [InlineData("league.olympus")]
    [InlineData("league.moppet")]
    public void ASaveInTheMiddleOfAnEffectGoesOnAlike(string champ)
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        var hero = m.Hero(0, champ, HeroKit.Shops[0]);
        m.Heroes.PlayerOf(0)!.Coin = 1000;
        foreach (string ware in new[] { "league.water", "league.salt", "league.ice", "league.plank" }) m.Do(0, new Buy(ware));
        HeroMatch.Put(hero, Field);
        var friend = m.Dummy(0, East(1));
        var foe = m.Dummy(1, East(3), life: 5000);
        m.Do(0, new PlaceWard(Field.X - 1, Field.Y));
        m.Do(0, new AttackWithHero(foe.Id.Value));
        m.Until(() => foe.Life < foe.MaxLife, 200);
        var victim = m.Hero(1, "league.moppet", East(4));
        victim.Hurt(100000, hero.Id, 0);
        m.Do(0, new UseAbility(East(3).X, Field.Y));
        m.Tick(3);
        Assert.NotEqual(100, foe.SpeedPercent);

        var again = m.Reloaded();
        Assert.Equal(m.Heroes.StateOf(0), again.Heroes.StateOf(0), (a, b) => Text(a) == Text(b));
        for (int t = 0; t < 260; t++)
        {
            // both leave off in the end: what was lent runs out, in the loaded match too
            if (t == 150)
                foreach (var match in new[] { m, again }) match.Do(0, new MoveHero(Field.X, Field.Y + 8));
            m.Tick();
            again.Tick();
            if (t % 20 == 0) Assert.Equal(m.World.ComputeStateHash(), again.World.ComputeStateHash());
        }
        Assert.Equal(m.World.ComputeStateHash(), again.World.ComputeStateHash());
        Assert.NotNull(again.Heroes.HeroOf(1));
        Assert.Equal((100, 100), (foe.SpeedPercent, friend.SpeedPercent));
        Assert.Equal(m.Events.Where(e => e is not MapChanged).TakeLast(20).Select(e => e.GetType()), again.Events.Where(e => e is not MapChanged).TakeLast(20).Select(e => e.GetType()));
    }

    static string Text(HeroState? s) => s is null ? "" : $"{s} {string.Join(",", s.Bag)} {string.Join(",", s.Worn)}".Replace("System.String[]", "");

    /// <summary>
    /// As a player's: the commands through the match's host, and what the screen asks (<see cref="HeroQuery"/>), which changes nothing.
    /// </summary>
    [Fact]
    public void ThePlayersCommandsAndTheScreensQuestionGoThroughTheHost()
    {
        if (!HeroKit.Available) return;
        var world = HeroKit.Match().World;
        var host = MatchKit.Host(world);
        host.Step(1);   // the session takes commands from the first tick on
        Assert.Equal(SubmitResult.Ok, host.Submit(new PickChamp("league.olympus")));
        var events = SimKit.Events(host.Step(2).Records.ToArray()).ToList();
        host.Submit(new MoveHero(HeroKit.Spawns[0].X + 3, HeroKit.Spawns[0].Y));
        events.AddRange(SimKit.Events(host.Step(60).Records.ToArray()));
        Assert.Equal([("league.pick", null), ("league.move", null)], events.OfType<CommandResolved>().Select(e => (e.Command, e.Result.Reason)));
        var ticket = host.Ask(new HeroQuery(0));
        host.Step(1);
        var state = ticket.Result!;
        Assert.Equal(("league.olympus", new MapPos(HeroKit.Spawns[0].X + 3, HeroKit.Spawns[0].Y), 5, false), (state.Champ, state.Cell, state.Stats.Range, state.AtShop));
        Assert.Equal((world.System<HeroSystem>().HeroOf(0)!.Id, HeroKit.Registry.Get<LeagueChampDef>("league.olympus").Cooldown), (state.Hero, state.Cooldown));
    }

    // out of the test's own frame, so nothing there keeps the set
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Champs(ModSet set)
    {
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        Assert.Equal(["league.garibald", "league.olympus", "league.moppet", .. ChampTests.New], set.Registry.Entries(LeagueNames.ChampKind).Select(e => e.Key));
    }

    /// <summary>
    /// The mod as the game loads a player's mod: its folder with its assembly and definitions, without an error; a champ whose ability
    /// nobody defines stops the load.
    /// </summary>
    [Fact]
    public void TheModLoads()
    {
        if (!HeroKit.Available) return;
        using var kit = new ModTestKit();
        string folder = Path.Combine(kit.ModsFolder, "league");
        foreach (string sub in new[] { "bin", "defs" }) Directory.CreateDirectory(Path.Combine(folder, sub));
        File.WriteAllText(Path.Combine(folder, "mod.xml"), string.Join("\n",
            File.ReadLines(Path.Combine(HeroKit.ModFolder, "mod.xml")).Where(l => !l.Contains("<Client>"))));
        foreach (string f in Directory.EnumerateFiles(Path.Combine(HeroKit.ModFolder, "defs"))) File.Copy(f, Path.Combine(folder, "defs", Path.GetFileName(f)));
        File.Copy(typeof(HeroSystem).Assembly.Location, Path.Combine(folder, "bin", "LeagueMod.dll"));

        ModSet Load()
        {
            var catalog = ModCatalog.Scan(new[] { ModTestKit.CoreGame() }, kit.ModsFolder, Array.Empty<string>());
            var (order, errors) = LoadOrder.Resolve(catalog, new[] { "league" });
            Assert.Empty(errors);
            var vfs = new VirtualFileSystem();
            vfs.Mount(new DirectoryLayer("install", Path.Combine(MatchKit.Conversion!, "data")));
            return ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add }, order);
        }
        var set = Load();
        Champs(set);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");

        string defs = Path.Combine(folder, "defs", "heroes.xml");
        File.WriteAllText(defs, File.ReadAllText(defs).Replace("Ability=\"league.ability.run\"", "Ability=\"league.ability.fly\""));
        var e = Assert.Throws<ModLoadException>(Load);
        Assert.Contains("leagueChamp 'league.moppet': no leagueAbility 'league.ability.fly'", e.Message);
    }
}
