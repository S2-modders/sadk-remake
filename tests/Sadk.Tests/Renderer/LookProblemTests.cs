using System.Xml.Linq;
using Core.Game.Rendering;
using Core.Game.Rendering.LivingMap;
using Core.Game.Rendering.Objects;
using Core.Game.Rendering.Particles;
using Core.Game.Rendering.Projectiles;
using Core.Game.Sacrifices;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Presentation.Rendering;
using Sadk.Tests.Mods;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// What a mod gets wrong in the look documents of the effects (<c>visuals/projectiles.xml</c>, <c>buffs.xml</c>,
/// <c>map-objects.xml</c>, <c>resource-hints.xml</c>) stands in the game's log, once, with the mod, the file and the line, and is
/// left out (docs/design-principles.md §7.6).
/// </summary>
public sealed class LookProblemTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    static readonly string[] Documents = [ProjectileLooks.DocumentPath, BuffLooks.Path, MapObjectVisuals.DocumentPath, ResourceHintLooks.DocumentPath,
        ParticleEffects.DocumentPath];

    // the base game's look documents over an installation with the effects "Fire" and "ShipFX", a model and a texture, the good
    // "Gemstones" and the sound "catapult impact"
    (RenderContext Render, List<string> Log, ModSet Set) Context(Action<string> mod)
    {
        string install = Path.Combine(kit.Root, "install");
        void Write(string path, string text)
        {
            var to = Path.Combine(install, path);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.WriteAllText(to, text);
        }
        foreach (string doc in Documents) Write(doc, File.ReadAllText(Path.Combine(TestPaths.Repository, "src", "Base", "core.game", "assets", doc)));
        string folder = ParticleLooks.Parse(XDocument.Load(Path.Combine(install, ParticleEffects.DocumentPath))).EffectFolder;
        foreach (string effect in new[] { "Fire", "ShipFX", "SoldierDamage", "SoldierDefense", "BlindSoldier", "ArcherSpeed", "ShipSpeedUp", "ShipSpeedDown",
                     "Resource_Gemstones", "Resource_Coal", "Resource_Gold", "Resource_IronOre", "Resource_Stone" })
            Write($"{folder}/{effect}.pfx.json", "{}");
        Write("models/spear.glb", "");
        Write("game/buildings/Harbour_decal.glb", "");
        Write(ProjectileLooks.RecordsPath, "<Projectiles><Projectile name=\"CatapultStone\"/><Projectile name=\"Arrow\"/><Projectile/><Projectile/></Projectiles>");
        mod(kit.Mod("wrong"));
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", install));
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "wrong" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(vfs, new AssetLoaders()), order);
        var registry = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(registry, "engine");
        int id = 100;
        foreach (string good in new[] { "Gemstones", "Coal", "Gold", "IronOre", "Stone" })
            registry.Define(BaseKinds.Good, good.ToLowerInvariant(), new GoodDef { Name = good }, "test", id++);
        registry.Define(BaseKinds.Sound, "catapult", new SoundDef { Name = "catapult impact" }, "test", id);
        var log = new List<string>();
        return (new RenderContext(vfs, new AssetCache(vfs, new AssetLoaders()), registry, set.Documents) { LogLine = log.Add }, log, set);
    }

    [Fact]
    public void TheBaseGamesDocumentsHaveNothingToReport()
    {
        var (rc, log, set) = Context(_ => { });
        Assert.Equal(4, ProjectileLooks.Of(rc).Types.Count);
        Assert.Equal(6, BuffLooks.Of(rc).ByBuff.Count);
        Assert.Equal("Fire", MapObjectVisuals.Of(rc).EffectOf("gate"));
        Assert.Equal(5, ResourceHintLooks.Of(rc).Hints.Count);
        Assert.Empty(log);
        set.Unload();
    }

    [Fact]
    public void AWrongNameInAProjectilesLookIsInTheLogWithItsFileAndLineAndIsLeftOut()
    {
        var (rc, log, set) = Context(mod => kit.File(mod, "patches/looks.xml", """
            <Patch file="visuals/projectiles.xml">
              <Add xpath="/ProjectileLooks">
                <Type number="100" mesh="models/spear.glb" flightPFX="NoSuchFlight" impactPFX="fire" impactSound="no such sound" gravity="abc"/>
                <Type number="101" record="99"/>
                <Type number="102" mesh="models/none.glb" texture="models/none.png" rotation="1 2"/>
                <Type number="x1"/>
                <Type/>
              </Add>
              <SetAttribute xpath="/ProjectileLooks/Default" name="number" value="55"/>
            </Patch>
            """));
        var looks = ProjectileLooks.Of(rc);
        const string at = "[wrong] patches/looks.xml:", document = ": visuals/projectiles.xml: ";
        Assert.Equal(new[]
        {
            at + 3 + document + "type 100: the gravity 'abc' is no number",
            at + 3 + document + "type 100: the flightPFX \"NoSuchFlight\" is no particle effect of this mod set: left out",
            at + 3 + document + "type 100: the impactSound \"no such sound\" is no sound of this mod set: left out",
            at + 4 + document + "type 101: game/settings/projectiles.xml has no <Projectile> 99",
            at + 5 + document + "type 102: the mesh \"models/none.glb\" is no model of this mod set: left out",
            at + 5 + document + "type 102: the texture \"models/none.png\" is no texture of this mod set: left out",
            at + 5 + document + "type 102: the rotation '1 2' is not three numbers: it does not tumble",
            at + 6 + document + "a <Type> is left out: the number 'x1' is no whole number",
            at + 7 + document + "a <Type> without a number: left out",
            at + 9 + document + "<Default>: there is no type 55: a type without a look is not drawn",
        }, log);
        Assert.Equal(looks.Problems, log);
        // what is right in the entry stays
        Assert.Equal(new ProjectileLook("type 100") { Mesh = "models/spear.glb", ImpactEffect = "fire" }, looks.Of(100));
        Assert.Equal(new ProjectileLook("type 102"), looks.Of(102));
        // once a context, however often it is asked for
        rc.LogProblems(ProjectileLooks.Of(rc).Problems);
        Assert.Equal(10, log.Count);
        set.Unload();
    }

    [Fact]
    public void AWrongNameInABuffsLookIsInTheLogAndIsLeftOut()
    {
        var (rc, log, set) = Context(mod => kit.File(mod, "assets/visuals/buffs.xml", """
            <BuffLooks>
              <Look buff="settlers.buff.archerSpeed" effect="NoSuchEffect"/>
              <Look buff="settlers.buff.soldierDefense" effect="Fire" bone="No Such Bone" whileMoving="yes"/>
              <Look buff="mymod.nobodys" effect="Fire"/>
              <Look buff="settlers.buff.blindSoldier" effect=""/>
              <Look effect="Fire"/>
              <Wake effect="NoSuchWake"/>
            </BuffLooks>
            """));
        var looks = BuffLooks.Of(rc);
        const string at = "[wrong] visuals/buffs.xml:";
        Assert.Equal(new[]
        {
            at + "2: <Look buff=\"settlers.buff.archerSpeed\">: the effect \"NoSuchEffect\" is no particle effect of this mod set: left out",
            at + "3: <Look buff=\"settlers.buff.soldierDefense\">: the whileMoving 'yes' is neither true nor false",
            at + "6: a <Look> without a buff: left out",
            at + "7: <Wake>: the effect \"NoSuchWake\" is no particle effect of this mod set: left out",
        }, log);
        Assert.Equal("", looks.Wake);
        var named = SimKit.Catalog(SimKit.CoreGame).Named;
        var soldier = looks.For(BuffSet<ISettlerBuff>.Resolve(named, SettlerBuffNames.Registry, SettlerBuffNames.Base), log.Add);
        // nothing starts for the wrong name, nor for the empty one
        Assert.Equal(new[] { "SoldierDamage", "Fire", null, null }, soldier.Select(l => l?.Effect));
        Assert.Equal(4, log.Count);
        // which bones a figure has is seen on the first one that carries the effect
        Assert.Equal(at + "3: <Look buff=\"settlers.buff.soldierDefense\">: the skeleton x.KEX has no bone \"No Such Bone\": the effect stands at the figure's place",
            BuffLookChecks.LacksBone(rc.Document(BuffLooks.Path), soldier[1]!, "x.KEX"));
        // which buffs there are is the match's
        Assert.Equal(new[] { at + "4: <Look buff=\"mymod.nobodys\">: no mod declares this buff: the look is never seen" },
            BuffLookChecks.Undeclared(rc.Document(BuffLooks.Path), named));
        set.Unload();
    }

    [Fact]
    public void AWrongNameInTheMapObjectsAndTheHintsIsInTheLogAndIsLeftOut()
    {
        var (rc, log, set) = Context(mod =>
        {
            kit.File(mod, "patches/looks.xml", """
                <Patch file="visuals/map-objects.xml">
                  <SetAttribute xpath="/MapObjectVisuals/Type[@id='tree']" name="effect" value="NoSuchEffect"/>
                  <SetAttribute xpath="/MapObjectVisuals/Type[@id='tree']" name="growthWidth" value="wide"/>
                  <Add xpath="/MapObjectVisuals"><Type id="mine"/><Fixed id="flag"/><Type id="rock" kind="mapobject.stone" fells="maybe" groundDecal="none.glb"/></Add>
                </Patch>
                """);
            kit.File(mod, "assets/visuals/resource-hints.xml", """
                <ResourceHints>
                  <Hint good="Gemstones" effect="Fire"/>
                  <Hint good="Unobtainium" effect="Fire"/>
                  <Hint good="Coal" effect="NoSuchHint"/>
                  <Hint good="Gold"/>
                </ResourceHints>
                """);
        });
        var objects = MapObjectVisuals.Of(rc);
        const string at = "[wrong] patches/looks.xml:", document = ": visuals/map-objects.xml: ", hints = "[wrong] visuals/resource-hints.xml:";
        Assert.Equal(new[]
        {
            at + 4 + document + "a <Fixed> without an id or an element: left out",
            at + 3 + document + "<Type id=\"tree\">: the growthWidth 'wide' is no number",
            at + 2 + document + "<Type id=\"tree\">: the effect \"NoSuchEffect\" is no particle effect of this mod set: left out",
            at + 4 + document + "a <Type> without an id or a kind: left out",
            at + 4 + document + "<Type id=\"rock\">: the fells 'maybe' is neither true nor false",
            at + 4 + document + "<Type id=\"rock\">: the groundDecal \"none.glb\" is no model of this mod set: left out",
        }, log);
        Assert.Null(objects.EffectOf("tree"));
        Assert.Equal(("mapobject.tree", (0f, 1f), true), (objects.KindOfType("tree"), objects.GrowthOf("tree")!.Value, objects.Fells("tree")));
        Assert.Equal(("mapobject.stone", null), (objects.KindOfType("rock"), objects.GroundDecalOf("rock")));
        log.Clear();
        var looks = ResourceHintLooks.Of(rc);
        Assert.Equal(new[]
        {
            hints + "3: <Hint>: the good \"Unobtainium\" is no good of this mod set: left out",
            hints + "4: <Hint good=\"Coal\">: the effect \"NoSuchHint\" is no particle effect of this mod set: left out",
            hints + "5: a <Hint> without a good or an effect: left out",
        }, log);
        // the mod's hint for a good stands over the base game's
        Assert.Equal("Fire", looks.EffectsOf([(100, "Gemstones")])[100]);
        Assert.Equal("Resource_Coal", looks.EffectsOf([(101, "Coal")])[101]);
        Assert.Contains("neither first nor all", Assert.Single(ResourceHintLooks.Parse(XDocument.Parse("<ResourceHints goods=\"some\"/>")).Problems), StringComparison.Ordinal);
        set.Unload();
    }

    /// <summary>
    /// The base game's documents over a converted installation: every model, effect, sound and good they name is there.
    /// </summary>
    [Fact]
    public void TheShippedDocumentsNameOnlyWhatTheInstallationHas()
    {
        if (!MatchKit.Available) return;
        XDocument Base(string doc) => XDocument.Load(Path.Combine(TestPaths.Repository, "src", "Base", "core.game", "assets", doc));
        var log = new List<string>();
        var bare = new RenderContext(MatchKit.Vfs, new AssetCache(MatchKit.Vfs, new AssetLoaders()), MatchKit.Registry, null) { LogLine = log.Add };
        var effects = ParticleEffects.FilesIn(MatchKit.Vfs, ParticleLooks.Parse(Base(ParticleEffects.DocumentPath)).EffectFolder);
        Assert.True(effects.Count > 50, $"{effects.Count} effects");
        // the context has the installation alone, without the base game's document that names the effects' folder
        var all = LookNames.Of(bare);
        var names = new LookNames { Effect = effects.ContainsKey, Sound = all.Sound, Good = all.Good, Model = all.Model, Texture = all.Texture };
        Assert.False(names.Sound("no such sound") || names.Good("no such good") || names.Model("no such model") || names.Texture("no such texture"));
        Assert.Empty(ProjectileLooks.Parse(Base(ProjectileLooks.DocumentPath), bare.Document(ProjectileLooks.RecordsPath), names).Problems);
        Assert.Empty(MapObjectVisuals.Parse(Base(MapObjectVisuals.DocumentPath), names).Problems);
        Assert.Empty(ResourceHintLooks.Parse(Base(ResourceHintLooks.DocumentPath), names).Problems);
        foreach (var look in BuffLooks.Parse(Base(BuffLooks.Path)).ByBuff.Values) Assert.True(names.Effect(look.Effect), look.Effect);
        Assert.Empty(log);
    }
}
