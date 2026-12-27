using Core.Game.Rendering.Goods;
using Godot;
using Sadk.Presentation.Diagnostics;

namespace Core.Game.Rendering.Projectiles;

/// <summary>
/// The projectiles of one model on the whole map (docs/remake/renderer.md §4.2, §16.3): a rendering-server MultiMesh written
/// anew every frame, since every projectile moves every frame; its box is that frame's. Nothing is drawn, and nothing sent,
/// while there is none.
/// </summary>
sealed class ProjectileBatch(ItemVisual visual)
{
    const int Stride = 12;

    readonly Rid multimesh = RenderingServer.MultimeshCreate();
    Rid instance;
    float[] buffer = Array.Empty<float>();
    int capacity, count;
    bool shown, allocated;
    Aabb box;
    GeometryInstance3D.ShadowCastingSetting cast;

    /// <summary>
    /// The projectiles drawn since <see cref="Begin"/>.
    /// </summary>
    public int Count => count;

    /// <summary>
    /// A frame begins: no projectile yet.
    /// </summary>
    public void Begin() => count = 0;

    /// <summary>
    /// One more projectile at <paramref name="at"/>.
    /// </summary>
    [Sadk.Engine.HotPath]
    public void Add(in Transform3D at)
    {
        if (count == capacity)
        {
            capacity = Math.Max(16, capacity * 2);
            Array.Resize(ref buffer, capacity * Stride);
            allocated = false;
        }
        ItemBatch.WriteTransform(buffer, count * Stride, at);
        var b = WorldBoxes.Transformed(at, visual.Bounds);
        box = count == 0 ? b : box.Merge(b);
        count++;
    }

    /// <summary>
    /// The frame's projectiles go to the rendering server.
    /// </summary>
    public void End(Rid scenario, GeometryInstance3D.ShadowCastingSetting casts)
    {
        if (count == 0)
        {
            if (shown) RenderingServer.InstanceSetVisible(instance, false);
            shown = false;
            return;
        }
        if (!instance.IsValid)
        {
            RenderingServer.MultimeshSetMesh(multimesh, visual.Mesh);
            instance = RenderingServer.InstanceCreate2(multimesh, scenario);
            LookTrace.Note("projectiles", visual.Type.Name, visual.Surfaces);
            RenderingServer.InstanceSetLayerMask(instance, RenderLayers.Objects);
            cast = GeometryInstance3D.ShadowCastingSetting.On;
            shown = true;
        }
        if (casts != cast)
        {
            cast = casts;
            RenderingServer.InstanceGeometrySetCastShadowsSetting(instance, (RenderingServer.ShadowCastingSetting)casts);
        }
        if (!shown) RenderingServer.InstanceSetVisible(instance, true);
        shown = true;
        if (!allocated)
        {
            RenderingServer.MultimeshAllocateData(multimesh, capacity, RenderingServer.MultimeshTransformFormat.Transform3D);
            allocated = true;
        }
        RenderingServer.MultimeshSetBuffer(multimesh, buffer);
        RenderingServer.MultimeshSetVisibleInstances(multimesh, count);
        RenderingServer.MultimeshSetCustomAabb(multimesh, box);
    }

    public void Free()
    {
        if (instance.IsValid) RenderingServer.FreeRid(instance);
        RenderingServer.FreeRid(multimesh);
        instance = default;
    }
}
