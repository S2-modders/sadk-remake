using System.Globalization;
using System.Xml.Linq;
using Godot;

namespace League.Client;

/// <summary>
/// How a ring moves: from the middle to its reach, from its reach to the middle, whole from the start.
/// </summary>
public enum RingMove { Spread, Gather, Stay }

/// <summary>
/// What one ability shows, as <c>assets/league/marks.xml</c> names and explains it; null: by the ability's own numbers. The effect
/// is the name of one of the game's particle effects, empty for none.
/// </summary>
public sealed record MarkLook(bool? AtCell, RingMove? Ring, float? Radius, float? Seconds, Color? Colour, float Fill, float Beam, Color BeamColour,
    string Effect, bool Streak, Color? Units, Color? Rise);

/// <summary>
/// The abilities' marks (<c>assets/league/marks.xml</c>, which says what each attribute means).
/// </summary>
public sealed class MarkTable
{
    /// <summary>
    /// The document's path in the file system.
    /// </summary>
    public const string File = "league/marks.xml";

    readonly Dictionary<string, MarkLook> marks = new(StringComparer.Ordinal);
    readonly MarkLook standard;

    public MarkTable(XDocument? document)
    {
        var root = document?.Root ?? new XElement("Marks");
        Seconds = Number(root, "seconds") ?? 0.5f;
        standard = Read(root, root) with { Seconds = null };
        foreach (var e in root.Elements("Mark")) marks[Text(e, "ability")] = Read(e, root);
    }

    /// <summary>
    /// How long the mark of an ability around the hero shows, in seconds.
    /// </summary>
    public float Seconds { get; }

    /// <summary>
    /// The look of an ability's mark.
    /// </summary>
    public MarkLook Of(string ability) => marks.GetValueOrDefault(ability, standard);

    static MarkLook Read(XElement e, XElement root) => new(
        Text(e, "at") is { Length: > 0 } at ? at == "cell" : null, Enum.TryParse<RingMove>(Text(e, "ring"), true, out var ring) ? ring : null,
        Number(e, "radius"), Number(e, "seconds"), Colour(e, "colour"), Number(e, "fill") ?? 0f, Number(e, "beam") ?? Number(root, "beam") ?? 0f,
        Colour(e, "beamColour") ?? Colour(root, "beamColour") ?? Colors.White, Text(e, "effect"), Text(e, "streak") == "true", Colour(e, "units"),
        Colour(e, "rise"));

    static string Text(XElement e, string name) => (string?)e.Attribute(name) ?? "";

    static float? Number(XElement e, string name) => float.TryParse(Text(e, name), CultureInfo.InvariantCulture, out float v) ? v : null;

    // "r g b"
    static Color? Colour(XElement e, string name)
    {
        string[] parts = Text(e, name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var c = new float[3];
        for (int i = 0; i < 3; i++)
            if (parts.Length != 3 || !float.TryParse(parts[i], CultureInfo.InvariantCulture, out c[i])) return null;
        return new Color(c[0], c[1], c[2]);
    }
}
