using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// The friendly forms of a settler's shot (<see cref="ProjectileList"/>): any settler may shoot, a soldier or a figure of a mod's own.
/// </para>
/// </remarks>
public abstract partial class Settler
{
    /// <summary>
    /// Shoots a projectile of <paramref name="type"/> from this settler at another
    /// (<see cref="ProjectileList.ShootAt(Settler, Settler, int, ProjectileType, string?)"/>): <paramref name="damage"/> to a soldier,
    /// death to another settler, or what the mod's end named <paramref name="end"/> does where it lands.
    /// </summary>
    [ModApi(Since = "0.5")]
    public Projectile ShootAt(Settler target, int damage, ProjectileType type, string? end = null) => Projectiles.ShootAt(this, target, damage, type, end);

    /// <summary>
    /// Shoots a projectile of <paramref name="type"/> from this settler at a cell that lands with the mod's end named
    /// <paramref name="end"/> (<see cref="ProjectileList.ShootAt(Settler, MapPos, int, ProjectileType, string)"/>).
    /// </summary>
    [ModApi(Since = "0.5")]
    public Projectile ShootAt(MapPos cell, int damage, ProjectileType type, string end) => Projectiles.ShootAt(this, cell, damage, type, end);

    /// <summary>
    /// Shoots a projectile of <paramref name="type"/> from this settler at a building that lands with the mod's end named
    /// <paramref name="end"/> (<see cref="ProjectileList.ShootAt(Settler, Building, int, ProjectileType, string)"/>).
    /// </summary>
    [ModApi(Since = "0.5")]
    public Projectile ShootAt(Building target, int damage, ProjectileType type, string end) => Projectiles.ShootAt(this, target, damage, type, end);

    ProjectileList Projectiles => System.World.System<MilitarySystem>().ProjectileList;
}
