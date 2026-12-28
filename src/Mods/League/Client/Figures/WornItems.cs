using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League.Client.Figures;

/// <summary>
/// The items a hero wears, on the hero: the lobby's meshes of them (<see cref="LeagueItemDef.Mesh"/>) bound to the bones the
/// original's lobby binds them to (<c>AttachItem</c> S 00507ca0 [known]: the head's to <c>Bip01 Head</c>, the hands' to
/// <c>Bip01 R Hand</c> and <c>Bip01 L Hand</c>). A mesh with a cut per tribe and sex is taken in the figure's
/// (<see cref="FigureTable.CutOf"/>).
/// </summary>
sealed partial class WornItems : Node3D
{
    // the bone of each ItemSlot
    static readonly string[] Bones = ["Bip01 Head", "Bip01 Head", "Bip01 R Hand", "Bip01 L Hand"];

    readonly MatchContext c = null!;
    readonly FigureTable table = null!;
    // by team and slot: what is worn and its node
    readonly (string Key, string Figure, MeshInstance3D? Node)[] worn = new (string, string, MeshInstance3D?)[LeagueNames.Teams * 4];

    public WornItems() { }

    public WornItems(MatchContext c)
    {
        this.c = c;
        Name = "LeagueWornItems";
        table = new FigureTable(c.Render.Document(FigureTable.File));
        Array.Fill(worn, ("", "", null));
    }

    /// <summary>
    /// What a team's hero wears now, the key of the item in each slot.
    /// </summary>
    public void Wear(int team, string champ, IReadOnlyList<string> items)
    {
        string figure = Definition<LeagueChampDef>(LeagueNames.ChampKind, champ)?.Figure ?? "";
        for (int slot = 0; slot < 4 && slot < items.Count; slot++)
        {
            ref var w = ref worn[team * 4 + slot];
            if (w.Key == items[slot] && w.Figure == figure) continue;
            w.Node?.QueueFree();
            var node = Definition<LeagueItemDef>(LeagueNames.ItemKind, items[slot]) is { Mesh.Length: > 0 } item ? Make(item.Mesh, table.CutOf(figure)) : null;
            if (node is not null) AddChild(node);
            w = (items[slot], figure, node);
        }
    }

    /// <summary>
    /// The items at their bones of this frame.
    /// </summary>
    [HotPath]
    public void Place(ScreenState state)
    {
        for (int i = 0; i < worn.Length; i++)
            if (worn[i].Node is { Visible: true } node) node.Visible = false;
        if (c.Renderer.Services.Get<ICharacterPlaces>() is not { } places) return;
        foreach (var unit in state.Units)
        {
            if (!unit.Hero || unit.Team is not (>= 0 and < LeagueNames.Teams)) continue;
            for (int slot = 0; slot < 4; slot++)
            {
                if (worn[unit.Team * 4 + slot].Node is not { } node || places.BoneIndex(unit.Id.Value, Bones[slot]) is not (>= 0 and var bone)
                    || !places.TryAttachment(unit.Id.Value, bone, out var at)) continue;
                // the attachment's place carries no scale: an item is as large as its wearer
                float scale = places.ScaleOf(unit.Id.Value);
                node.Transform = at.ScaledLocal(new Vector3(scale, scale, scale));
                node.Visible = true;
            }
        }
    }

    /// <summary>
    /// How far a team's hero's hat stands above his head, in the world's units: the bar and the name go over it.
    /// </summary>
    public float HatOf(int team) =>
        team is >= 0 and < LeagueNames.Teams && worn[team * 4].Node is { Visible: true } hat ? hat.GetAabb().Size.Z * hat.Scale.X * HatAboveHead : 0f;

    // the share of a hat's height that is above the head's top; its mesh hangs from the head bone along its own z
    const float HatAboveHead = 0.55f;

    T? Definition<T>(string kind, string key) where T : class =>
        key.Length > 0 && c.Registry is { } r && r.TryGet(kind, key, out var e) ? e?.Definition as T : null;

    // the item's mesh in the cut, else the one mesh it has for all
    MeshInstance3D? Make(string mesh, string cut)
    {
        if (ModelNodes.Make(c.Render, $"lobby/avatars/{mesh}_{cut}.KEX", $"lobby/avatars/{mesh}.KEX") is not { } node) return null;
        (node.Name, node.Visible) = (mesh, false);
        return node;
    }
}
