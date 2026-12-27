using Core.Game.Rendering.Previews;
using Godot;

namespace Core.MapEditor.Objects;

/// <summary>
/// Add's ghost object (docs/remake/map-editor.md §4.3; View, Ghost object, <see cref="EditorOverlays.GhostId"/>): the model of what a
/// click would place (<see cref="ObjectSection.Ghost"/>), at the vertex it would go to (<see cref="ObjectSection.GhostVertex"/>), with
/// the turn and the size it would get, in <see cref="EditorContext.GhostTint"/> where it fits (<see cref="ObjectSection.Fits"/>) and in
/// <see cref="EditorContext.GhostRefusedTint"/> where it does not. Not shown where the chosen entry stands already, off the map, for an
/// entry the map's format does not hold and for one without a model (a texture, a ground resource, a sound, a named point).
/// </summary>
internal sealed class GhostObject(EditorContext c) : IDisposable
{
    // the model made for the chosen entry and player
    ModelPreview? model;
    (ObjectSection? Section, ObjectEntry? Entry, int Player, string? Tribe) made;
    // what the shown answer was asked for
    (ObjectPlace Place, bool Replace, bool AnyLand, int Edits, int Changes) asked;
    bool known, shows;
    int changes;

    /// <summary>
    /// The map changed inside the open stroke: whether the entry fits is asked again.
    /// </summary>
    public void Changed() => changes++;

    /// <summary>
    /// Every frame: the ghost at the point under the cursor, or none (<paramref name="at"/> null).
    /// </summary>
    public void Update(EditorPoint? at)
    {
        if (at is not { } p || c.Objects is not { Section: { } section, Entry: { } entry } || !c.OverlayShown(EditorOverlays.GhostId)
            || ObjectTools.WhyNot(c, section, entry) is not null)
        {
            model?.Hide();
            return;
        }
        int player = section.HasPlayer ? c.Objects.Player : -1;
        var wanted = (section, entry, player, player >= 0 ? c.Edit.TribeOf(player)?.Name : null);
        if (wanted != made)
        {
            model?.Dispose();
            model = section.Ghost(c, entry);
            made = wanted;
            known = false;
        }
        if (model is null) return;
        var place = new ObjectPlace(p.Cell, p.Vertex);
        var ask = (place, c.Objects.Replace, c.Edit.DepositsOnAnyLand, c.SnapshotVersion, changes);
        if (!known || ask != asked)
        {
            asked = ask;
            known = true;
            shows = !(section.At(c, place) is { } there && there.Id == entry.Id && (there.Player is not { } owner || owner == player));
            if (shows) model.Tint = section.Fits(c, entry, place, c.Objects.Replace) ? c.GhostTint : c.GhostRefusedTint;
        }
        // asked every frame: the turn and the size of the next object change with every object put on the map
        if (shows) model.ShowAt(section.GhostVertex(c, entry, place));
        else model.Hide();
    }

    public void Dispose()
    {
        model?.Dispose();
        model = null;
        made = default;
    }
}
