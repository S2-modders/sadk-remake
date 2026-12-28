using System.Globalization;
using System.Xml.Linq;

namespace League.Client.Fx;

/// <summary>
/// What is heard and seen at one of the lane's moments.
/// </summary>
/// <param name="Sounds">the sound records played together, by key or name</param>
/// <param name="Interface">they are the interface's: heard the same wherever the camera is</param>
/// <param name="Effect">the particle effect at its place; empty for none</param>
/// <param name="Seconds">how long an effect that does not end by itself stays, going with its unit; 0 for one that does</param>
/// <param name="Every">the ticks after which it may sound again, and be seen again on the same unit; the own hero's sounds do not
/// wait</param>
public sealed record FxLook(string[] Sounds, bool Interface, string Effect, float Seconds, int Every);

/// <summary>
/// The lane's sounds and effects by their moments (<c>assets/league/fx.xml</c>, which names every moment there is).
/// </summary>
public sealed class FxTable
{
    /// <summary>
    /// The document's path in the file system.
    /// </summary>
    public const string File = "league/fx.xml";

    readonly Dictionary<string, FxLook> looks = new(StringComparer.Ordinal);

    public FxTable(XDocument? document)
    {
        if (document?.Root is not { } root) return;
        Crowd = Number(root, "crowd", 0);
        CrowdTicks = Number(root, "crowdTicks", 1);
        foreach (var e in root.Elements("On"))
            looks[Text(e, "moment")] = new(Text(e, "sound").Split(' ', StringSplitOptions.RemoveEmptyEntries), Text(e, "interface") == "true",
                Text(e, "effect"), float.TryParse(Text(e, "seconds"), CultureInfo.InvariantCulture, out float s) ? s : 0f, Number(e, "every", 0));
    }

    /// <summary>
    /// The most sounds of others than the own hero within <see cref="CrowdTicks"/> ticks; 0 for no limit.
    /// </summary>
    public int Crowd { get; }

    /// <inheritdoc cref="Crowd"/>
    public int CrowdTicks { get; } = 1;

    /// <summary>
    /// What a moment sounds and looks like; null for one the document says nothing of.
    /// </summary>
    public FxLook? Of(string moment) => looks.GetValueOrDefault(moment);

    /// <summary>
    /// The moments the document names.
    /// </summary>
    public IReadOnlyDictionary<string, FxLook> Looks => looks;

    static string Text(XElement e, string name) => (string?)e.Attribute(name) ?? "";

    static int Number(XElement e, string name, int otherwise) => int.TryParse(Text(e, name), CultureInfo.InvariantCulture, out int v) ? v : otherwise;
}

/// <summary>
/// Keeps two fighting waves from being a wall of noise: a moment that was heard is quiet for its <see cref="FxLook.Every"/> ticks,
/// and of all moments together only so many are heard within a while (<see cref="FxTable.Crowd"/>). What the own hero does or suffers
/// always passes, once a tick.
/// </summary>
public sealed class FxGate(int crowd, int crowdTicks)
{
    readonly Dictionary<string, int> last = new(StringComparer.Ordinal);
    // the ticks of the last sounds that passed
    readonly Queue<int> passed = new();

    /// <summary>
    /// Whether the moment is heard now.
    /// </summary>
    public bool Passes(string moment, int every, int tick, bool own)
    {
        // the own hero's moments have a time of their own: one of the crowd's a tick before does not swallow it
        string key = own ? moment + "/own" : moment;
        if (last.TryGetValue(key, out int before) && tick - before < (own ? 1 : Math.Max(1, every))) return false;
        if (!own && crowd > 0)
        {
            while (passed.Count > 0 && tick - passed.Peek() >= crowdTicks) passed.Dequeue();
            if (passed.Count >= crowd) return false;
            passed.Enqueue(tick);
        }
        last[key] = tick;
        return true;
    }
}
