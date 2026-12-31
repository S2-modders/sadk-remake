using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Sadk.Tests.Settings;

/// <summary>
/// The options' tabs and sections (<see cref="OptionsRegistry"/>, docs/remake/mods.md §6.2 "Where a mod's settings show") and the
/// graphics presets (<see cref="GraphicsPresets"/>, renderer.md §19; <c>Settings::ApplyQualityPreset</c> S 00695860).
/// </summary>
public sealed class OptionsRegistryTests
{
    sealed class Stage(Action<ModSettings> declare) : ISettingsStage
    {
        public void Declare(ModSettings settings) => declare(settings);
    }

    static ModSettings Declared(params (string Mod, Action<ModSettings> Declare)[] mods)
    {
        var s = new ModSettings();
        foreach (var (mod, declare) in mods)
        {
            s.SetTitle(mod, "Title of " + mod);
            s.Declare(mod, new Stage(declare));
        }
        return s;
    }

    static OptionsRegistry Build(ModSettings mods) => EngineOptions.Build(mods, new[] { "engine.camera.forward", "a.toggle" });

    [Fact]
    public void TheEnginesTabsComeFirstAndHaveNoModsTab()
    {
        var r = Build(new ModSettings());
        Assert.Equal(new[] { "display", "graphics", "audio", "keys", "game" }, r.Tabs.Select(t => t.Id));
        Assert.All(r.Tabs, t => Assert.Equal(OptionsRegistry.Engine, t.Owner));
        // every tab shows with the advanced settings
        Assert.Equal(r.Tabs.Select(t => t.Id), r.Shown().Select(t => t.Id));
        Assert.Equal(new[] { "window", "video", "effects", "performance" }, r.SectionsOf("display").Select(s => s.Id));
        Assert.Equal(new[] { "landscape", "objects", "shadows", "water" }, r.SectionsOf("graphics").Select(s => s.Id));
        Assert.Equal(new[] { "interface", "updates" }, r.SectionsOf("game").Select(s => s.Id));
        // the window, then the original's VIDEO group: the overall quality first
        Assert.Equal(EngineOptions.WindowSize, r.Sections.Single(s => s.Id == "window").Items[0]);
        Assert.Equal(EngineOptions.Preset, r.Sections.Single(s => s.Id == "video").Items[0]);
        // a key binding of an action of no known mod: a section titled by its first name part
        Assert.Equal(new[] { "keys", "keys.a" }, r.SectionsOf("keys").Select(s => s.Id));
    }

    [Fact]
    public void WithoutTheAdvancedSettingsTheGraphicsAreTheTopicsAndAFewLists()
    {
        var r = Build(new ModSettings());
        Assert.Equal(new[] { "display", "audio", "keys", "game" }, r.Shown(withAdvanced: false).Select(t => t.Id));
        var sections = r.SectionsOf("display", withAdvanced: false).ToList();
        Assert.Equal(new[] { "window", "video" }, sections.Select(s => s.Id));
        Assert.Equal(new[] { "window.size", "WindowSettings.Mode", "WindowSettings.Screen", "WindowSettings.VSync", "WindowSettings.MaxFps" }, sections[0].Items);
        var video = sections[1];
        Assert.Equal(new[]
        {
            "graphics.preset", "graphics.shadows", "graphics.antiAliasing", "graphics.details", "RenderSettings.WaterLook", "graphics.reflections",
            "RenderSettings.Particles", "RenderSettings.LightModel", "InterfaceSettings.AdvancedGraphics",
        }, video.Items);
        // every topic is there, and what is no topic is a list of words by itself
        Assert.Equal(GraphicsTopics.All.Select(t => t.Item).Order(), video.Items.Where(i => GraphicsTopics.Find(i) is not null).Order());
        Assert.All(EngineOptions.SimpleRender, n => Assert.True(SettingsSchema.Of<RenderSettings>().Find(n)!.Type.IsEnum, n));
        // with them the topics but the overall quality give way: nothing shows twice
        var full = r.SectionsOf("display").Single(s => s.Id == "video").Items;
        Assert.Equal(new[] { EngineOptions.Preset }, full.Where(i => GraphicsTopics.Find(i) is not null));
        Assert.Equal(EngineOptions.AdvancedGraphics, full[^1]);
        Assert.All(GraphicsTopics.All, t => Assert.Equal(t.Item != EngineOptions.Preset, r.IsSimple(t.Item)));
        // only graphics settings are advanced, and all but the few
        var advanced = r.Sections.SelectMany(s => s.Items).Where(r.IsAdvanced).ToList();
        Assert.Equal(SettingsSchema.Of<RenderSettings>().Settings.Select(s => s.Name).Except(EngineOptions.NotShownRender).Except(EngineOptions.SimpleRender)
            .Select(EngineOptions.Item<RenderSettings>).Order(), advanced.Order());
        // a name of the hidden tab, an alias or a group of it opens the tab with the box
        var shown = r.Shown(withAdvanced: false).Select(t => t.Id).ToList();
        Assert.All(new[] { "graphics", "Graphics", "shadows", "water", "effects" }, n => Assert.Equal("display", EngineOptions.TabNamed(r, shown, n)));
        Assert.Equal("audio", EngineOptions.TabNamed(r, shown, "sound"));
        Assert.Null(EngineOptions.TabNamed(r, shown, "nowhere"));
        // off for a new player
        Assert.False(new InterfaceSettings().AdvancedGraphics);
    }

