namespace Core.Game.Rendering.Projectiles;

/// <summary>
/// The projectiles as a building with a throwing arm drives them (<c>S2CG::ProjectileTable</c> through the catapult's projectile
/// link, <c>CatapultBuilding +0x21c</c>; docs/remake/renderer.md §16.3): one is laid in the arm, one leaves it, one goes with
/// the building. core.game's <see cref="ProjectileLayer"/> serves it; the building layer resolves it from
/// <see cref="Sadk.Presentation.Rendering.WorldRenderer.Services"/> when a map is shown.
/// </summary>
public interface IProjectiles
{
    /// <summary>
    /// A projectile of a type is laid in a building's arm (<c>ProjectileTable::AddProjectile</c> S 006a3d90, as
    /// <c>CatapultBuilding::PlayOneShotAnimation</c> S 006d6510 calls it): it is drawn at
    /// <see cref="Buildings.IBuildingPlaces.TryShotPoint"/> until it leaves. An arm that holds one keeps it.
    /// </summary>
    void Hold(long building, int type);

    /// <summary>
    /// The arm lets go (<c>CatapultBuilding::Update</c> S 006d6000 → <c>Projectile::Launch</c> S 006a3a40): the projectile the
    /// building's shot belongs to flies from where it lies; one no shot belongs to stays.
    /// </summary>
    void Release(long building);

    /// <summary>
    /// The building is gone: what lies in its arm goes with it (<c>CatapultBuilding::dtor</c> S 006d5d00), unless a shot belongs
    /// to it, which then flies from where it lay last.
    /// <para>
    /// [deviation: presentation only] S 006d5d00 removes every projectile that has not left the arm yet, a shot's too: in the
    /// original the stone of a catapult that falls between its shot and the arm's release is never seen, while the logic still
    /// lands it.
    /// </para>
    /// </summary>
    void Drop(long building);
}
