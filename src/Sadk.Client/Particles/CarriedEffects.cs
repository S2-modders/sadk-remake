using Godot;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The rule of an endless effect a figure or a ship carries: its owner holds one emitter, which runs, follows and pauses with
/// it (<c>Particles::StartByName</c> S 00696620, <c>SetEmitterPositionAndColor</c> S 00696450, <c>SetEmitterLooping</c>
/// S 00696480, <c>Stop</c> S 00696400).
/// </summary>
public static class CarriedEffects
{
    /// <summary>
    /// One frame of an effect its owner wants; returns the handle to keep. While it emits it is started where there is none,
    /// else follows to <paramref name="at"/>; while it does not it stands where it was and its particles in flight finish.
    /// <para>
    /// The particle layer parks a held emitter that shows nothing, it never frees it; a handle that is no longer
    /// <see cref="IEffectHandle.Alive"/> all the same (the shown map cleared, or a mod's particle service that frees its own
    /// way) is dropped and the effect started anew, never touched: a freed node throws <c>ObjectDisposedException</c>, which
    /// would cost every frame of its owner the rest of its work.
    /// </para>
    /// <paramref name="since"/>: the presentation time the effect has run from, for an owner that comes into view with it.
    /// </summary>
    public static IEffectHandle? Step(IParticles? particles, string effect, IEffectHandle? fx, bool emits, Transform3D at, double now,
                                      double? since = null)
    {
        if (fx is { Alive: false }) fx = null;
        if (!emits)
        {
            fx?.SetEmitting(false, now);
            return fx;
        }
        if (fx is null) return particles?.Start(effect, null, at, since);
        fx.TurnTo(at);
        fx.SetEmitting(true, now);
        return fx;
    }

    /// <summary>
    /// The owner lets the effect go (<c>Stop(true)</c>, or the ship's release: <c>autoDelete</c> 0, <c>emitting</c> 0): no
    /// particle is born any more, those in flight finish.
    /// </summary>
    public static void Stop(IParticles? particles, ref IEffectHandle? fx)
    {
        if (fx is { Alive: true }) particles?.Stop(fx, immediate: true);
        fx = null;
    }
}
