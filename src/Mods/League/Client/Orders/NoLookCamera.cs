using Core.Game.Rendering.Camera;

namespace League.Client.Orders;

/// <summary>
/// The match camera's standard mode without the right button: in this mode the right button orders the hero, held it keeps
/// the hero following the pointer, so it neither turns the camera nor captures the pointer. The keys, the wheel, the middle
/// button's drag and the screen's borders move the camera as ever.
/// </summary>
public sealed class NoLookCamera(CameraModeKind below) : CameraModeKind
{
    public override CursorRequest Update(CameraRules camera, in CameraInput input)
    {
        var i = input;
        i.RightButton = false;
        if (!i.Middle) i.MouseDelta = default;
        return below.Update(camera, i);
    }

    public override void Wheel(CameraRules camera, bool nearer, float dt, bool shift) => below.Wheel(camera, nearer, dt, shift);

    public override void Entered(CameraRules camera) => below.Entered(camera);
}
