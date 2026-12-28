using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// A unit of the lane: a wave's soldier, a hero, the ward. A settler class of the mod's own with life points, which the base
/// game's settlers do not have, so the lane's fights are the mod's and leave the base game's fights alone. Its team is its
/// owner (player 0 or 1).
/// </summary>
public abstract class LaneUnit(SettlerInit init) : SteeredSettler(init)
{
    /// <summary>The life it has left.</summary>
    [Saved] public int Life;

    /// <summary>Its full life.</summary>
    [Saved] public int MaxLife;

    /// <summary>Its armour (<see cref="StatDef.Armour"/>).</summary>
    [Saved] public int Armour;

    /// <summary>Its walking speed in percent of its own (100: unchanged). Every class walks by it.</summary>
    [Saved] public int SpeedPercent = 100;

    /// <summary>Rooted until this tick: until then no class lets it walk (it may still strike).</summary>
    [Saved] public int RootedUntilTick;

    /// <summary>The chance in percent that a tower's shot at it misses.</summary>
    [Saved] public int DodgePercent;

    /// <summary>Its team: the player 0 or 1.</summary>
    public int Team => Owner;

    /// <summary>Whether it still lives.</summary>
    public bool Alive => Life > 0;

    /// <summary>Whether it is a hero.</summary>
    public virtual bool IsHero => false;

    /// <summary>
    /// Whether an enemy's wave soldiers and tower may choose it as their target now (a hero on the run may not be).
    /// </summary>
    public virtual bool Targetable => Alive;

    /// <summary>
    /// What a hit of <paramref name="damage"/> takes after the armour: d · 100 / (100 + armour), at least 1.
    /// </summary>
    public static int AfterArmour(int damage, int armour) => Math.Max(1, damage * 100 / (100 + Math.Max(0, armour)));

    /// <summary>
    /// A hit: the life it takes after the armour. It announces the new life and, at none left, the death
    /// (<see cref="Die"/>). <paramref name="by"/> is the unit or building that hit, <paramref name="byPlayer"/> its owner.
    /// </summary>
    /// <returns>the life taken</returns>
    public virtual int Hurt(int damage, EntityId by, int byPlayer)
    {
        if (!Alive) return 0;
        int taken = Math.Min(Life, AfterArmour(damage, Armour));
        Life -= taken;
        System.World.Emit(new LaneUnitLifeChanged(Id, Life, MaxLife, by));
        if (Life <= 0) Die(by, byPlayer);
        return taken;
    }

    /// <summary>
    /// Gives life back, up to the full life.
    /// </summary>
    public virtual void Heal(int life)
    {
        if (!Alive || life <= 0 || Life >= MaxLife) return;
        Life = Math.Min(MaxLife, Life + life);
        System.World.Emit(new LaneUnitLifeChanged(Id, Life, MaxLife, EntityId.None));
    }

    /// <summary>
    /// The death: announced, then the settler is killed (<c>Settler.Kill</c>: it leaves the settlers' list in their next
    /// tick, so a death inside another settler's tick is safe, which a removal on the spot is not). A class with more to do
    /// (a hero's return, a kill's coin) overrides it and calls this last.
    /// </summary>
    protected virtual void Die(EntityId by, int byPlayer)
    {
        System.World.Emit(new LaneUnitDied(Id, Owner, IsHero, by, byPlayer, Cell));
        Kill();
    }
}
