using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// Where a ship is this frame: at the sea level, turned with its bow (<c>Ship::UpdateFxEmitter</c> S 006a4a20: the
/// interpolated yaw without the quarter turn of the drawing), and whether it is drawn.
/// </summary>
public readonly record struct ShipPlace(Transform3D At, bool Drawn);

/// <summary>
/// The effects a ship carries (<c>S2CG::Ship::UpdateVisuals</c> S 006a5cc0, every frame; particles.md §3.13): its wake
/// (<see cref="BuffLooks.Wake"/>, <c>ShipFX</c>) and the look of every buff it has (<c>ShipSpeedUp</c>, <c>ShipSpeedDown</c>:
/// <see cref="ShipRenderInputs.Buffs"/>), each one emitter the ship holds.
/// <list type="bullet">
/// <item><description>The wake starts when the ship is first under way in view, follows it and emits while it is under way, and
/// pauses while it rests. A ship out of view or on unexplored ground lets it go; it starts anew when the ship is seen
/// again.</description></item>
/// <item><description>A buff's effect starts when the buff holds, is let go when it ends, and emits as its look says (the
/// speed's only under way). Out of view it runs on with the ship.</description></item>
/// </list>
/// <para>
/// [original-bug] S 006a5cc0: on unexplored ground and out of view the original leaves the speed effect emitting where the
/// ship was last seen, so it shows at a place the ship left; here it follows the ship and pauses on unexplored ground.
/// </para>
/// <para>
/// The original makes an emitter switched off (<c>Ship_SpawnParticleEffect</c> S 006a5bf0: <c>emitting</c> 0) and switches it on
/// in the same call, before its first update, so it starts as one switched on. One made for a resting ship (its speed changed,
/// it comes into view) stays off until it sails; here it is made then.
/// </para>
/// </summary>
/// <param name="place">a ship's place in the frame, null for a ship that is not there</param>
/// <param name="explored">whether the viewing player is shown a cell (<c>UpdateEnabledFlag</c> S 006a4e60)</param>
public sealed class ShipEffects(Func<long, ShipPlace?> place, Func<MapPos, bool> explored)
{
    sealed class Ship
    {
        public bool Moving;
        public CarriedBuffs Buffs;
        public MapPos Cell = MapPos.None;
        public IEffectHandle? Wake;
        public IEffectHandle?[] Effects = [];
    }

    readonly Dictionary<long, Ship> ships = new();

    /// <summary>
    /// The particle effects; null: none.
    /// </summary>
    public IParticles? Particles { get; set; }

    /// <summary>
    /// The looks of the match's ship buffs by their places (<see cref="BuffLooks.For"/>).
    /// </summary>
    public IReadOnlyList<BuffLook?> Looks { get; set; } = [];

    /// <summary>
    /// The effect of a ship under way; empty: none.
    /// </summary>
    public string Wake { get; set; } = "";

    /// <summary>
    /// A ship after a tick: whether it is under way (its step's progress &gt;= 0), its buffs and its cell.
    /// </summary>
    public void Update(long id, bool moving, CarriedBuffs buffs, MapPos cell)
    {
        if (!ships.TryGetValue(id, out var s)) ships[id] = s = new Ship();
        s.Moving = moving;
        s.Buffs = buffs;
        s.Cell = cell;
    }

    /// <summary>
    /// A ship went: its effects are let go (<c>Ship::dtor</c> S 006a4d80), their particles in flight finish.
    /// </summary>
    public void Remove(long id)
    {
        if (ships.Remove(id, out var s)) Release(s);
    }

    /// <summary>
    /// The map is closed.
    /// </summary>
    public void Clear()
    {
        foreach (var s in ships.Values) Release(s);
        ships.Clear();
    }

    void Release(Ship s)
    {
        CarriedEffects.Stop(Particles, ref s.Wake);
        for (int i = 0; i < s.Effects.Length; i++) CarriedEffects.Stop(Particles, ref s.Effects[i]);
    }

    /// <summary>
    /// Every frame at the presentation time <paramref name="now"/>, after the characters are placed.
    /// </summary>
    [HotPath]
    public void Frame(double now)
    {
        if (Particles is null) return;
        foreach (var (id, s) in ships)
        {
            if (place(id) is not { } at) continue;
            bool known = explored(s.Cell), seen = known && at.Drawn;
            if (!seen) CarriedEffects.Stop(Particles, ref s.Wake);
            else if (Wake.Length > 0) s.Wake = CarriedEffects.Step(Particles, Wake, s.Wake, s.Moving, at.At, now);
            if (s.Effects.Length != Looks.Count)
            {
                if (s.Buffs == default) continue;
                Array.Resize(ref s.Effects, Looks.Count);
            }
            for (int i = 0; i < s.Effects.Length; i++)
            {
                ref var fx = ref s.Effects[i];
                if (!s.Buffs[i] || Looks[i] is not { } look)
                {
                    CarriedEffects.Stop(Particles, ref fx);
                    continue;
                }
                bool emits = known && (s.Moving || !look.WhileMoving);
                // out of view nothing is started, what runs follows
                if (fx is null && !seen) continue;
                fx = CarriedEffects.Step(Particles, look.Effect, fx, emits, at.At, now);
            }
        }
    }
}