    [Fact]
    public void AModsSectionOnTheGraphicsTabKeepsItWithoutTheAdvancedSettings()
    {
        var r = Build(Declared(("m", s =>
        {
            s.Section("look", tab: "graphics");
            s.Bool("glow", true, SettingScope.User);
        })));
        Assert.Contains(r.Shown(withAdvanced: false), t => t.Id == "graphics");
        Assert.Equal(new[] { "look" }, r.SectionsOf("graphics", withAdvanced: false).Select(s => s.Id));
        Assert.Equal("graphics", EngineOptions.TabNamed(r, r.Shown(withAdvanced: false).Select(t => t.Id).ToList(), "shadows"));
    }

    [Fact]
    public void AModsSectionsStandInTheTabsItNamesInInsertionOrder()
    {
        var mods = Declared(
            ("a", s =>
            {
                s.Section("camera", "!a.camera", tab: "keys");
                s.Bool("shake", true, SettingScope.User);
                // a tab of b's, which loads later
                s.Section("trade", tab: "b.tab");
                s.Int("margin", 3, SettingScope.User);
                s.Int("seed", 1, SettingScope.Startup);
            }),
            ("b", s =>
            {
                s.Tab("b.tab", "!b.tab");
                s.Section("b", tab: "b.tab");
                s.Bool("x", false, SettingScope.User);
                s.Section("camera", tab: "keys");
                s.Bool("y", false, SettingScope.User);
            }));
        var r = Build(mods);
        Assert.Equal("b.tab", r.Tabs[^1].Id);
        Assert.Equal("b", r.Tabs[^1].Owner);
        // the mods' sections in load order, then the key bindings; a section id taken already gets its mod's id
        Assert.Equal(new[] { "camera", "b.camera", "keys", "keys.a" }, r.SectionsOf("keys").Select(s => s.Id));
        Assert.Equal(new[] { "a.shake" }, r.Sections.Single(s => s.Id == "camera").Items);
        Assert.Equal("!a.camera", r.Sections.Single(s => s.Id == "camera").TitleKey);
        Assert.Equal(new[] { "trade", "b" }, r.SectionsOf("b.tab").Select(s => s.Id));
        // the startup setting stands in its section with the user settings (the screens put it under the note)
        Assert.Equal(new[] { "a.margin", "a.seed" }, r.Sections.Single(s => s.Id == "trade").Items);
        // without a title: the mod's
        Assert.Equal("Title of a", r.Sections.Single(s => s.Id == "trade").TitleKey);
        Assert.Empty(r.Problems);
    }

    [Fact]
    public void AModThatNamesNoPlaceGetsATabOfItsOwn()
    {
        var mods = Declared(
            ("plain", s => s.Bool("on", true, SettingScope.User)),
            ("lost", s =>
            {
                s.Section("lost", tab: "nowhere");
                s.Bool("on", true, SettingScope.User);
            }));
        var r = Build(mods);
        Assert.Equal(new[] { "plain", "lost" }, r.Tabs.Skip(5).Select(t => t.Id));
        Assert.Equal("Title of plain", r.Tab("plain")!.TitleKey);
        Assert.Equal(new[] { "plain.on" }, r.SectionsOf("plain").Single().Items);
        Assert.Equal(new[] { "lost.on" }, r.SectionsOf("lost").Single().Items);
    }

