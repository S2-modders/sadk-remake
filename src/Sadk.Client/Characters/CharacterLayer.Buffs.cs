using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Characters;

/// <remarks>
/// <para>
/// The figures' buffs (docs/remake/renderer.md §16.1): the feed hands every figure the buffs its settler has
/// (<see cref="SetBuffs(long, CarriedBuffs)"/>), and every frame each one that has a look
/// (<see cref="BuffLooks"/>) shows its effect on the drawn figure.
/// </para>
/// </remarks>
public sealed partial class CharacterLayer
{
    // the records with a buff, or with an effect of one still held
    readonly List<CharacterRecord> buffed = new();
    // the looks whose bone a figure lacked, each reported once
    readonly HashSet<BuffLook> withoutBone = new(ReferenceEqualityComparer.Instance);
    Action<long, BuffLook>? lacksBone;

    /// <summary>
    /// The looks of the match's settler buffs by their places (<see cref="BuffLooks.For"/>); empty: no buff shows.
    /// </summary>
    public IReadOnlyList<BuffLook?> SettlerBuffLooks { get; set; } = [];

    /// <summary>
    /// The buffs a figure's settler has after a tick (<see cref="SettlerRenderInputs.Buffs"/>).
    /// </summary>
    public void SetBuffs(long id, CarriedBuffs buffs)
    {
        if (records.TryGetValue(id, out var r)) SetBuffs(r, buffs);
    }

    /// <inheritdoc cref="SetBuffs(long, CarriedBuffs)"/>
    internal void SetBuffs(CharacterRecord r, CarriedBuffs buffs)
    {
        if (r.Buffs == buffs) return;
        calls?.Add($"buffs {r.Id} {buffs.Holds:x}");
        r.Buffs = buffs;
        if (r.InBuffed) return;
        r.InBuffed = true;
        buffed.Add(r);
    }

    // CharacterSoldier::Update S 006c7f80, its effect part: while the figure is drawn (CCharacter +0xc), not inside its building
    // (+0x29) and not aboard (+0x2a), each buff that holds has its effect running, the others are stopped (Stop(true)). The
    // original tests this in the logic tick, here every frame [deviation: presentation only, less than a tick apart].
    // UpdateAttachedItem S 006c7b50: every frame the effects follow, on a bone with the bone's matrix, else at the movement's
    // position (+0x58) turned as the figure (+0x64)
    [HotPath]
    void UpdateBuffs()
    {
        double now = presentation.Game;
        var looks = SettlerBuffLooks;
        for (int i = buffed.Count - 1; i >= 0; i--)
        {
            var r = buffed[i];
            if (r.Buffs == default)
            {
                StopBuffs(r);
                r.InBuffed = false;
                buffed[i] = buffed[^1];
                buffed.RemoveAt(buffed.Count - 1);
                continue;
            }
            bool shown = r.Drawn && !r.Inside && !r.Aboard;
            if (r.BuffEffects.Length != looks.Count)
            {
                if (!shown) continue;
                HoldBuffs(r, looks.Count);
            }
            StepBuffs(particles, this, r.Id, r.BuffEffects, r.Buffs, looks, shown, r.Moving, new Transform3D(r.Transform.Basis, r.FramePosition), now,
                lacksBone ??= LacksBone);
        }
    }

    void LacksBone(long id, BuffLook look)
    {
        if (withoutBone.Add(look) && library is { } l)
            Report(BuffLookChecks.LacksBone(l.Context.Document(BuffLooks.Path), look, Get(id)?.Visual?.Look.Skeleton.Path));
    }

    /// <summary>
    /// One frame of the effects a figure carries for its buffs (<see cref="UpdateBuffs"/>), which <paramref name="effects"/> holds
    /// by the buffs' places; the figure itself is at <paramref name="figure"/>. <paramref name="lacksBone"/> hears of a look whose
    /// bone the figure does not have, at every start of its effect.
    /// </summary>
    public static void StepBuffs(IParticles? particles, ICharacterPlaces places, long id, CarriedEffect[] effects, CarriedBuffs buffs,
                                   IReadOnlyList<BuffLook?> looks, bool shown, bool moving, Transform3D figure, double now,
                                   Action<long, BuffLook>? lacksBone = null)
    {
        for (int place = 0; place < effects.Length; place++)
        {
            ref var e = ref effects[place];
            if (!shown || !buffs[place] || looks[place] is not { } look)
            {
                CarriedEffects.Stop(particles, ref e.Fx);
                continue;
            }
            if (e.Fx is null)
            {
                e.Bone = look.Bone is { } name ? places.BoneIndex(id, name) : -1;
                if (e.Bone < 0 && look.Bone is not null) lacksBone?.Invoke(id, look);
            }
            if (e.Bone < 0 || !places.TryAttachment(id, e.Bone, out var at)) at = figure;
            e.Fx = CarriedEffects.Step(particles, look.Effect, e.Fx, moving || !look.WhileMoving, at, now);
        }
    }

    // the places for a record's effects, once per figure that is seen with a buff
    void HoldBuffs(CharacterRecord r, int places)
    {
        StopBuffs(r);
        r.BuffEffects = new CarriedEffect[places];
    }

    // the figure's destructor destroys the four handles (Particles::dtor S 00696570 each: no longer emitting, let go)
    void StopBuffs(CharacterRecord r)
    {
        for (int i = 0; i < r.BuffEffects.Length; i++) CarriedEffects.Stop(particles, ref r.BuffEffects[i].Fx);
    }

    // a record goes: its effects are let go, and the list forgets it
    void EndBuffs(CharacterRecord r)
    {
        StopBuffs(r);
        r.Buffs = default;
        if (!r.InBuffed) return;
        r.InBuffed = false;
        buffed.Remove(r);
    }

    /// <summary>
    /// A character's pose in this frame's picture, between its last two samples by the clock, whether it is drawn or not.
    /// </summary>
    internal bool TryPose(long id, out CharacterPose pose)
    {
        pose = default;
        if (!records.TryGetValue(id, out var r)) return false;
        pose = Clock?.Invoke() is { } c && r.SampleTick >= c.Tick && r.Previous != r.Current
            ? CharacterPose.Lerp(r.Previous, r.Current, c.Alpha) : r.Current;
        return true;
    }
}

/// <summary>
/// One effect a figure carries (<see cref="CharacterLayer.StepBuffs"/>): its emitter and the bone it stands on (-1 the figure
/// itself).
/// </summary>
public struct CarriedEffect
{
    public IEffectHandle? Fx;
    public int Bone;
}
