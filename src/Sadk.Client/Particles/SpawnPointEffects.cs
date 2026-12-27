using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The effect of a spawn point that lets an animal out (<c>Scene::OnSpawnTriggered</c> S 00682100, slot +0xdc): the type's
/// particle effect (<see cref="SpawnPointTypeDef.ParticleName"/>, <c>sp_setParticleName</c>; <c>AnimalSpawned</c> of every shipped
/// type) at the point's cell, unturned, started and let go at once.
/// <para>
/// [original-bug] S 00682100: the original does not ask whether the player has explored the cell, so an animal's sparkles betray it
/// over the black ground; here a point sparkles only where the ground is shown, as a sacrifice's effect at a cell does
/// (S 00681fd0).
/// </para>
/// </summary>
/// <param name="particles">the renderer's particles</param>
/// <param name="at">a cell's place in the world</param>
/// <param name="shown">whether a cell is shown to the viewing player</param>
public sealed class SpawnPointEffects(IParticles? particles, Func<MapPos, Vector3> at, Func<MapPos, bool> shown)
{
    // the points whose type has an effect: its name and their cell
    readonly Dictionary<long, (string Effect, MapPos Cell)> points = new();

    /// <summary>
    /// The effects started.
    /// </summary>
    public int Started { get; private set; }

    /// <summary>
    /// Takes one event: a spawn point that came, went or let an animal out.
    /// </summary>
    public void Apply(SimEvent e)
    {
        switch (e)
        {
            case EntityAdded { Type.Definition: SpawnPointTypeDef { ParticleName.Length: > 0 } type } a when a.Kind == EntityKind.SpawnPoint:
                points[a.Id.Value] = (type.ParticleName, a.Cell);
                break;
            case EntityRemoved r when r.Kind == EntityKind.SpawnPoint:
                points.Remove(r.Id.Value);
                break;
            case SpawnTriggered t when points.TryGetValue(t.Id.Value, out var p) && shown(p.Cell):
                if (particles?.OneShot(p.Effect, at(p.Cell)) is not null) Started++;
                break;
        }
    }
}
