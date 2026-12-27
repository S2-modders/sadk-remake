namespace Sadk.Presentation.Rendering;

/// <summary>
/// One named step of a <see cref="GraphicsTopic"/>: the values it gives the renderer's settings (property name and value).
/// </summary>
/// <param name="TitleKey">the text key of its word in the list</param>
/// <param name="Values">the settings it sets, by property name</param>
public record GraphicsStep(string TitleKey, IReadOnlyList<(string Setting, object Value)> Values)
{
    /// <summary>
    /// Gives <paramref name="s"/> the step's values (the caller announces the change, <see cref="Sadk.Engine.Settings.SettingsSection.NotifyChanged"/>).
    /// </summary>
    public void Apply(RenderSettings s)
    {
        var schema = Sadk.Engine.Settings.SettingsSchema.Of<RenderSettings>();
        foreach (var (name, value) in Values) schema.Find(name)!.Set(s, value);
    }

    /// <summary>
    /// Whether <paramref name="s"/> has every value of the step.
    /// </summary>
    public bool Holds(RenderSettings s)
    {
        var schema = Sadk.Engine.Settings.SettingsSchema.Of<RenderSettings>();
        return Values.All(v => Equals(schema.Find(v.Setting)!.Get(s), v.Value));
    }
}

/// <summary>
/// One topic of the options' graphics (shadows, details, reflections, ...): a list of named steps, each of which sets several of the
/// renderer's settings at once.
/// </summary>
/// <param name="Item">its item in the options registry (<c>graphics.shadows</c>)</param>
/// <param name="ControlName">the name of its combo box in the layout</param>
/// <param name="TitleKey">the text key of its label; its tip is <c>&lt;key&gt;.tip</c></param>
/// <param name="Steps">its steps in the list's order</param>
public sealed record GraphicsTopic(string Item, string ControlName, string TitleKey, IReadOnlyList<GraphicsStep> Steps)
{
    /// <summary>
    /// The step the settings hold, or −1 for values of no step.
    /// </summary>
    public int StepOf(RenderSettings s)
    {
        for (int i = 0; i < Steps.Count; i++)
            if (Steps[i].Holds(s)) return i;
        return -1;
    }

    /// <summary>
    /// The list's entries: the steps' words, and <c>Custom</c> (<see cref="GraphicsPresets.CustomKey"/>) after them when
    /// <paramref name="custom"/>, for settings that hold no step.
    /// </summary>
    public IReadOnlyList<string> Entries(bool custom) =>
        Steps.Select(p => p.TitleKey).Concat(custom ? [GraphicsPresets.CustomKey] : Array.Empty<string>()).ToList();

    /// <summary>
    /// Gives the settings the values of entry <paramref name="index"/> and announces the change; nothing for an entry that is no
    /// step (<c>Custom</c>) or the step they hold. Who lights the world counts as chosen from then on, as it is shown beside the
    /// topics: lists put together to one of the two lowest presets' values are not taken for settings of 0.4.0
    /// (<see cref="GraphicsPresets.Renew"/>).
    /// </summary>
    public void Choose(RenderSettings s, int index)
    {
        if (index < 0 || index >= Steps.Count || index == StepOf(s)) return;
        Steps[index].Apply(s);
        s.Choose(nameof(RenderSettings.LightModel));
        s.NotifyChanged();
    }
}

/// <summary>
/// The topics of the options' graphics (renderer.md §19): what a player chooses by a word instead of a number. The first is the
/// overall quality, the presets (<see cref="GraphicsPresets"/>); the shadows, the details and the reflections are the same presets'
/// values cut by topic, under the same words, so that a preset shows its own word in each of them (a preset without shadows or a
/// mirror shows <c>Off</c>); the anti-aliasing has steps of its own.
/// <para>
/// A topic stores nothing: it shows the step the settings hold, or <c>Custom</c>, and choosing one sets its values. With the
/// advanced settings (<see cref="Settings.EngineOptions.AdvancedGraphics"/>) the single settings behind the topics show in their
/// place, so that no setting shows twice; the overall quality stays.
/// </para>
/// </summary>
public static class GraphicsTopics
{
    /// <summary>
    /// The text key of the word for a topic switched off.
    /// </summary>
    public const string OffKey = "!engine.graphics.step.off";

