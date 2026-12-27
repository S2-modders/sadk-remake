using Core.Game.Rendering.Projectiles;
using Core.Game.Settlers.Kernels;
using Godot;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Buildings;

// The catapults (S2CG::CatapultBuilding, the renderer's class of a building whose type bp_setCatapult marks): the turn, the arm
// and the projectile in it (docs/remake/renderer.md §13.1, §16.3).
public sealed partial class BuildingLayer
{
    // a catapult building's moving parts
    sealed class Catapult(CatapultArm arm, CatapultLook look, Skeleton3D? skeleton)
    {
        public readonly CatapultArm Arm = arm;
        public readonly CatapultLook Look = look;
        // CatapultBuilding +0x220, +0x224, +0x228; −1 for a model without the bone
        public readonly int Turn = Bone(skeleton, look.Turn), Swing = Bone(skeleton, look.Arm), Load = Bone(skeleton, look.Load);
        // when the last tick stepped it, and what the bones were last set to
        public double Stepped = double.NegativeInfinity;
        public (float Yaw, float Angle) Posed = (float.NaN, float.NaN);

        static int Bone(Skeleton3D? skeleton, string name) => skeleton is null || name.Length == 0 ? -1 : skeleton.FindBone(name);
    }

    // the shown map's projectiles, which lie in the arms (IProjectiles)
    IProjectiles? projectiles;

    // CatapultBuilding::ctor S 006d65c0: the bones by name, the yaw of the logic catapult's direction, the arm at rest
    void MakeCatapult(Record r, BuildingState state)
    {
        if (state.Catapult is not { } announced || looks?.Catapult is not { } look) return;
        r.Catapult = new Catapult(new CatapultArm(look, announced.Direction), look, r.Parts.Skeleton);
        if (r.Catapult.Turn < 0 || r.Catapult.Swing < 0 || r.Catapult.Load < 0)
            Report($"catapult {r.Visual.Descriptor.Name}: its model lacks one of the bones {look.Turn}, {look.Arm}, {look.Load} (visuals/buildings.xml <Catapult>)");
        Pose(r, clock.Game);
    }

    /// <summary>
    /// The worker's action of a kind starts at its workplace (<c>Building::PlayOneShotAnimation</c> S 006aa6f0 with its kind; a
    /// catapult's override S 006d6510): the building's work, and with <see cref="ActionKinds.Work"/> a catapult turns within the
    /// action's time, to its aim or without one to the direction it goes to (<c>AimAtTarget</c> S 006d62c0). A turn to an aim lays
    /// a projectile in the arm as it starts, so it lies there while the catapult turns. (The original lays one in with every turn
    /// but the one after a shot, a flag a match loaded between the shot and the turn back has lost.)
    /// </summary>
    public bool Work(long id, int kind, float duration, float offset, float speed)
    {
        if (!Work(id, duration, offset, speed)) return false;
        if (kind != ActionKinds.Work || !records.TryGetValue(id, out var r) || r.Catapult is not { } c || r.State.Catapult is not { } announced) return true;
        bool aims = !announced.Aim.IsNone && map!.Geometry.Map.InMap(announced.Aim.X, announced.Aim.Y);
        c.Arm.Aim(aims ? CatapultArm.YawTo(r.Base, map!.Geometry.CellCenter(announced.Aim)) : CatapultArm.HexYaw(announced.PendingDirection),
            duration - offset);
        if (aims) projectiles?.Hold(id, c.Look.Projectile);
        return true;
    }

    // CatapultBuilding::Update S 006d6000, the logic tick's part
    void TickCatapult(Record r, float tickLength)
    {
        if (r.Catapult is not { } c) return;
        bool turning = r.State.Catapult is { } announced && announced.PendingDirection != Core.Game.Military.CatapultState.NoDirection;
        if (c.Arm.Tick(tickLength, turning, r.State.CatapultFiring)) projectiles?.Release(r.Id);
        c.Stepped = clock.Game;
    }

    // CatapultBuilding::UpdateTransform S 006d61a0 and ApplyBoneRotations S 006d5e50, every frame; the bones are written when
    // they moved
    void Pose(Record r, double now)
    {
        if (r.Catapult is not { } c || r.Parts.Skeleton is not { } sk) return;
        var at = c.Arm.At((float)(tick > 0 ? Math.Clamp((now - c.Stepped) / tick, 0, 1) : 1));
        if (at == c.Posed) return;
        c.Posed = at;
        if (c.Turn >= 0) sk.SetBonePoseRotation(c.Turn, (sk.GetBoneRest(c.Turn).Basis * CatapultArm.TurnBasis(at.Yaw, r.Node.Heading)).GetRotationQuaternion());
        if (c.Swing >= 0) sk.SetBonePoseRotation(c.Swing, (sk.GetBoneRest(c.Swing).Basis * CatapultArm.ArmBasis(at.Angle)).GetRotationQuaternion());
    }

    /// <inheritdoc/>
    public bool TryShotPoint(long id, out Transform3D world)
    {
        world = Transform3D.Identity;
        if (!records.TryGetValue(id, out var r))
        {
            // a demolished building's arm sinks with it
            foreach (var going in leaving)
                if (going.Id == id) r = going;
        }
        if (r?.Catapult is not { Load: >= 0 } c || r.Parts.Skeleton is not { } sk) return false;
        world = r.Node.Transform * sk.Transform * sk.GetBoneGlobalPose(c.Load);
        return true;
    }
}
