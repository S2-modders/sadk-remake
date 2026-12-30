using System.Text;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.MapEditor;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The files of a map's own mod in the editor, and the editor's session over a switch of the mod set (docs/remake/map-editor.md §6.2, §8).
/// </summary>
public sealed class KeptSessionTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-mapeditor-kept-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    static MapScriptFile File(string name, string text) => new(name, Encoding.UTF8.GetBytes(text));

    // ── The files ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Start", "script/Start.cs")]
    [InlineData("Start.cs", "script/Start.cs")]
    [InlineData("sacrifices.xml", "script/defs/sacrifices.xml")]
    [InlineData("intents.xml", "script/intents.xml")]
    [InlineData("blast.png", "script/assets/game/gfx/blast.png")]
    [InlineData("boom.ogg", "script/assets/game/sound/boom.ogg")]
    [InlineData("texts.txt", "script/assets/game/language/en/texts.txt")]
    [InlineData("data.lua", "script/data/data.lua")]
    [InlineData("model.glb", "script/assets/model.glb")]
    [InlineData("client/Panel.cs", "script/client/Panel.cs")]
    [InlineData("assets/game/scripts/effects/Blast.xml", "script/assets/game/scripts/effects/Blast.xml")]
    [InlineData("somewhere/blast.png", null)]
    [InlineData("../blast.cs", null)]
    [InlineData(".png", null)]
    [InlineData("", null)]
    public void AFileGoesWhereAModHasIt(string name, string? place) => Assert.Equal(place, ScriptFiles.PlaceOf(name));

    [Fact]
    public void WhatLiesWhereTheGameDoesNotLookIsNamed()
    {
        foreach (var file in new[] { "Start.cs", "blast.png", "mod.xml", "defs/a.xml", "thismap.csproj", ".game/x.dll", "obj/Made.cs", "bin/y.dll", "assets/a.png" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
            System.IO.File.WriteAllText(Path.Combine(folder, file), "x");
        }
        Assert.Equal(["blast.png", "mod.xml"], ScriptFiles.Strays(folder));
        Assert.Equal(["script/Start.cs", "script/assets/a.png", "script/defs/a.xml"], ScriptFiles.Read(folder)!.Select(f => f.Name));
    }

    [Fact]
    public void AnXmlFileThatDoesNotReadIsAProblemWithItsLine()
    {
        var found = ScriptChecks.Problems("valley", [File("script/defs/a.xml", "<Defs>\n<Sacrifice"), File("script/defs/b.xml", ScriptFiles.Definitions())], null);
        Assert.Contains("defs/a.xml", MapScriptBuild.Line(Assert.Single(found)), StringComparison.Ordinal);
    }

    // ── The session ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The map as it stood, unsaved, and everything no package holds are there again; the undo steps are not.
    /// </summary>
    [Fact]
    public void TheSessionIsMadeAgainFromItsPackageAndWhatWasKept()
    {
        if (!MatchKit.Available) return;
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(MatchKit.Conversion!, "data")));
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        s.Name = "valley";
        s.PackagePath = "maps/valley.sadkmap";
        s.LeftOut["assets/a.png"] = [7];
        s.PutScript(File("script/Start.cs", "class Start : MapScript { }"));
        var grid = s.World.System<Core.Game.Map.MapSystem>();
        var top = new FinePos(100, 100);
        int before = grid.HeightAt(top);
        s.World.System<Core.Game.Map.MapSystem>().RaiseLand(HexGrid.CellOfVertex(top), 3, 700);
        int raised = grid.HeightAt(top);
        Assert.NotEqual(before, raised);
        Assert.True(s.History.Unsaved);

        var bytes = MapPackages.Build("valley", EditorWorlds.ExportMap(s.World, s.Opened), null, null, s.WithScripts(new Dictionary<string, byte[]> { ["notes.txt"] = [1] }), null);
        var map = TestPlayMaps.Mount(vfs, "valley", bytes);
        var sidecar = new XElement("Editor");
        TestPlayMaps.Keep(vfs, new EditorStash(s, "core.mapeditor.objects", ["grid"], sidecar, "back", (new Vector3(1, 2, 3), 4, 5, 6)), "said");
        var kept = TestPlayMaps.Kept(vfs)!;
        Assert.Equal((map, "said"), (kept.Map, kept.Says));

        var again = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchMaps.Load(vfs, MatchKit.Registry, kept.Map));
        var stash = kept.Into(again);
        Assert.Same(again, stash.Session);
        Assert.Equal(("core.mapeditor.objects", "back", sidecar), (stash.Mode, stash.Back, stash.Sidecar));
        Assert.Equal((new Vector3(1, 2, 3), 4f, 5f, 6f), stash.Camera);
        Assert.Equal(("valley", "maps/valley.sadkmap", s.Format.Id), (again.Name, again.PackagePath, again.Format.Id));
        Assert.Equal([7], again.LeftOut["assets/a.png"]);
        Assert.Equal("script/Start.cs", Assert.Single(again.Scripts).Name);
        Assert.Equal(raised, again.World.System<Core.Game.Map.MapSystem>().HeightAt(top));
        Assert.True(again.History.Unsaved);
        Assert.False(again.History.CanUndo);
        Assert.Same(bytes, again.Unwritten);

        // open again: nothing is kept, its package is still served
        TestPlayMaps.Took(vfs);
        Assert.Null(TestPlayMaps.Kept(vfs));
        Assert.NotNull(vfs.Find(map));
        TestPlayMaps.Unmount(vfs);
        Assert.Null(vfs.Find(map));
    }
}