    /// <summary>
    /// The overall quality: the five presets.
    /// </summary>
    public static GraphicsTopic Preset { get; } = new("graphics.preset", "gfxPreset", "!engine.options.preset", GraphicsPresets.All);

    /// <summary>
    /// The shadows: off, then the presets' that have some.
    /// </summary>
    public static GraphicsTopic Shadows { get; } = OfPresets("shadows", nameof(RenderSettings.Shadows), false,
        nameof(RenderSettings.ShadowQuality), nameof(RenderSettings.ShadowMapSize), nameof(RenderSettings.ShadowSplits), nameof(RenderSettings.ShadowFilter));

    /// <summary>
    /// How fine the ground, the buildings and the textures are.
    /// </summary>
    public static GraphicsTopic Details { get; } = OfPresets("details", nameof(RenderSettings.GroundDetail), null,
        nameof(RenderSettings.TerrainDetail), nameof(RenderSettings.BuildingLod), nameof(RenderSettings.ObjectDetails), nameof(RenderSettings.Detail),
        nameof(RenderSettings.TextureQuality), nameof(RenderSettings.Anisotropy), nameof(RenderSettings.PixelLight));

    /// <summary>
    /// The mirror in the water: off, then the presets' that have one.
    /// </summary>
    public static GraphicsTopic Reflections { get; } = OfPresets("reflections", nameof(RenderSettings.Reflections), ReflectionMode.Off,
        nameof(RenderSettings.MirrorQuality), nameof(RenderSettings.ReflectionDetail), nameof(RenderSettings.ReflectionShadows));

    /// <summary>
    /// The anti-aliasing, one list for its three settings: none, the cheap pass over the picture (every preset's but the lowest),
    /// the sharper one, and four samples a pixel, which smooth the cut edges of the foliage too and cost most.
    /// </summary>
    public static GraphicsTopic AntiAliasing { get; } = Topic("antiAliasing", new[]
    {
        Smoothing(OffKey, MsaaLevel.Off, ScreenSpaceAA.Off), Smoothing("!engine.graphics.step.fxaa", MsaaLevel.Off, ScreenSpaceAA.Fxaa),
        Smoothing("!engine.graphics.step.smaa", MsaaLevel.Off, ScreenSpaceAA.Smaa), Smoothing("!engine.graphics.step.msaa", MsaaLevel.X4, ScreenSpaceAA.Off),
    });

    /// <summary>
    /// Every topic, the overall quality first.
    /// </summary>
    public static IReadOnlyList<GraphicsTopic> All { get; } = [Preset, Shadows, AntiAliasing, Details, Reflections];

    /// <summary>
    /// The topic of an item of the options registry, or null for another item.
    /// </summary>
    public static GraphicsTopic? Find(string item) => All.FirstOrDefault(t => t.Item == item);

    static GraphicsTopic Topic(string name, IReadOnlyList<GraphicsStep> steps) =>
        new("graphics." + name, "topic" + char.ToUpperInvariant(name[0]) + name[1..], $"!engine.graphics.topic.{name}", steps);

    static GraphicsStep Smoothing(string key, MsaaLevel msaa, ScreenSpaceAA screen) =>
        new(key, [(nameof(RenderSettings.Msaa), msaa), (nameof(RenderSettings.ScreenSpaceAA), screen), (nameof(RenderSettings.Taa), false)]);

    // the presets' values of a topic's settings, a step per preset under its word; the presets in which the first setting has the
    // value "off" are one step (they name none of the others, which mean nothing then)
    static GraphicsTopic OfPresets(string name, string first, object? off, params string[] rest)
    {
        var steps = new List<GraphicsStep>();
        foreach (var p in GraphicsPresets.All)
        {
            var values = p.Values.Where(v => v.Setting == first).Concat(p.Values.Where(v => rest.Contains(v.Setting))).ToList();
            if (off is null || !Equals(values[0].Value, off)) steps.Add(new GraphicsStep(p.TitleKey, values));
            else if (steps.Count == 0) steps.Add(new GraphicsStep(OffKey, values));
        }
        return Topic(name, steps);
    }
}
