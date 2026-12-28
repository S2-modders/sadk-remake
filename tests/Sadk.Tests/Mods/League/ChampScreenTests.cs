using System.Xml.Linq;
using Core.Game.Rendering.Characters;
using League;
using League.Client;
using League.Client.Figures;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The screen's data for the champs (src/Mods/League/assets/league, the figures of patches/looks.xml, the pick panel's layout) against the
/// mod's definitions and the game's data.
/// </summary>
public sealed class ChampScreenTests
{
    static XDocument Asset(params string[] path) => XDocument.Load(Path.Combine([HeroKit.ModFolder, "assets", .. path]));

    static XElement Patched(string document) => XDocument.Load(Path.Combine(HeroKit.ModFolder, "patches", "looks.xml")).Root!.Elements("Patch")
        .Single(p => (string?)p.Attribute("file") == document);

    // the mod's entries in the game's document of settler looks
    internal static SettlerLooks Looks => SettlerLooks.Parse(new XDocument(new XElement("SettlerLooks", Patched(SettlerLooks.Path).Descendants("Settler"))));

    /// <summary>
    /// Every mark is an ability's, its words are read, its particle effects are the game's, and an ability without one has the
    /// document's.
    /// </summary>
    [Fact]
    public void TheMarksAreTheAbilities()
    {
        if (!HeroKit.Available) return;
        var document = Asset("league", "marks.xml");
        var table = new MarkTable(document);
        foreach (var e in document.Root!.Elements("Mark"))
        {
            string key = (string)e.Attribute("ability")!;
            Assert.True(HeroKit.Registry.TryGet(HeroNames.AbilityKind, key, out _), key);
            var look = table.Of(key);
            Assert.Equal((e.Attribute("ring") is null, e.Attribute("rise") is null, e.Attribute("colour") is null, e.Attribute("units") is null),
                (look.Ring is null, look.Rise is null, look.Colour is null, look.Units is null));
            if (look.Effect.Length > 0)
                Assert.True(File.Exists(Path.Combine(MatchKit.Conversion!, "data", "game", "scripts", "effects", $"{look.Effect}.pfx.json")), $"{key}: no effect {look.Effect}");
        }
        Assert.Equal((RingMove.Gather, 0.25f), (table.Of("league.ability.battle").Ring!.Value, table.Of("league.ability.battle").Fill));
        var charge = table.Of("league.ability.undermine");
        Assert.Equal((true, 0.5f, 0f, "DemolitionDust"), (charge.AtCell!.Value, charge.Radius!.Value, charge.Beam, charge.Effect));
        var plain = table.Of("league.ability.thunderbolt");
        Assert.Equal((null, null, null, 0f), (plain.AtCell, plain.Ring, plain.Units, plain.Fill));
        Assert.Equal((0.5f, 0.15f), (table.Seconds, plain.Beam));
    }

    /// <summary>
    /// Every champ has a look: a settler good with a tool in its hand, drawn as the figure of its portrait, whose document the game has;
    /// a tool no soldier strikes with is held as a weapon. The heroes and soldiers of the lane wear a look whole.
    /// </summary>
    [Fact]
    public void EveryChampHasItsFigure()
    {
        if (!HeroKit.Available) return;
        var looks = Looks;
        Assert.Empty(looks.Problems);
        foreach (var e in HeroKit.Registry.Entries(LeagueNames.ChampKind))
        {
            var champ = (LeagueChampDef)e.Definition;
            var good = (GoodDef)HeroKit.Registry.Get(BaseKinds.Good, champ.Look).Definition;
            var look = looks.Of(champ.Look)!;
            Assert.Equal((champ.Figure, 1.35f), (look.Npc, look.Scale));
            Assert.True(File.Exists(Path.Combine(MatchKit.Conversion!, "data", "game", "npc", $"{look.Npc}.xml")), look.Npc);
            string tool = ((GoodDef)good.GfxGood!.Entry!.Definition).Name;
            Assert.Equal(tool is "Pickaxe" or "Crook" ? "Claymore" : "", look.Strike);
        }
        Assert.Equal(("Pirat", 1.1f), (looks.Of("league.bandit")!.Npc, looks.Of("league.bandit")!.Scale));
        foreach (string unit in new[] { LeagueNames.HeroGood, LeagueNames.MinionGood })
            Assert.Equal((true, true, false), (looks.Of(unit)!.Fights, looks.Of(unit)!.WholeLook, looks.Of(unit)!.HasModel));
        string marmot = looks.Of(LeagueNames.WardGood)!.Animal;
        var animal = Assert.Single(Patched("game/settings/animals.xml").Descendants(marmot));
        foreach (var file in animal.DescendantsAndSelf().Attributes().Where(a => a.Name != "scale" && a.Name != "name"))
            Assert.True(File.Exists(Path.Combine(MatchKit.Conversion!, "data", "game", ((string)file).Replace("[data]\\", "").Replace('\\', '/').Replace(".KEX", ".glb"))), (string)file);
    }