    [Fact]
    public void UnlistedSettingsAreLeftOutAndMatchSettingsListed()
    {
        var mods = Declared(("m", s =>
        {
            s.Section("look", tab: "graphics");
            s.Bool("glow", true, SettingScope.User);
            s.Unlisted();
            s.Int("stored", 0, SettingScope.User);
            s.Section("rules", tab: "game");
            s.Int("speed", 2, SettingScope.Match);
        }));
        var r = Build(mods);
        Assert.Equal(new[] { "landscape", "objects", "shadows", "water", "look" }, r.SectionsOf("graphics").Select(s => s.Id));
        Assert.DoesNotContain(r.Sections, s => s.Items.Contains("m.stored"));
        // a section of match settings is shown: outside a match it sets a new match's value, in one it sends the match's command
        Assert.Equal(new[] { "interface", "updates", "rules" }, r.SectionsOf("game").Select(s => s.Id));
        Assert.Contains(r.Sections, s => s.Id == "rules" && s.Items.Contains("m.speed"));
        Assert.True(mods.Has("m.stored"));
    }

    [Fact]
    public void AModSectionThatTakesTheKeyBindingsIdLeavesThemAnother()
    {
        var r = Build(Declared(("m", s =>
        {
            s.Section("keys", tab: "keys");
            s.Bool("on", true, SettingScope.User);
        })));
        Assert.Equal(new[] { "keys", "keys.bindings", "keys.a" }, r.SectionsOf("keys").Select(s => s.Id));
        Assert.Equal(new[] { "m.on" }, r.Sections.Single(s => s.Id == "keys").Items);
        Assert.Equal(OptionsRegistry.Engine, r.Sections.Single(s => s.Id == "keys.bindings").Owner);
        Assert.Empty(r.Problems);
    }

    [Theory]
    [InlineData("forward_plus", new string[0])]
    [InlineData("mobile", new[] { "Upscaler", "FsrSharpness", "Taa", "Ssao", "SsaoIntensity", "SsaoRadius", "SsaoLightAffect", "ShadowSoftness" })]
    [InlineData("gl_compatibility", new[] { "Upscaler", "FsrSharpness", "Taa", "Ssao", "SsaoIntensity", "SsaoRadius", "SsaoLightAffect", "ShadowSoftness",
                                            "DepthOfField", "DepthOfFieldStrength" })]
    public void SettingsWithoutEffectOnTheRunningRendererAreLeftOut(string renderer, string[] left)
    {
        List<string> Items(string? r) => EngineOptions.Build(null, [], r).Sections.SelectMany(s => s.Items).ToList();
        Assert.Equal(left.Select(EngineOptions.Item<RenderSettings>).Order(), Items(null).Except(Items(renderer)).Order());
        // no group is left without a setting
        Assert.All(EngineOptions.Build(null, [], renderer).Sections.Where(s => s.Id != "keys"), s => Assert.NotEmpty(s.Items));
    }

    [Fact]
    public void TheEnginesSectionsNameEveryShownEngineSettingOnce()
    {
        var r = Build(new ModSettings());
        var items = r.Sections.SelectMany(s => s.Items).ToList();
        Assert.Equal(items.Count, items.Distinct().Count());
        foreach (var t in new[] { typeof(RenderSettings), typeof(AudioSettings), typeof(InterfaceSettings), typeof(UpdateSettings) })
            foreach (var s in SettingsSchema.Of(t).Settings)
            {
                var item = $"{t.Name}.{s.Name}";
                // the skipped release is the update box's, not an option
                if (t == typeof(RenderSettings) && EngineOptions.NotShownRender.Contains(s.Name)
                    || t == typeof(UpdateSettings) && s.Name == nameof(UpdateSettings.Skipped))
                    Assert.DoesNotContain(item, items);
                else Assert.Contains(item, items);
            }
        Assert.Equal((typeof(RenderSettings), "Shadows"), EngineOptions.SettingOf("RenderSettings.Shadows") is var (type, s2) ? (type, s2.Name) : default);
        Assert.Null(EngineOptions.SettingOf(EngineOptions.Preset));
    }

