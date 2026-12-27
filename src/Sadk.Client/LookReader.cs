using System.Globalization;
using System.Xml.Linq;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;

namespace Core.Game.Rendering;

/// <summary>
/// What a look document (<c>visuals/*.xml</c>) may name, as the loaded mod set has it. Each answers whether there is something of
/// that name; without an answer of its own (<see cref="Any"/>) every name passes, for a document read without a mod set.
/// </summary>
public sealed class LookNames
{
    /// <summary>
    /// Takes every name.
    /// </summary>
    public static LookNames Any { get; } = new();

    /// <summary>
    /// A particle effect, by its file's name in the folder of <c>visuals/particles.xml</c>
    /// (<see cref="Particles.ParticleEffects.FilesIn"/>).
    /// </summary>
    public Func<string, bool> Effect { get; init; } = static _ => true;

    /// <summary>
    /// A sound, by its record's <c>sn_setName</c> name.
    /// </summary>
    public Func<string, bool> Sound { get; init; } = static _ => true;

    /// <summary>
    /// A good, by its <c>gp_setName</c> name.
    /// </summary>
    public Func<string, bool> Good { get; init; } = static _ => true;

    /// <summary>
    /// A model file, by an original reference or a path in the file system (<see cref="RenderContext.Find"/>).
    /// </summary>
    public Func<string, bool> Model { get; init; } = static _ => true;

    /// <summary>
    /// A texture file, named as a model is.
    /// </summary>
    public Func<string, bool> Texture { get; init; } = static _ => true;

    /// <summary>
    /// The names of a render context's mod set. What the set has none of at all (a tool without the content) is not checked.
    /// </summary>
    public static LookNames Of(RenderContext rc) => rc.Shared(() =>
    {
        var effects = Particles.ParticleEffects.FilesIn(rc.Vfs,
            Particles.ParticleLooks.Parse(rc.Document(Particles.ParticleEffects.DocumentPath)).EffectFolder);
        return new LookNames
        {
            Effect = Among(effects.Keys, StringComparer.OrdinalIgnoreCase),
            Sound = Among(Defined(rc, BaseKinds.Sound, static d => (d as SoundDef)?.Name), StringComparer.Ordinal),
            Good = Among(Defined(rc, BaseKinds.Good, static d => (d as GoodDef)?.Name), StringComparer.Ordinal),
            Model = name => rc.Find(name, AssetKinds.Model) is not null,
            Texture = name => rc.Find(name, AssetKinds.Texture) is not null,
        };
    });

    static Func<string, bool> Among(IEnumerable<string> names, StringComparer comparer)
    {
        var set = names.ToHashSet(comparer);
        return set.Count == 0 ? static _ => true : set.Contains;
    }

    static IEnumerable<string> Defined(RenderContext rc, string kind, Func<object?, string?> name) =>
        rc.Registry.TryGetKind(kind, out _) ? rc.Registry.EntriesById(kind).Select(e => name(e.Definition)).OfType<string>() : [];
}

/// <summary>
/// Reads the entries of a look document and says what is wrong with them: a name nobody declares and a value that is none are
/// reported with the mod, the file and the line that wrote them (<see cref="DocumentSource"/>) and left out, so a look never holds
/// a name that leads nowhere.
/// </summary>
/// <param name="document">the document's logical path</param>
/// <param name="problems">the looks' list, which a report is added to</param>
/// <param name="names">what the document may name</param>
public sealed class LookReader(string document, List<string> problems, LookNames? names = null)
{
    readonly LookNames names = names ?? LookNames.Any;

    /// <summary>
    /// Something is wrong at an element or an attribute.
    /// </summary>
    public void Report(XObject at, string what) => problems.Add(DocumentSource.Describe(document, at, what));

    /// <summary>
    /// The particle effect an attribute names; null for none and for one that is not there.
    /// </summary>
    /// <param name="a">the attribute, or null when the entry has none</param>
    /// <param name="entry">what the entry is called in a report</param>
    public string? Effect(XAttribute? a, string entry) => Named(a, entry, names.Effect, "particle effect");

    /// <summary>
    /// The sound an attribute names; as <see cref="Effect"/>.
    /// </summary>
    public string? Sound(XAttribute? a, string entry) => Named(a, entry, names.Sound, "sound");

    /// <summary>
    /// The model an attribute names; as <see cref="Effect"/>.
    /// </summary>
    public string? Model(XAttribute? a, string entry) => Named(a, entry, names.Model, "model");

    /// <summary>
    /// The texture an attribute names; as <see cref="Effect"/>.
    /// </summary>
    public string? Texture(XAttribute? a, string entry) => Named(a, entry, names.Texture, "texture");

    /// <summary>
    /// The good an attribute names; as <see cref="Effect"/>.
    /// </summary>
    public string? Good(XAttribute? a, string entry) => Named(a, entry, names.Good, "good");

    /// <summary>
    /// A number, <paramref name="otherwise"/> without one.
    /// </summary>
    public float Number(XAttribute? a, string entry, float otherwise)
    {
        if (Text(a) is not { } text) return otherwise;
        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v)) return v;
        Report(a!, $"{entry}: the {a!.Name} '{text}' is no number");
        return otherwise;
    }

    /// <summary>
    /// A whole number, null without one.
    /// </summary>
    public int? Whole(XAttribute? a, string entry)
    {
        if (Text(a) is not { } text) return null;
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) return v;
        Report(a!, $"{entry}: the {a!.Name} '{text}' is no whole number");
        return null;
    }

    /// <summary>
    /// <c>true</c> or <c>false</c> (also <c>1</c> and <c>0</c>), false without one.
    /// </summary>
    public bool Flag(XAttribute? a, string entry)
    {
        switch (Text(a)?.ToLowerInvariant())
        {
            case null or "false" or "0": return false;
            case "true" or "1": return true;
        }
        Report(a!, $"{entry}: the {a!.Name} '{a.Value}' is neither true nor false");
        return false;
    }

    /// <summary>
    /// An attribute's text without the space around it; null for none and an empty one.
    /// </summary>
    public static string? Text(XAttribute? a) => a?.Value.Trim() is { Length: > 0 } v ? v : null;

    string? Named(XAttribute? a, string entry, Func<string, bool> declared, string what)
    {
        if (Text(a) is not { } name || declared(name)) return Text(a);
        Report(a!, $"{entry}: the {a!.Name} \"{name}\" is no {what} of this mod set: left out");
        return null;
    }
}
