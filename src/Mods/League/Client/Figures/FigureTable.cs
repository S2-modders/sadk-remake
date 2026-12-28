using System.Xml.Linq;

namespace League.Client.Figures;

/// <summary>
/// Which cut of the lobby's items fits a figure's head (<c>assets/league/figures.xml</c>); a figure the document does not name has the
/// root's.
/// </summary>
public sealed class FigureTable
{
    /// <summary>
    /// The document's path in the file system.
    /// </summary>
    public const string File = "league/figures.xml";

    readonly Dictionary<string, string> cuts = new(StringComparer.OrdinalIgnoreCase);
    readonly string standard = "";

    public FigureTable(XDocument? document)
    {
        if (document?.Root is not { } root) return;
        standard = (string?)root.Attribute("cut") ?? "";
        foreach (var f in root.Elements("Figure")) cuts[(string?)f.Attribute("name") ?? ""] = (string?)f.Attribute("cut") ?? standard;
    }

    /// <summary>
    /// The tribe and sex the names of the items end with (<c>Scot_Male</c>).
    /// </summary>
    public string CutOf(string figure) => cuts.GetValueOrDefault(figure, standard);
}