    // ── the graphics presets ──

    [Fact]
    public void TheDefaultSettingsAreTheHighestPreset()
    {
        Assert.Equal(GraphicsPresets.Default, GraphicsPresets.Of(new RenderSettings())?.Level);
    }

    [Fact]
    public void EachPresetHoldsItselfOnlyAndAChangeMakesItCustom()
    {
        foreach (var p in GraphicsPresets.All)
        {
            var s = new RenderSettings();
            p.Apply(s);
            Assert.Equal(p.Level, GraphicsPresets.Of(s)?.Level);
            Assert.Single(GraphicsPresets.All, q => q.Holds(s));
            // every value valid
            foreach (var (name, value) in p.Values) Assert.Null(SettingsSchema.Of<RenderSettings>().Find(name)!.Check(value));
        }
        var custom = new RenderSettings { Ssao = true };
        Assert.Null(GraphicsPresets.Of(custom));
        // a look choice is the player's: the preset stays
        Assert.Equal(GraphicsPresets.Default, GraphicsPresets.Of(new RenderSettings
        {
            Sky = SkyStyle.Original, FogCurve = FogCurve.Linear, TerrainOcclusion = GroundOcclusionLevel.Objects, TerrainOcclusionStrength = 2,
        })?.Level);
        Assert.DoesNotContain(GraphicsPresets.All.SelectMany(p => p.Values), v => v.Setting.StartsWith("TerrainOcclusion", StringComparison.Ordinal));
    }

    // ── the graphics topics ──

    static string WordOf(GraphicsTopic topic, RenderSettings s) => topic.StepOf(s) is var i and >= 0 ? topic.Steps[i].TitleKey : GraphicsPresets.CustomKey;

    [Fact]
    public void ATopicsStepsAreValidAndEachHoldsItselfOnly()
    {
        Assert.Equal(GraphicsTopics.All.Count, GraphicsTopics.All.Select(t => t.Item).Distinct().Count());
        foreach (var topic in GraphicsTopics.All)
            for (int i = 0; i < topic.Steps.Count; i++)
            {
                var s = new RenderSettings();
                topic.Steps[i].Apply(s);
                Assert.Equal(i, topic.StepOf(s));
                Assert.Single(topic.Steps, p => p.Holds(s));
                foreach (var (name, value) in topic.Steps[i].Values) Assert.Null(SettingsSchema.Of<RenderSettings>().Find(name)!.Check(value));
            }
        // a value of no step: Custom
        Assert.Equal(-1, GraphicsTopics.AntiAliasing.StepOf(new RenderSettings { Taa = true }));
        Assert.Equal(-1, GraphicsTopics.Shadows.StepOf(new RenderSettings { ShadowMapSize = 8192 }));
    }

    [Fact]
    public void APresetShowsItsOwnWordInTheTopicsCutFromIt()
    {
        foreach (var p in GraphicsPresets.All)
        {
            var s = new RenderSettings();
            p.Apply(s);
            Assert.Equal(p.TitleKey, WordOf(GraphicsTopics.Details, s));
            Assert.Equal(p.Level < 2 ? GraphicsTopics.OffKey : p.TitleKey, WordOf(GraphicsTopics.Shadows, s));
            Assert.Equal(p.Level < 1 ? GraphicsTopics.OffKey : p.TitleKey, WordOf(GraphicsTopics.Reflections, s));
            Assert.NotEqual(GraphicsPresets.CustomKey, WordOf(GraphicsTopics.AntiAliasing, s));
        }
        // each setting of a preset stands in one of the lists always shown, but the effects no preset turns on
        var covered = GraphicsTopics.All.Skip(1).SelectMany(t => t.Steps).SelectMany(p => p.Values).Select(v => v.Setting).Concat(EngineOptions.SimpleRender).ToHashSet();
        Assert.Equal(new[] { nameof(RenderSettings.DepthOfField), nameof(RenderSettings.Ssao) },
            GraphicsPresets.All.SelectMany(p => p.Values).Select(v => v.Setting).Distinct().Where(n => !covered.Contains(n)).Order());
    }

