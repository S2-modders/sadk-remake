using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// Where the characters are drawn, for what the other layers and the scene's effects put on them (docs/remake/renderer.md
/// §2.2, §9, §14): the goods they carry, the movies on a healed soldier or a sinking ship, a strike's effect. core.game's
/// <see cref="CharacterLayer"/> serves it; a layer resolves it from <see cref="WorldRenderer.Services"/> when it is shown, the
/// interface (the picks, the selection ring, the ship box's picture) when it reads.
/// </summary>
[ModApi]
public interface ICharacterPlaces
{
    /// <summary>
    /// The index of a bone of a character's skeleton by name, or -1 (no such character, no visual, no such bone).
    /// </summary>
    int BoneIndex(long id, string bone);

    /// <summary>
    /// The bone a character carries its goods on (the index of its visual's link, -1 when the skeleton has no such bone), or
    /// null when there is no such character, no visual or no link.
    /// </summary>
    int? LinkBone(long id);

    /// <summary>
    /// Where an attachment on a character's bone is drawn this frame (-1: the character's own transform); false when the
    /// character is not drawn, so its attachment is not drawn either.
    /// </summary>
    bool TryAttachment(long id, int bone, out Transform3D world);

    /// <summary>
    /// Whether a character is drawn this frame.
    /// </summary>
    bool IsDrawn(long id);

    /// <summary>
    /// Whether a character stands on a cell the viewing player has explored (<see cref="CharacterRecord.Explored"/>); true
    /// for a character the layer does not know.
    /// </summary>
    bool IsExplored(long id);

    /// <summary>
    /// A character's position as last sampled, or null when there is no such character.
    /// </summary>
    Vector3? Position(long id);

    /// <summary>
    /// Where a character stands in this frame's picture, or would stand if it were in it: one outside the view or on a cell not
    /// explored is taken between its last two samples as the drawn ones are, where <see cref="Position"/> is the last sample itself, up to a
    /// step ahead of the picture (what a camera keeps in view, an arrow at the picture's edge points to). False when there is no such
    /// character.
    /// </summary>
    [ModApi(Since = "0.5")]
    bool TryPlace(long id, out Vector3 place)
    {
        var at = Position(id);
        place = at ?? default;
        return at is not null;
    }

    /// <summary>
    /// Where the top of a character's posed box is (what an overlay over a soldier stands on); false when there is no such
    /// character or it has no visual.
    /// </summary>
    bool TryTop(long id, out Vector3 top);

    /// <summary>
    /// Where a character's link bone is (what it carries its goods on and a soldier's projectile leaves from), in world space:
    /// as drawn this frame, or on its latest sample while it is not drawn; its own transform when its skeleton has no such bone.
    /// False when there is no such character or it has no visual.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    bool TryLinkPoint(long id, out Transform3D world) => TryAttachment(id, LinkBone(id) ?? -1, out world);

    /// <summary>
    /// A character's box in world space around the bones of the pose it shows (<c>CharacterAnimation +0x18</c>,
    /// <c>UpdateWorldBounds</c> S 006c6340), what a projectile aims at; null when there is no such character or it has no visual.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    Aabb? WorldBounds(long id) => null;

    /// <summary>
    /// The place over a character's head: its drawn place and the height of its model at rest with the model's scale, counted once a
    /// model, so it may be asked for every figure of a crowd every frame (a name, a bar). It stays level while the clip bends the figure,
    /// where <see cref="TryTop"/> poses every bone for the box of the moment. False when the character is not drawn in this frame, or by
    /// a layer that does not say.
    /// </summary>
    [ModApi(Since = "0.5")]
    bool TryHead(long id, out Vector3 head)
    {
        head = default;
        return false;
    }

    /// <summary>
    /// How much larger than its model the character is drawn: what a thing on one of its bones is scaled by
    /// (<see cref="TryAttachment"/> gives the bone's place and turn without it). 1 for an unknown one.
    /// </summary>
    [ModApi(Since = "0.5")]
    float ScaleOf(long id) => 1f;

    /// <summary>
    /// A character's render record (its visual, transform, drawn state), or null when there is no such character: what the
    /// interface's picks test (a ship's hull, a settler's sphere).
    /// </summary>
    CharacterRecord? Get(long id);

    /// <summary>
    /// The characters' render records, settlers, animals and ships.
    /// </summary>
    IEnumerable<CharacterRecord> Records { get; }
}

/// <summary>
/// What a mod does with a figure that is drawn (<see cref="WorldRenderer.Services"/>, beside <see cref="ICharacterPlaces"/>): another place
/// or turn than the settlers' feed gives it, a clip of its own at its own speed, a flash. Nothing of it reaches the simulation. The feed
/// draws a figure anew with every tick record that moves it, so a mod that places figures does it after the feed, in a record consumer of
/// its own:
/// <code><![CDATA[
/// c.Events.OnRecord("mymod.poses", r =>
/// {
///     if (r.MoreFollow || c.Renderer.Services.Get<ICharacterStage>() is not { } stage) return;
///     foreach (ref readonly var m in r.Motion.Span)
///         if (runners.TryGetValue(m.Id, out var runner)) stage.Place(m.Id.Value, r.Tick, runner.PoseAt(m));
/// }, "mymod", after: BaseFeeds.Settlers);
/// ]]></code>
/// </summary>
[ModApi(Since = "0.5")]
public interface ICharacterStage
{
    /// <summary>
    /// Where the figure stands and which way it faces at the end of <paramref name="tick"/>, over what the feed said; the frames glide
    /// there over the tick from where it was, or from <paramref name="from"/>. It holds until the feed's or the next call. False when
    /// there is no such figure.
    /// </summary>
    bool Place(long id, int tick, CharacterPose pose, CharacterPose? from = null);

    /// <summary>
    /// Plays a clip of the figure's own animation set by its name (<c>WorkLoop0Sword</c>; the one it plays now is
    /// <see cref="CharacterRecord.Clip"/>) from its start: at the tick <paramref name="startTick"/>, once and then its last key held, or
    /// over and over, at <paramref name="speed"/> times its own speed, so that a strike hits in the tick it is dealt. The feed plays
    /// another one when the settler's action or walk changes. False for a figure or a name it does not have.
    /// </summary>
    bool PlayClip(long id, string clip, double startTick, bool once = true, float speed = 1);

    /// <summary>
    /// Lights the figure up in a colour that fades out over so many seconds of the game's time (a hit); a second flash takes the place
    /// of the first. The colour is drawn in five levels a channel. Settlers and the figures of <c>visuals/settlers.xml</c> with the
    /// settlers' shader light up; false for any other (an animal, a ship) and for one that is not there.
    /// </summary>
    bool Flash(long id, Color colour, float seconds);
}
