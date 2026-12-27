using System.Xml.Linq;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

public sealed class PresentationDocumentTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    [Fact]
    public void LayersMergeByKeyThenPatchesApplyInLoadOrder()
    {
        var install = Path.Combine(kit.Root, "install");
        Directory.CreateDirectory(Path.Combine(install, "game/settings"));
        File.WriteAllText(Path.Combine(install, "game/settings/buildings.xml"),
            "<Buildings><Building name=\"bakery\" size=\"small\"/><Building name=\"mill\" size=\"medium\"/></Buildings>");
        var a = kit.Mod("a");
        kit.File(a, "assets/game/settings/buildings.xml", "<Buildings><Building name=\"mill\" size=\"large\"/><Building name=\"brewery\"/></Buildings>");
        kit.File(a, "patches/10-bakery.xml", """
            <Patches>
              <Patch file="game/settings/buildings.xml">
                <SetAttribute xpath="//Building[@name='bakery']" name="size" value="medium"/>
                <Insert xpath="//Building[@name='bakery']" position="before"><Building name="well"/></Insert>
                <Remove xpath="//Building[@name='nothing']" optional="true"/>
              </Patch>
            </Patches>
            """);
        var b = kit.Mod("b", extra: "<Dependencies><Requires id=\"a\"/></Dependencies>");
        kit.File(b, "patches/x.xml", """
            <Patch file="game/settings/buildings.xml">
              <Add xpath="/Buildings"><Building name="yeastvat"/></Add>
              <Replace xpath="//Building[@name='brewery']"><Building name="brewery" yeast="1"/></Replace>
            </Patch>
            """);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", install));
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "b", "a" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(vfs, new AssetLoaders()), order);
        var doc = set.Documents!.Get("game/settings/buildings.xml")!;
        Assert.Equal(new[] { "well:", "bakery:medium", "mill:large", "brewery:", "yeastvat:" },
            doc.Root!.Elements().Select(e => $"{e.Attribute("name")!.Value}:{e.Attribute("size")?.Value}"));
        Assert.Equal("1", doc.Root.Elements().Single(e => (string?)e.Attribute("name") == "brewery").Attribute("yeast")!.Value);
        Assert.DoesNotContain(kit.Log, l => l.Contains("nothing']") && l.Contains("matches nothing"));
        set.Unload();
    }

    /// <summary>
    /// Every entry of a merged document names the mod, the file and the line that wrote it, whether it was read with the first
    /// file, merged from another, or written by a patch; an attribute a patch set names the patch.
    /// </summary>
    [Fact]
    public void EveryEntryKnowsTheFileAndTheLineThatWroteIt()
    {
        const string path = "visuals/things.xml";
        var install = Path.Combine(kit.Root, "install");
        Directory.CreateDirectory(Path.Combine(install, "visuals"));
        File.WriteAllText(Path.Combine(install, path), "<Things>\n  <Thing name=\"a\" size=\"1\">\n    <Part/>\n  </Thing>\n  <Thing name=\"b\"/>\n</Things>");
        var a = kit.Mod("a");
        kit.File(a, "assets/" + path, "<Things>\n\n  <Thing name=\"b\">\n    <Part size=\"2\"/>\n  </Thing>\n  <Thing name=\"c\"/>\n</Things>");
        var b = kit.Mod("b", extra: "<Dependencies><Requires id=\"a\"/></Dependencies>");
        kit.File(b, "patches/x.xml", "<Patch file=\"" + path + "\">\n  <Add xpath=\"/Things\">\n    <Thing name=\"d\">\n      <Part/>\n    </Thing>\n  </Add>\n"
                                     + "  <SetAttribute xpath=\"//Thing[@name='a']\" name=\"size\" value=\"9\"/>\n</Patch>");
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", install));
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "a", "b" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(vfs, new AssetLoaders()), order);
        var doc = set.Documents!.Get(path)!;
        XElement Thing(string name) => doc.Root!.Elements("Thing").Single(e => (string?)e.Attribute("name") == name);
        Assert.Equal(new DocumentSource("install", path, 2), DocumentSource.Of(Thing("a")));
        Assert.Equal(new DocumentSource("install", path, 3), DocumentSource.Of(Thing("a").Element("Part")));
        Assert.Equal(new DocumentSource("b", "patches/x.xml", 7), DocumentSource.Of(Thing("a").Attribute("size")));
        Assert.Equal(new DocumentSource("a", path, 3), DocumentSource.Of(Thing("b")));
        Assert.Equal(new DocumentSource("a", path, 4), DocumentSource.Of(Thing("b").Element("Part")!.Attribute("size")));
        Assert.Equal(new DocumentSource("a", path, 6), DocumentSource.Of(Thing("c")));
        Assert.Equal(new DocumentSource("b", "patches/x.xml", 3), DocumentSource.Of(Thing("d")));
        Assert.Equal(new DocumentSource("b", "patches/x.xml", 4), DocumentSource.Of(Thing("d").Element("Part")));
        // the form of the load's own reports; a patch's names the document it changes too
        Assert.Equal("[a] visuals/things.xml:6: wrong", DocumentSource.Describe(path, Thing("c"), "wrong"));
        Assert.Equal("[b] patches/x.xml:3: visuals/things.xml: wrong", DocumentSource.Describe(path, Thing("d"), "wrong"));
        Assert.Null(DocumentSource.Of(XElement.Parse("<Thing/>")));
        Assert.Equal("visuals/things.xml: wrong", DocumentSource.Describe(path, XElement.Parse("<Thing/>"), "wrong"));
        set.Unload();
    }

    /// <summary>
    /// A patch that matches nothing (not optional) is an error of the load, not of the first screen that asks for the document.
    /// </summary>
    [Fact]
    public void APatchThatMatchesNothingFailsTheLoad()
    {
        var install = Path.Combine(kit.Root, "install");
        Directory.CreateDirectory(Path.Combine(install, "game/settings"));
        File.WriteAllText(Path.Combine(install, "game/settings/buildings.xml"), "<Buildings><Building name=\"bakery\"/></Buildings>");
        var a = kit.Mod("a");
        kit.File(a, "patches/10-bakery.xml", """
            <Patch file="game/settings/buildings.xml">
              <Remove xpath="//Building[@name='missing']"/>
            </Patch>
            """);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", install));
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "a" });
        Assert.Empty(errors);
        var e = Assert.Throws<ModLoadException>(() => ModSet.Load(kit.Host(vfs, new AssetLoaders()), order));
        Assert.Contains(e.Diagnostics.Errors, d => d.ToString().Contains("[a]") && d.ToString().Contains("missing") && d.ToString().Contains("matches nothing"));
    }
}
