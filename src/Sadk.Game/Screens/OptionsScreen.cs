using System.Globalization;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Engine.Text;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// <c>engine.options {tab?}</c>: the options screen, an overlay of the game's own over any mode (the main menu's
/// "Settings", the map view's "Options") while no mod replaces it (core.game's panel does). Its tabs and their sections come
/// from the options registry (<see cref="EngineOptions.Build"/>, docs/remake/mods.md §6.2: the engine's places, then the mods'),
/// as core.game's panel's do, the advanced graphics settings only with <see cref="InterfaceSettings.AdvancedGraphics"/>. Changes apply at once, and the game keeps them in the game folder's <c>settings.xml</c>
/// (the mods' in their profile); "Defaults" puts the shown tab back. The key bindings are core.game's panel's: their items are
/// left out here.
/// </summary>
public sealed class OptionsOverlay : Overlay
{
    public override object? Open(Intent intent) => new OptionsScreen(Intents, Close, intent.String("tab"));

    public override void Reopen(Intent intent)
    {
        if (View is OptionsScreen screen && intent.String("tab") is { } tab) screen.ShowTab(tab);
    }
}

/// <summary>
/// The options screen's view.
/// </summary>
public sealed partial class OptionsScreen : Control
{
    readonly IntentEmitter intents = null!;
    readonly Action close = null!;
    readonly TabContainer tabs = new() { SizeFlagsVertical = SizeFlags.ExpandFill };
    readonly List<string> shownTabs = new();
    OptionsRegistry registry = new();
    // whether the tabs were made with the advanced graphics settings
    bool advanced;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public OptionsScreen() { }