    [Fact]
    public void ATopicChangedAndPutBackIsThePresetAgain()
    {
        foreach (var p in GraphicsPresets.All)
            foreach (var topic in GraphicsTopics.All.Skip(1))
            {
                var s = new RenderSettings();
                p.Apply(s);
                int told = 0, was = topic.StepOf(s);
                s.Changed += () => told++;
                topic.Choose(s, was);
                topic.Choose(s, topic.Steps.Count);
                Assert.Equal(0, told);
                topic.Choose(s, (was + 1) % topic.Steps.Count);
                Assert.Equal((1, (was + 1) % topic.Steps.Count), (told, topic.StepOf(s)));
                Assert.Null(GraphicsPresets.Of(s));
                topic.Choose(s, was);
                Assert.Equal(p.Level, GraphicsPresets.Of(s)?.Level);
            }
        // a mirror or shadows switched off by hand are off, whatever the settings behind them say
        Assert.Equal(GraphicsTopics.OffKey, WordOf(GraphicsTopics.Reflections, new RenderSettings { Reflections = ReflectionMode.Off }));
        Assert.Equal(GraphicsTopics.OffKey, WordOf(GraphicsTopics.Shadows, new RenderSettings { Shadows = false }));
        // and so for the lowest preset, which has no mirror: what a mirror would show is no part of it
        var lowest = new RenderSettings();
        GraphicsPresets.All[0].Apply(lowest);
        lowest.ReflectionDetail = 3;
        Assert.Equal(0, GraphicsPresets.Of(lowest)?.Level);
    }

