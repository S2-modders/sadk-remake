using System.Text.RegularExpressions;
using System.Xml.Linq;
using League;
using Sadk.Engine.Data;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The screen's data (src/Mods/League/assets) against the mod's definitions and code: a picture for every item and ability, a text
/// in both languages for everything that is named, and every element the panels look for.
/// </summary>
public sealed partial class ScreenLayoutTests
{
    static readonly XElement Layout = XDocument.Load(Path.Combine(HeroKit.ModFolder, "assets", "game", "ui", "layout", "league.xml")).Root!;

    static Dictionary<string, string> Texts(string language) =>
        File.ReadLines(Path.Combine(HeroKit.ModFolder, "assets", "game", "language", language, "league.txt")).Where(l => l.StartsWith('!'))
            .Select(l => l.Split('\t')).ToDictionary(l => l[0], l => l[1]);

    static string Source(params string[] path) => File.ReadAllText(Path.Combine([HeroKit.ModFolder, .. path]));

    static IEnumerable<string> Keys(string kind) => HeroKit.Registry.Entries(kind).Select(e => e.Key);

    [Fact]
    public void EveryItemAndAbilityHasAPicture()
    {
        if (!HeroKit.Available) return;
        var items = Layout.Element("itemPictures")!;
        foreach (var e in HeroKit.Registry.Entries(LeagueNames.ItemKind)) Assert.True(items.Element(((LeagueItemDef)e.Definition).Mesh) is not null, $"{e.Key}: no picture");
        foreach (var e in HeroKit.Registry.Entries(LeagueNames.ChampKind))
            Assert.True(Layout.Element("abilityPictures")!.Element(((LeagueChampDef)e.Definition).Ability) is not null, $"{e.Key}: no picture of its ability");
    }

    [Fact]
    public void EveryNameHasATextInBothLanguages()
    {
        if (!HeroKit.Available) return;
        var (en, de) = (Texts("en"), Texts("de"));
        Assert.Empty(en.Keys.Except(de.Keys).Concat(de.Keys.Except(en.Keys)));
        var needed = new List<string>();
        needed.AddRange(Keys(LeagueNames.GoodKind).Concat(Keys(LeagueNames.ItemKind)).Concat(Keys(HeroNames.EffectKind)));
        needed.AddRange(Keys(LeagueNames.ChampKind).SelectMany(k => new[] { k, $"{k}.role" }));
        needed.AddRange(Keys(HeroNames.AbilityKind).SelectMany(k => new[] { k, $"{k}.text" }));
        needed.AddRange(Enum.GetNames<ItemSlot>().Select(s => $"league.slot.{s.ToLowerInvariant()}"));
        // what the simulation refuses, from the code that refuses it
        foreach (var file in Directory.EnumerateFiles(HeroKit.ModFolder, "*.cs", SearchOption.AllDirectories).Where(f => f.Contains("Heroes") || f.Contains("Shop")))
            needed.AddRange(Refusal().Matches(File.ReadAllText(file)).Select(m => $"league.refused.{m.Groups[1].Value}"));
        // and what the layout and the panels name
        foreach (var file in Directory.EnumerateFiles(Path.Combine(HeroKit.ModFolder, "Client"), "*.cs", SearchOption.AllDirectories).Append(Path.Combine(HeroKit.ModFolder, "assets", "game", "ui", "layout", "league.xml")))
            if (!file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                needed.AddRange(TextKey().Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value));
        needed.AddRange(Key().Matches(Source("Client", "Orders", "HeroOrders.cs")).Select(m => m.Groups[1].Value));
        Assert.Empty(needed.Distinct().Select(k => "!" + k).Except(en.Keys));
        // the same places to fill in
        Assert.All(en, t => Assert.Equal(Place().Matches(t.Value).Select(m => m.Value).Order(), Place().Matches(de[t.Key]).Select(m => m.Value).Order()));
    }

    [Theory]
    [InlineData("HeroPanel.cs", "heroPanel")]
    [InlineData("PickPanel.cs", "pickPanel")]
    [InlineData("ShopPanel.cs", "shopPanel")]
    public void ThePanelsFindTheirElements(string file, string panel)
    {
        string code = Source("Client", "Panels", file);
        var names = Layout.Element(panel)!.Descendants().Select(e => e.Name.LocalName).ToHashSet();
        var asked = Asked().Matches(code).Select(m => m.Groups[1].Value).Where(n => n is not ("Text" or "Shape")).ToList();
        Assert.NotEmpty(asked);
        Assert.Empty(asked.Except(names));
    }

    [GeneratedRegex("Refused\\(\"([a-z-]+)\"\\)")]
    private static partial Regex Refusal();

    [GeneratedRegex("\"!(league\\.[A-Za-z.]*[A-Za-z])\"")]
    private static partial Regex TextKey();

    [GeneratedRegex("\"(league\\.key\\.[a-z]+)\"")]
    private static partial Regex Key();

    [GeneratedRegex("\\{\\d\\}")]
    private static partial Regex Place();

    [GeneratedRegex("(?:GetNode(?:OrNull)?<\\w+>\\(\\$?\"|Child\\(\"|Slot\\(\"|Grid\\(\"|= Text\\(\"|Picture\\(button, \")(\\w+)")]
    private static partial Regex Asked();
}