    public OptionsScreen(IntentEmitter intents, Action close, string? tab)
    {
        this.intents = intents;
        this.close = close;
        Name = "Options";
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);
        // the theme's dialog: opaque, so the mode below does not show through the settings
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(760, 620), ThemeTypeVariation = ThemeVariations.Dialog };
        center.AddChild(panel);
        var box = new VBoxContainer { ThemeTypeVariation = ThemeVariations.ListColumn };
        panel.AddChild(box);
        box.AddChild(UiFonts.Style(new Label { Text = "!engine.options", HorizontalAlignment = HorizontalAlignment.Center }, GaramondRole.Head));
        box.AddChild(tabs);
        BuildTabs();

        var bottom = new HBoxContainer();
        bottom.AddChild(new Label
        {
            Text = "!engine.options.note", ThemeTypeVariation = ThemeVariations.Note, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        var defaults = new Button { Text = "!engine.options.defaults" };
        defaults.Pressed += Defaults;
        bottom.AddChild(defaults);
        var back = new Button { Text = "!engine.options.back", CustomMinimumSize = new Vector2(120, 0) };
        back.Pressed += close;
        bottom.AddChild(back);
        box.AddChild(bottom);
        if (tab is not null) ShowTab(tab);
    }

    /// <summary>
    /// The shown tabs' ids in their order.
    /// </summary>
    public IReadOnlyList<string> Tabs => shownTabs;

    public override void _EnterTree() => InterfaceSettings.Current.Changed += FollowAdvanced;

    public override void _ExitTree() => InterfaceSettings.Current.Changed -= FollowAdvanced;

    // the advanced settings asked for or put away: the tabs anew, after the click on the box
    void FollowAdvanced()
    {
        if (advanced != InterfaceSettings.Current.AdvancedGraphics) Callable.From(Rebuild).CallDeferred();
    }

    void Rebuild()
    {
        if (advanced == InterfaceSettings.Current.AdvancedGraphics) return;
        var tab = tabs.CurrentTab >= 0 && tabs.CurrentTab < shownTabs.Count ? shownTabs[tabs.CurrentTab] : null;
        BuildTabs();
        if (tab is not null) ShowTab(tab);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed(InputActions.Name("ui_cancel"))) return;
        GetViewport().SetInputAsHandled();
        close();
    }

    /// <summary>
    /// Shows a tab by its id, an alias (<see cref="EngineOptions.TabAliases"/>) or a section's id; an unknown name changes
    /// nothing.
    /// </summary>
    public void ShowTab(string name)
    {
        if (EngineOptions.TabNamed(registry, shownTabs, name) is { } id) tabs.CurrentTab = shownTabs.IndexOf(id);
    }

    // ── the tabs ──

    void BuildTabs()
    {
        foreach (var c in tabs.GetChildren())
        {
            tabs.RemoveChild(c);
            c.QueueFree();
        }
        shownTabs.Clear();
        registry = EngineOptions.Build(GameMods.Current?.Settings, InputSettings.Current.Actions.Where(a => InputMap.HasAction(a)).ToList(),
            RenderingServer.GetCurrentRenderingMethod());
        foreach (var problem in registry.Problems) GD.PrintErr($"{EngineIds.Options}: {problem}");
        advanced = InterfaceSettings.Current.AdvancedGraphics;
        foreach (var tab in registry.Shown(advanced))
        {
            var content = new VBoxContainer { ThemeTypeVariation = ThemeVariations.FormColumn };
            foreach (var section in registry.SectionsOf(tab.Id, advanced)) BuildSection(content, section);
            if (content.GetChildCount() == 0)
            {
                content.QueueFree();
                continue;
            }
            var scroll = new ScrollContainer { Name = tab.Id, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            scroll.AddChild(content);
            tabs.AddChild(scroll);
            tabs.SetTabTitle(tabs.GetTabCount() - 1, tab.TitleKey);
            shownTabs.Add(tab.Id);
        }
    }

    /// <summary>
    /// A section: its heading, then its items' rows; the engine's settings of one section type that follow each other as one form,
    /// a mod's startup settings after its user settings under the note that they apply when the mods load again.
    /// </summary>
    void BuildSection(VBoxContainer box, OptionsSectionInfo section)
    {
        var rows = new List<Control>();
        var mods = GameMods.Current?.Settings;
        Type? formType = null;
        var formItems = new List<string>();
        void EndForm()
        {
            if (formType is not null && formItems.Count > 0) rows.Add(new SettingsForm(EngineOptions.CurrentOf(formType), only: formItems.ToList()));
            formType = null;
            formItems.Clear();
        }
        var startup = new List<SettingDescriptor>();
        foreach (var item in section.Items)
        {
            if (EngineOptions.SettingOf(item) is var (type, s) && !(type == typeof(WindowSettings) && s.Name == nameof(WindowSettings.Screen)))
            {
                if (type != formType) EndForm();
                formType = type;
                formItems.Add(s.Name);
                continue;
            }
            EndForm();
            if (item == EngineOptions.Language) rows.Add(BuildLanguages());
            else if (item == EngineOptions.WindowSize) rows.Add(ResolutionRow());
            else if (item == EngineOptions.Item<WindowSettings>(nameof(WindowSettings.Screen))) rows.Add(ScreenRow());
            else if (GraphicsTopics.Find(item) is { } topic) rows.Add(TopicRow(topic));
            else if (mods?.Find(item) is { } d)
            {
                if (d.Scope == SettingScope.Startup) startup.Add(d);
                else rows.Add(ModSettingRow(mods, d));
            }
            // a key binding (input:<action>): core.game's panel has them
        }
        EndForm();
        if (startup.Count > 0 && mods is not null)
        {
            rows.Add(new Label { Text = "!engine.options.mods.startup", AutowrapMode = TextServer.AutowrapMode.WordSmart, ThemeTypeVariation = ThemeVariations.Note });
            rows.AddRange(startup.Select(d => ModSettingRow(mods, d)));
        }
        if (rows.Count == 0) return;
        var heading = SettingsForm.Heading(section.TitleKey);
        // a mod's title as it is shown
        if (!section.TitleKey.StartsWith('!')) heading.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        box.AddChild(heading);
        foreach (var r in rows) box.AddChild(r);
    }

    // ── language ──

    VBoxContainer BuildLanguages()
    {
        var box = new VBoxContainer();
        var languages = new VBoxContainer();
        var group = new ButtonGroup();
        box.AddChild(SettingsForm.Heading("!engine.options.language"));
        box.AddChild(languages);
        box.AddChild(new Label
        {
            Text = "!engine.options.language.note", ThemeTypeVariation = ThemeVariations.Note,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        void Refresh() => RefreshLanguages(languages, group);
        Refresh();
        if (Locale.Current is { } text)
        {
            text.Changed += Refresh;
            box.TreeExiting += () => text.Changed -= Refresh;
        }
        return box;
    }

    /// <summary>
    /// The languages the text service has tables for, each by its own name and code, a partial one named as such
    /// (<see cref="LanguageList"/>), with what it lacks and its translator below.
    /// </summary>
    void RefreshLanguages(VBoxContainer languages, ButtonGroup group)
    {
        foreach (var c in languages.GetChildren()) { languages.RemoveChild(c); c.QueueFree(); }
        var service = Locale.Current;
        if (service is null) return;
        foreach (var code in service.Languages)
        {
            var b = new CheckBox
            {
                Text = LanguageList.Entry(service, code), ButtonGroup = group, ButtonPressed = code == service.Language,
                AutoTranslateMode = AutoTranslateModeEnum.Disabled, Name = code,
            };
            b.Toggled += on =>
            {
                if (on && code != Locale.Current?.Language) intents.Emit(EngineIds.Language, ("code", code));
            };
            languages.AddChild(b);
            if (LanguageList.Tip(service, code) is { Length: > 0 } tip)
                languages.AddChild(new Label
                {
                    Text = tip, ThemeTypeVariation = ThemeVariations.Note, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                });
        }
    }

    // ── the window ──

    static Control ResolutionRow()
    {
        var s = WindowSettings.Current;
        var sizes = new OptionButton { AutoTranslateMode = AutoTranslateModeEnum.Disabled, Name = "Resolution" };
        var listed = new List<Vector2I>();
        void ShowSizes()
        {
            listed.Clear();
            sizes.Clear();
            // a full screen always has the screen's resolution: shown, not chosen
            bool windowed = s.Shown == WindowMode.Windowed;
            sizes.Disabled = !windowed;
            if (!windowed)
            {
                var native = WindowSettings.ScreenSize(s.Screen);
                sizes.AddItem($"{native.X} × {native.Y}");
                sizes.Select(0);
                return;
            }
            listed.AddRange(s.Sizes(s.Screen));
            foreach (var v in listed) sizes.AddItem($"{v.X} × {v.Y}");
            sizes.Select(listed.IndexOf(new Vector2I(s.Width, s.Height)));
        }
        sizes.ItemSelected += i =>
        {
            var v = listed[(int)i];
            if (v == new Vector2I(s.Width, s.Height)) return;
            (s.Width, s.Height) = (v.X, v.Y);
            s.Choose(nameof(WindowSettings.Width));
            s.Choose(nameof(WindowSettings.Height));
            s.NotifyChanged();
        };
        var row = Hint(SettingsForm.Row("!engine.window.resolution", sizes), "!engine.window.resolution.tip");
        ShowSizes();
        // the sizes follow changes made elsewhere; the subscription goes with the view
        s.Changed += ShowSizes;
        row.TreeExiting += () => s.Changed -= ShowSizes;
        return row;
    }

    static HBoxContainer ScreenRow()
    {
        var s = WindowSettings.Current;
        var screens = new OptionButton { Name = "Screen" };
        int count = DisplayServer.GetName() == "headless" ? 1 : DisplayServer.GetScreenCount();
        screens.AddItem("!engine.window.screen.auto");
        for (int i = 0; i < count; i++)
        {
            var size = DisplayServer.GetName() == "headless" ? Vector2I.Zero : DisplayServer.ScreenGetSize(i);
            screens.AddItem($"{i + 1}: {size.X} × {size.Y}");
            screens.SetItemAutoTranslateMode(i + 1, AutoTranslateModeEnum.Disabled);
        }
        screens.ItemSelected += i =>
        {
            int screen = (int)i - 1;
            if (screen == s.Screen) return;
            s.Screen = screen;
            s.Choose(nameof(WindowSettings.Screen));
            s.NotifyChanged();
        };
        var row = SettingsForm.Row("!engine.window.screen", screens);
        void Refresh() => screens.Select(Math.Clamp(s.Screen + 1, 0, count));
        Refresh();
        s.Changed += Refresh;
        row.TreeExiting += () => s.Changed -= Refresh;
        return row;
    }

    static Control Hint(Control row, string key)
    {
        if (Locale.Current?.TryFetch(key, out _) == true) row.TooltipText = key;
        return row;
    }

    // ── the graphics topics ──

    /// <summary>
    /// A graphics topic (<see cref="GraphicsTopics"/>, the overall quality first): its steps, and Custom after them while the
    /// settings hold none.
    /// </summary>
    static Control TopicRow(GraphicsTopic topic)
    {
        var render = RenderSettings.Current;
        var steps = new OptionButton { Name = topic.ControlName };
        bool showing = false;
        void Refresh()
        {
            showing = true;
            steps.Clear();
            int held = topic.StepOf(render);
            foreach (var e in topic.Entries(custom: held < 0)) steps.AddItem(e);
            steps.Select(held < 0 ? topic.Steps.Count : held);
            showing = false;
        }
        steps.ItemSelected += i =>
        {
            if (!showing) topic.Choose(render, (int)i);
        };
        var row = Hint(SettingsForm.Row(topic.TitleKey, steps), topic.TitleKey + ".tip");
        // the list takes the mouse, and Godot asks no parent of such a control for a tip
        steps.TooltipText = row.TooltipText;
        Refresh();
        render.Changed += Refresh;
        row.TreeExiting += () => render.Changed -= Refresh;
        return row;
    }

    // ── the mods' settings ──

    static Control ModSettingRow(ModSettings settings, SettingDescriptor d)
    {
        // the label: the mod's own text key !<mod id>.<name> where a table has it, else the description or the name
        var key = "!" + d.Name;
        bool keyed = Locale.Current?.TryFetch(key, out _) == true;
        var label = keyed ? key : d.Description.Length > 0 ? d.Description : d.Name;
        bool startup = d.Scope == SettingScope.Startup;
        void Store(object value)
        {
            // a startup setting waits in the profile for the next load of the mods
            if (!startup) settings.Set(d.Name, value);
            GameMods.Profile.SetSettingValue(d.Name, SettingValue.Format(value));
            if (!GameMods.Profile.TrySave()) GD.PrintErr($"cannot write {GameMods.Profile.Path}");
        }
        // a startup setting shows what the profile holds (the next load's value), which may differ from the running one
        var stored = startup ? GameMods.Profile.SettingValues.Where(v => v.Name == d.Name).Select(v => d.Parse(v.Value)).FirstOrDefault() : null;
        var current = stored ?? settings.NextValue(d.Name);
        Control control;
        switch (d.Default)
        {
            case bool:
                var c = new CheckBox { Text = label, ButtonPressed = (bool)current, AutoTranslateMode = keyed ? AutoTranslateModeEnum.Inherit : AutoTranslateModeEnum.Disabled };
                c.Toggled += v => Store(v);
                return c;
            case int or float or double:
                var spin = new SpinBox
                {
                    AllowGreater = true, AllowLesser = true, Step = d.Default is int ? 1 : 0.01,
                    Value = System.Convert.ToDouble(current, CultureInfo.InvariantCulture),
                };
                spin.ValueChanged += v => Store(d.FromNumber(v));
                control = spin;
                break;
            default:
                var edit = new LineEdit { Text = SettingValue.Format(current) };
                void StoreText(string t)
                {
                    if (d.Parse(t) is { } v && d.Accepts(v)) Store(v);
                }
                edit.TextSubmitted += StoreText;
                edit.FocusExited += () => { if (edit.Text != SettingValue.Format(settings.NextValue(d.Name))) StoreText(edit.Text); };
                control = edit;
                break;
        }
        var row = SettingsForm.Row(label, control);
        if (!keyed) ((Label)row.GetChild(0)).AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        return row;
    }

    // ── defaults ──

    /// <summary>
    /// Puts the shown tab back to its defaults, item by item (on the tab with the box for the advanced graphics settings, those that
    /// are not shown too; the box itself, which changes no picture, stays as it is): the engine's and the mods' sections' settings to theirs, untouched
    /// again (<see cref="SettingInfo.Reset"/>: the file keeps no value for them), the language to the installation's, the
    /// graphics to the default preset (<see cref="GraphicsPresets.Default"/>), the mods' user settings to their declarations'
    /// defaults, out of the profile (a startup setting's default applies from the next load of the mods); then the tabs are
    /// made anew.
    /// </summary>
    void Defaults()
    {
        if (tabs.CurrentTab < 0 || tabs.CurrentTab >= shownTabs.Count) return;
        var tab = shownTabs[tabs.CurrentTab];
        var changed = new HashSet<SettingsSection>();
        var mods = GameMods.Current?.Settings;
        bool profile = false;
        var hidden = tab == EngineOptions.DisplayTab && !advanced ? registry.Sections.SelectMany(s => s.Items).Where(registry.IsAdvanced) : [];
        foreach (var item in registry.SectionsOf(tab, advanced).SelectMany(s => s.Items).Union(hidden))
        {
            if (item == EngineOptions.AdvancedGraphics) continue;
            // the preset sets the topics cut from it; the settings behind the others are put back one by one
            if (item != EngineOptions.Preset && GraphicsTopics.Find(item) is not null) continue;
            if (EngineOptions.SettingOf(item) is var (type, s))
            {
                var section = EngineOptions.CurrentOf(type);
                s.Reset(section);
                changed.Add(section);
            }
            else if (item == EngineOptions.WindowSize)
            {
                var schema = SettingsSchema.Of<WindowSettings>();
                foreach (var name in new[] { nameof(WindowSettings.Width), nameof(WindowSettings.Height) })
                    schema.Find(name)!.Reset(WindowSettings.Current);
                changed.Add(WindowSettings.Current);
            }
            else if (item == EngineOptions.Preset)
            {
                GraphicsPresets.All[GraphicsPresets.Default].Apply(RenderSettings.Current);
                changed.Add(RenderSettings.Current);
            }
            else if (item == EngineOptions.Language)
            {
                if (Locale.Current is { BaseLanguage.Length: > 0 } text && text.Language != text.BaseLanguage)
                    intents.Emit(EngineIds.Language, ("code", text.BaseLanguage));
            }
            else if (mods?.Find(item) is { } d)
            {
                if (d.Scope == SettingScope.User) mods.Set(d.Name, d.Default);
                GameMods.Profile.SetSettingValue(d.Name, null);
                profile = true;
            }
        }
        if (profile) GameMods.Profile.TrySave();
        foreach (var section in changed) section.NotifyChanged();
        BuildTabs();
        ShowTab(tab);
    }
}