    [Fact]
    public void ListsPutToALowPresetsWordsKeepTheLightAtTheNextStart()
    {
        // settings as 0.4.0 stored them: the light in no preset and not chosen
        var s = new RenderSettings();
        GraphicsPresets.All[4].Apply(s);
        s.LightModel = LightModel.Godot;
        typeof(SettingsSection).GetMethod("Unchoose", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(s, [nameof(RenderSettings.LightModel)]);
        GraphicsTopics.Shadows.Choose(s, 0);
        GraphicsTopics.Details.Choose(s, 1);
        GraphicsTopics.Reflections.Choose(s, 1);
        s.Particles = ParticleDetail.Low;
        Assert.All(GraphicsPresets.All[1].Values.Where(v => v.Setting != nameof(RenderSettings.LightModel)),
            v => Assert.Equal(v.Value, SettingsSchema.Of<RenderSettings>().Find(v.Setting)!.Get(s)));
        Assert.False(GraphicsPresets.Renew(s));
        Assert.Equal(LightModel.Godot, s.LightModel);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public void APresetStoredBeforeItNamedTheLightGetsIt(int level, bool renewed)
    {
        const string light = nameof(RenderSettings.LightModel);
        RenderSettings Stored()
        {
            // what 0.4.0 stored: the preset's other values
            var s = new RenderSettings();
            var schema = SettingsSchema.Of<RenderSettings>();
            foreach (var (name, value) in GraphicsPresets.All[level].Values) if (name != light) schema.Find(name)!.Set(s, value);
            return s;
        }
        var s = Stored();
        Assert.Equal(renewed, GraphicsPresets.Renew(s));
        Assert.Equal(level, GraphicsPresets.Of(s)?.Level);
        Assert.False(GraphicsPresets.Renew(s));
        // the player's own choice of light stays, Godot's too
        var chosen = Stored();
        SettingsSchema.Of<RenderSettings>().Find(light)!.Set(chosen, LightModel.Godot);
        chosen.Choose(light);
        Assert.False(GraphicsPresets.Renew(chosen));
        Assert.Equal(LightModel.Godot, chosen.LightModel);
        // and settings of no preset are left alone
        var custom = Stored();
        custom.Ssao = true;
        Assert.False(GraphicsPresets.Renew(custom));
    }

    [Fact]
    public void ThePresetsCarryTheOriginalsValues()
    {
        RenderSettings At(int level)
        {
            var s = new RenderSettings();
            GraphicsPresets.All[level].Apply(s);
            return s;
        }
        // S 00695860: ground detail, shadows from the shadow detail above 1/6, the mirror from its quality above 0
        Assert.Equal(new[] { 0f, 0.25f, 0.5f, 0.75f, 1f }, Enumerable.Range(0, 5).Select(l => At(l).GroundDetail));
        Assert.Equal(new[] { false, false, true, true, true }, Enumerable.Range(0, 5).Select(l => At(l).Shadows));
        Assert.Equal(new[] { 2, 4, 6 }, Enumerable.Range(2, 3).Select(l => At(l).ShadowQuality));
        // the original's 512, 1024, 2048 twice over for the remake's shared cascades
        Assert.Equal(new[] { 1024, 2048, 4096 }, Enumerable.Range(2, 3).Select(l => At(l).ShadowMapSize));
        Assert.Equal(new[] { ReflectionMode.Off, ReflectionMode.Planar, ReflectionMode.Planar, ReflectionMode.Planar, ReflectionMode.Planar },
            Enumerable.Range(0, 5).Select(l => At(l).Reflections));
        Assert.Equal(new[] { 1, 2, 3, 4 }, Enumerable.Range(1, 4).Select(l => At(l).ReflectionDetail));
        Assert.Equal(new[] { 0.25f, 0.5f, 0.75f, 1f }, Enumerable.Range(1, 4).Select(l => At(l).MirrorQuality));
        Assert.Equal(new[] { BuildingLodMode.ByDistance, BuildingLodMode.ByDistance, BuildingLodMode.ByDistance, BuildingLodMode.ByDistance, BuildingLodMode.Part0 },
            Enumerable.Range(0, 5).Select(l => At(l).BuildingLod));
        Assert.Equal(new[] { 0f, 0.25f, 0.5f, 0.75f }, Enumerable.Range(0, 4).Select(l => At(l).ObjectDetails));
        // never MSAA (the maintainer, 2026-10-25); FXAA from the second preset; the original's look everywhere
        Assert.All(Enumerable.Range(0, 5).Select(At), s =>
        {
            Assert.Equal(MsaaLevel.Off, s.Msaa);
            Assert.False(s.Ssao || s.Taa || s.DepthOfField);
            Assert.Equal(WaterStyle.Original, s.WaterLook);
            Assert.Equal(TerrainDetail.Low, s.TerrainDetail);
        });
        Assert.Equal(new[] { ScreenSpaceAA.Off, ScreenSpaceAA.Fxaa, ScreenSpaceAA.Fxaa, ScreenSpaceAA.Fxaa, ScreenSpaceAA.Fxaa },
            Enumerable.Range(0, 5).Select(l => At(l).ScreenSpaceAA));
        // the original's cheaper light where no shadows are drawn (integrated graphics), Godot's above
        Assert.Equal(new[] { LightModel.Original, LightModel.Original, LightModel.Godot, LightModel.Godot, LightModel.Godot },
            Enumerable.Range(0, 5).Select(l => At(l).LightModel));
    }

    [Theory]
    // the first start's preset by the adapter's kind (renderer.md §19; the original's fill-rate thresholds S 00695fc0)
    [InlineData(Godot.RenderingDevice.DeviceType.DiscreteGpu, 4)]
    [InlineData(Godot.RenderingDevice.DeviceType.IntegratedGpu, 1)]
    [InlineData(Godot.RenderingDevice.DeviceType.Other, 1)]
    [InlineData(Godot.RenderingDevice.DeviceType.VirtualGpu, 0)]
    [InlineData(Godot.RenderingDevice.DeviceType.Cpu, 0)]
    public void TheFirstStartChoosesThePresetByTheAdapter(Godot.RenderingDevice.DeviceType adapter, int preset) =>
        Assert.Equal(preset, GraphicsPresets.Detected(adapter));

    [Fact]
    public void ASettingsFileWithoutGraphicsIsAFirstStart()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sadk-first-start-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Sadk.Engine.GameFolderSettings.Load(dir);
            Assert.False(file.Holds(typeof(RenderSettings)));
            file.Bind(new RenderSettings());
            Assert.True(file.TrySave());
            Assert.True(Sadk.Engine.GameFolderSettings.Load(dir).Holds(typeof(RenderSettings)));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
