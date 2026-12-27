using Core.Game.Rendering.Particles;
using Godot;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// The particle effects that belong to a map object's look (<see cref="MapObjectVisuals.EffectOf"/>): the fire in a gate
/// (<c>S2CG::Stargate::UpdateAnimation</c> S 006dc410, <c>CreateFireEffect</c> S 006dc310). An object's effect starts at the first
/// frame the object is not hidden by the fog of war, at the centre of its world box, unturned, and burns from then on, in view
/// or not.
/// <para>
/// It goes with the object. [original-bug] S 006dbef0: the gate's destructor lets go of its mesh, shader and textures, never of its
/// emitter (+0x7c), so in the original the fire burns on where the gate stood.
/// </para>
/// </summary>
/// <param name="particles">the renderer's particles; asked at every start, as the particle layer may be shown after the objects</param>
public sealed class ObjectEffects(Func<IParticles?> particles)
{
    sealed class Burning
    {
        public required string Effect;
        public required Vector3 At;
        public required (int X, int Y) Block;
        public IEffectHandle? Handle;
    }

    readonly Dictionary<ObjectId, Burning> all = new();
    // how many have not started yet
    int waiting;

    /// <summary>
    /// The objects with an effect, and how many of them burn.
    /// </summary>
    public (int All, int Burning) Count => (all.Count, all.Count - waiting);

    /// <summary>
    /// An object with an effect was added: its effect waits until its terrain block is shown.
    /// </summary>
    /// <param name="id">the object</param>
    /// <param name="effect">the effect's name</param>
    /// <param name="at">where it burns: the centre of the object's world box</param>
    /// <param name="block">the terrain block the object stands on</param>
    public void Add(ObjectId id, string effect, Vector3 at, (int X, int Y) block)
    {
        Remove(id);
        all[id] = new Burning { Effect = effect, At = at, Block = block };
        waiting++;
    }

    /// <summary>
    /// Whether an object has an effect, burning or waiting.
    /// </summary>
    public bool Has(ObjectId id) => all.ContainsKey(id);

    /// <summary>
    /// The object moved: its effect with it.
    /// </summary>
    public void Move(ObjectId id, Vector3 at, (int X, int Y) block)
    {
        if (!all.TryGetValue(id, out var b)) return;
        b.At = at;
        b.Block = block;
        b.Handle?.TurnTo(new Transform3D(Basis.Identity, at));
    }

    /// <summary>
    /// The object goes: its effect ends, what is in flight finishes.
    /// </summary>
    public void Remove(ObjectId id)
    {
        if (!all.Remove(id, out var b)) return;
        if (b.Handle is null) waiting--;
        else particles()?.Stop(b.Handle, immediate: true);
    }

    /// <summary>
    /// Every frame: the effects of the objects whose block is shown now start (S 006dc410: not hidden, and none yet).
    /// </summary>
    public void Update(FogOfWar.IFogOfWar? fog)
    {
        if (waiting == 0 || particles() is not { } service) return;
        foreach (var b in all.Values)
        {
            if (b.Handle is not null || fog?.ShowsBlock(b.Block.X, b.Block.Y) == false) continue;
            if ((b.Handle = service.Start(b.Effect, null, b.At)) is not null) waiting--;
        }
    }

    /// <summary>
    /// Every object goes (the map is cleared).
    /// </summary>
    public void Clear()
    {
        if (particles() is { } service)
            foreach (var b in all.Values)
                if (b.Handle is not null) service.Stop(b.Handle, immediate: true);
        all.Clear();
        waiting = 0;
    }
}
