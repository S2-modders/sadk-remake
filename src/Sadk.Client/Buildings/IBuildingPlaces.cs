using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// Where the buildings are drawn, for what the scene's effects put on them (docs/remake/renderer.md §2.2, §13, §16): a
/// sacrifice's movie on its building's bones, a projectile's start and target. core.game's <see cref="BuildingLayer"/>
/// serves it; a layer or the scene resolves it from <see cref="WorldRenderer.Services"/> once a map is shown.
/// </summary>
[ModApi]
public interface IBuildingPlaces
{
    /// <summary>
    /// A building's node (what its effects are put under), or null when there is no such building.
    /// </summary>
    Node3D? Node(long id);

    /// <summary>
    /// A building's box in world space, or null when there is no such building.
    /// </summary>
    Aabb? WorldBounds(long id);

    /// <summary>
    /// Where a bone of a building's model is now and how it is turned, in the building node's space (the node's own
    /// transform when the model has no such bone or no name is given); null when there is no such building.
    /// </summary>
    Transform3D? LinkTransform(long id, string? bone);

    /// <summary>
    /// A building's box as the world picks bound it (<c>Building::GetWorldBounds</c> S 006ab270), or null when there is no
    /// such building.
    /// </summary>
    Aabb? PickBounds(long id);

    /// <summary>
    /// Whether a ray crosses the building's pick mesh (the world picks' own test of a building, <c>S2CG::Building::Render</c>
    /// S 006aae60); false for no such building.
    /// </summary>
    bool RayHits(long id, Vector3 origin, Vector3 dir);

    /// <summary>
    /// A building's box in its model's space with the building's world transform, which turns it (a tighter fit than
    /// <see cref="WorldBounds"/>, the axis-aligned box around the turned one); null when there is no such building.
    /// </summary>
    (Transform3D World, Aabb Local)? TurnedBounds(long id);

    /// <summary>
    /// How far along a ray from <paramref name="origin"/> in the direction <paramref name="dir"/> (world units of it) the
    /// building's pick mesh is first crossed, as the world picks test it (its state under construction included), within
    /// <paramref name="max"/>; null when it is not, or there is no such building or pick mesh. A body walking among the
    /// buildings tests its radius against the walls with it.
    /// </summary>
    float? HitDistance(long id, Vector3 origin, Vector3 dir, float max);

    /// <summary>
    /// Whether a point lies inside the building's pick mesh (its state under construction included): the mesh lies above it
    /// and around it in every level direction within the building's size (<see cref="BuildingPickMesh.Encloses"/>); false
    /// for no such building or pick mesh.
    /// </summary>
    bool Contains(long id, Vector3 point);

    /// <summary>
    /// Plays a clip of the building's type by its name (<see cref="BuildingClip"/>): a door clip on the door's slot from now,
    /// any other as the work slot's one-shot for <paramref name="duration"/> seconds at <paramref name="speed"/> times the
    /// global speed (<c>Building::PlayOneShotAnimation</c> S 006aa6f0, which the original calls with its <c>Working</c>
    /// clip). False for no such building, a building that goes or a type without that clip.
    /// </summary>
    bool PlayClip(long id, string clip, float duration, float speed = 1) => false;

    /// <summary>
    /// Where a projectile lies before it leaves a building, in world space: the bone a catapult's arm carries it on as it is
    /// drawn this frame (<c>CatapultBuilding +0x22c</c>, S 006d61a0), also while the demolished building sinks. False for no such
    /// building or one without an arm.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    bool TryShotPoint(long id, out Transform3D world)
    {
        world = Transform3D.Identity;
        return false;
    }

    /// <summary>
    /// Where a building burns when it is damaged, in the world: the points its model has for it (<c>FIRE_03</c>, <c>FIRE_06</c>, …), else the
    /// five the original spreads over it (<c>Building::InitFirePoints</c> S 006ac510); empty for no such building. A mod whose buildings
    /// have a life of their own lights its fires there (<c>IParticles.Start</c>).
    /// </summary>
    [ModApi(Since = "0.5")]
    IReadOnlyList<Vector3> FirePoints(long id) => [];
}
