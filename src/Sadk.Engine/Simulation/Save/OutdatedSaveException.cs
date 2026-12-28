using Sadk.Engine.Mods;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A save made with a version of a mod whose saves the present version does not read any more, by the mod's own word
/// (<see cref="ModManifest.SaveCompatibleFrom"/>, <c>&lt;SaveCompatible from="0.7.0"/&gt;</c>): the match does not start, instead of going on
/// with half of the mod's state (docs/remake/mods.md §10).
/// </summary>
/// <param name="mods">the mods: id, the save's version, the present one</param>
public sealed class OutdatedSaveException(IReadOnlyList<(string Id, string Saved, string Now)> mods) : FormatException(
    "the save is of an older version of a mod, which the present one does not read any more: " + string.Join(", ", mods.Select(m => $"{m.Id} {m.Saved} (now {m.Now})")))
{
    /// <summary>
    /// The mods whose saved state is too old: id, the save's version, the present one.
    /// </summary>
    public IReadOnlyList<(string Id, string Saved, string Now)> Mods { get; } = mods;

    /// <summary>
    /// Refuses a save that a mod of the catalog's set does not read.
    /// </summary>
    internal static void Check(SimulationCatalog catalog, SaveGame save)
    {
        if (catalog.SavesFrom.Count == 0 || save.Identity?.Mods is not { } saved) return;
        var outdated = Of(saved, catalog.MatchSet, catalog.SavesFrom);
        if (outdated.Count > 0) throw new OutdatedSaveException(outdated);
    }

    /// <summary>
    /// The mods of a save that are older than the first version whose saves the present ones read (<see cref="SimulationCatalog.SavesFrom"/>).
    /// </summary>
    public static IReadOnlyList<(string Id, string Saved, string Now)> Of(IReadOnlyList<(string Id, string Version)> saved, IReadOnlyList<(string Id, string Version)> now,
        IReadOnlyDictionary<string, SemVer> savesFrom) =>
        (from m in saved
         join present in now on m.Id equals present.Id
         where savesFrom.TryGetValue(m.Id, out var first) && SemVer.TryParse(m.Version, out var was) && was.CompareTo(first) < 0
         select (m.Id, m.Version, present.Version)).ToList();
}
