using Core.Game.Rendering.Characters;
using Godot;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The effect movies on figures and ships (<c>CCharacter::AddEffect</c>, called by S 006819a0 for a healed soldier;
/// <c>Ship::AddEffectInstance</c>, called by S 0067f3b0 for a sinking ship): each is a list of its owner
/// (<c>CCharacter +effects</c>, <c>Ship +0x104</c>), so it
/// <list type="bullet">
/// <item><description>follows the owner's link (<c>EffectList::UpdateEmitterTransforms</c> S 006c6da0);</description></item>
/// <item><description>hides with the owner (<c>EffectList::SetVisible</c> S 006c66d0, from <c>CCharacter::SetVisible</c> S 006919b0
/// and <c>Ship::UpdateVisibility</c> S 006a5120, whose <c>bEnabled</c> is the explored state of the ship's cell, S 006a4e60). Both
/// hide it too while the owner is outside the camera's frustum; the remake leaves that to the culling of the particles, so a
/// cloud beside a ship at the edge of the view stays;</description></item>
/// <item><description>ends with the owner: <c>CCharacter::ClearEffects</c> S 00691650 and <c>Ship::FreeOwnedObjects</c> S 006a4c70
/// destroy the lists (<c>EffectList::Destroy</c> S 006c6940), which stops every effect where it is
/// (<see cref="IParticles.StopMovie"/>), so a sunk ship's clouds thin out over the place it sank at.</description></item>
/// </list>
/// <code><![CDATA[
/// carried.Play("heal", soldier);         // SacrificeEffectApplied
/// carried.OwnerGone(soldier);            // EntityRemoved
/// carried.Update();                      // once per frame with records
/// ]]></code>
/// </summary>
/// <param name="particles">the renderer's particles</param>
/// <param name="characters">the places of its figures and ships</param>
/// <param name="shown">whether the viewing player sees the ground a figure or ship is on</param>
public sealed class CarriedMovies(IParticles particles, ICharacterPlaces characters, Func<long, bool> shown)
{
    readonly Dictionary<long, List<IMovieHandle>> playing = new();
    readonly List<long> done = new();

    /// <summary>
    /// The movies that play.
    /// </summary>
    public int Count => playing.Values.Sum(l => l.Count);

    /// <summary>
    /// Plays a movie on a figure or ship; false when there is no such one or no such movie.
    /// </summary>
    public bool Play(string movie, long owner)
    {
        if (characters.Position(owner) is not { } at) return false;
        // the place its links were last found at: a figure or ship that can no longer be asked (the shown map cleared) keeps it
        var last = new Transform3D(Basis.Identity, at);
        if (particles.Play(movie, null, link => last = PlaceOf(owner, link) ?? last) is not { } play) return false;
        if (!playing.TryGetValue(owner, out var list)) playing[owner] = list = new();
        list.Add(play);
        play.SetShown(shown(owner));
        return true;
    }

    /// <summary>
    /// The figure or ship goes: its movies stop where they are.
    /// </summary>
    public void OwnerGone(long owner)
    {
        if (!playing.Remove(owner, out var list)) return;
        foreach (var m in list) particles.StopMovie(m);
    }

    /// <summary>
    /// Every movie shown or hidden as its owner is; the ones that ended are forgotten.
    /// </summary>
    public void Update()
    {
        if (playing.Count == 0) return;
        done.Clear();
        foreach (var (owner, list) in playing)
        {
            list.RemoveAll(static m => m.Done);
            if (list.Count == 0) done.Add(owner);
            else if (shown(owner) is var show)
                foreach (var m in list) m.SetShown(show);
        }
        foreach (long owner in done) playing.Remove(owner);
    }

    // a link in world space, position and rotation (GetWorldRotationAndPosition S 006c6a60: the bone's node matrix times the
    // character's matrix): the bone's pose of this frame, else the character's own transform, else its sample
    // [inferred: a character not drawn has no posed bones; its latest sample's position, unturned]
    Transform3D? PlaceOf(long id, string? link)
    {
        int bone = string.IsNullOrEmpty(link) ? -1 : characters.BoneIndex(id, link);
        if (characters.TryAttachment(id, bone, out var world)) return world;
        return characters.Position(id) is { } p ? new Transform3D(Basis.Identity, p) : null;
    }
}
