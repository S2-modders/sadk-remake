using System.Xml.Linq;
using Core.Game.Navy;
using Core.Game.Settlers.Kernels;
using Core.Game.Village.Kernels;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// What of <c>visuals/buffs.xml</c> (<see cref="BuffLooks"/>) only a match can check: which buffs there are, since its settings may
/// switch them, and which bones a figure has.
/// </summary>
public static class BuffLookChecks
{
    /// <summary>
    /// One report for each <c>&lt;Look&gt;</c> for a buff nobody declares: a wrong name, or a buff of a mod that is not loaded.
    /// </summary>
    /// <param name="document">the document</param>
    /// <param name="named">the match's named pieces, the settlers', the ships' and the buildings' buffs among them</param>
    public static IEnumerable<string> Undeclared(XDocument? document, NamedImplementations named)
    {
        foreach (var e in document?.Root?.Elements("Look") ?? [])
            if (LookReader.Text(e.Attribute("buff")) is { } buff && !named.Contains(SettlerBuffNames.Registry, buff)
                && !named.Contains(ShipBuffNames.Registry, buff) && !named.Contains(BuildingBuffNames.Registry, buff))
                yield return DocumentSource.Describe(BuffLooks.Path, e, $"<Look buff=\"{buff}\">: no mod declares this buff: the look is never seen");
    }

    /// <summary>
    /// The report of a figure without the bone of a look, whose skeleton file is <paramref name="skeleton"/>.
    /// </summary>
    public static string LacksBone(XDocument? document, BuffLook look, string? skeleton)
    {
        ArgumentNullException.ThrowIfNull(look);
        var e = look.Buff.Length > 0 ? document?.Root?.Elements("Look").LastOrDefault(l => LookReader.Text(l.Attribute("buff")) == look.Buff)
            : document?.Root?.Elements("Default").LastOrDefault();
        string entry = look.Buff.Length > 0 ? $"<Look buff=\"{look.Buff}\">" : "<Default>";
        return DocumentSource.Describe(BuffLooks.Path, (XObject?)e?.Attribute("bone") ?? e,
            $"{entry}: the skeleton {skeleton} has no bone \"{look.Bone}\": the effect stands at the figure's place");
    }
}
