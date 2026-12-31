using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.FreeGame;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// Lobby multiplayer map picker built from <c>lobby/ui/layout/lobbySelectMapDialog.xml</c>
/// (<c>LobbyMenu::SelectMapDialog</c> S 00459cd0; <c>docs/sim/match-setup-room.md</c> §2.2, §3.4):
/// lists all multiplayer (<c>MP_</c>) maps in colour <c>(0.8, 1.0, 0.8)</c>, confirms on OK or double click. The remake also lists
/// the player's own maps and those of mods that have two or more start positions, whatever they are called, and says behind a map's
/// title which mods it brings or needs (<see cref="Sadk.Engine.Mods.MapOutlook"/>), in red when one is missing; it lists them all
/// by player count, then title, each with its player count before the title (<see cref="FreeGameMap.ListTitle"/>).
/// </summary>
public sealed partial class LobbySelectMapDialog : LobbyModal
{
    public const string LayoutFile = "lobby/ui/layout/lobbySelectMapDialog.xml";

    static readonly Color RowColour = new(0.8f, 1.0f, 0.8f, 1f);

    readonly List<FreeGameMap> mpMaps = new();
    readonly Func<string, Sadk.Engine.Mods.MapOutlook?>? look;
    UiList? mapList;

    public LobbySelectMapDialog() { }

    public LobbySelectMapDialog(UiBuilder ui, XDocument? layout, IReadOnlyList<FreeGameMap> maps, int? bodySize = null, Func<string, Sadk.Engine.Mods.MapOutlook?>? look = null)
    {
        this.look = look;
        mpMaps.AddRange(maps.Where(Offered));
        if (mpMaps.Count == 0) mpMaps.AddRange(maps);
        // one list by player count, then title (the remake's own, issue #13): the player's and the mods' maps among the shipped ones
        var sorted = mpMaps.OrderBy(m => m.Players).ThenBy(m => m.Title, StringComparer.Ordinal).ThenBy(m => m.Name, StringComparer.Ordinal).ToList();
        mpMaps.Clear();
        mpMaps.AddRange(sorted);

        if (Build("LobbySelectMapDialog", ui, layout, bodySize) is not { } dialog) return;

        mapList = dialog.FindChild("MapList", true, false) as UiList;
        if (mapList is not null)
        {
            mapList.RowSelected += _ => DialogParts.SetEnabled(OkayButton, true);
            mapList.RowActivated += idx => { mapList.Select(idx); Confirm(); };
        }

        Fill();
    }

    public event Action<FreeGameMap>? MapChosen;

    /// <summary>
    /// A room offers the map: a multiplayer map by its name, or a map that is not the installation's for two players or more.
    /// </summary>
    public static bool Offered(FreeGameMap map) =>
        map.Name.Contains("MP_", StringComparison.OrdinalIgnoreCase) || map.Added && map.Players >= 2;

    void Fill()
    {
        if (mapList is null) return;
        mapList.Clear();
        foreach (var m in mpMaps) SelectMapDialog.AddRow(mapList, m, look?.Invoke(m.Path), RowColour);
        DialogParts.SetEnabled(OkayButton, false);
    }

    public void Open() => Raise();

    public override void Confirm()
    {
        if (!Visible || mapList is null) return;
        int idx = mapList.Selected;
        if (idx < 0 || idx >= mpMaps.Count) return;
        Visible = false;
        MapChosen?.Invoke(mpMaps[idx]);
    }
}