    /// <summary>
    /// The clip of a blow hits when the soldier's who strikes so does: a figure's by the weapon in its hand or the one it is held as.
    /// </summary>
    [Fact]
    public void ABlowHitsWhenTheSoldiersWithTheWeaponDoes()
    {
        if (!HeroKit.Available) return;
        var times = new BlowTimes(HeroKit.Registry, Looks);
        int Of(string look) => times.Of(HeroKit.Registry.Get(BaseKinds.Good, look));
        int Soldier(string tool) => HeroKit.Registry.Entries(BaseKinds.Good).Select(e => (GoodDef)e.Definition)
            .First(g => g.SettlerType == SettlerType.Soldier && ((GoodDef?)g.GfxGood?.Entry?.Definition)?.Name == tool).Soldier.HitTimes[0];
        Assert.Equal((Soldier("Halberd"), Soldier("Sling"), Soldier("Claymore"), Soldier("Claymore")),
            (Of("league.figure.garibald"), Of("league.figure.kostas"), Of("league.figure.miner"), Of("league.figure.theofanos")));
        Assert.NotEqual(Of("league.figure.garibald"), Of("league.figure.kostas"));
        var bowman = HeroKit.Registry.Entries(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Soldier } g && ((GoodDef?)g.GfxGood?.Entry?.Definition)?.Name == "Bow");
        Assert.Equal(((GoodDef)bowman.Definition).Soldier.HitTimes[0], times.Of(bowman));
        Assert.Equal(times.Of(null), times.Of(HeroKit.Registry.Get(BaseKinds.Good, LeagueNames.WardGood)));
    }

    /// <summary>
    /// The pick panel's cards stand in rows on a screen of the layout's measures.
    /// </summary>
    [Fact]
    public void TheCardsOfElevenChampsFitTheScreen()
    {
        if (!HeroKit.Available) return;
        var panel = Asset("game", "ui", "layout", "league.xml").Root!.Element("pickPanel")!;
        var card = panel.Element("card")!;
        float[] size = Numbers(panel.Element("deployment")!, "size"), step = Numbers(card, "step"), at = Numbers(card.Element("deployment")!, "pos"),
            of = Numbers(card.Element("deployment")!, "size");
        int columns = (int)card.Attribute("columns")!, champs = HeroKit.Registry.Entries(LeagueNames.ChampKind).Count, rows = (champs + columns - 1) / columns;
        Assert.InRange(size[0], columns * step[0], 1024);
        Assert.InRange(size[1], at[1] + (rows - 1) * step[1] + of[1], 768);
        Assert.True(of[0] <= step[0] && of[1] <= step[1]);

        static float[] Numbers(XElement e, string name) => ((string)e.Attribute(name)!).Split(' ').Select(float.Parse).ToArray();
    }

    /// <summary>
    /// Severin's bandits come in the pirate's look.
    /// </summary>
    [Fact]
    public void TheBanditsArePirates()
    {
        if (!HeroKit.Available) return;
        var m = HeroKit.Match();
        m.Hero(0, "league.severin", HeroKit.Field);
        m.Forget();
        m.Do(0, new UseAbility(HeroKit.Field.X, HeroKit.Field.Y));
        var added = m.Events.OfType<EntityAdded>().ToList();
        Assert.Equal(3, added.Count);
        Assert.All(added, e => Assert.Equal("league.bandit", m.Events.OfType<SettlerLookChanged>().Single(l => l.Settler == e.Id).Look!.Key));
    }
}
