using System.Runtime.InteropServices;
using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// What a depth picture holds of a pixel (<see cref="SceneDepth"/>).
/// </summary>
public enum DepthSamples
{
    /// <summary>
    /// The pixel's one depth (its red channel).
    /// </summary>
    One,

    /// <summary>
    /// Four depths, a channel each: a layer behind the scene in three of them is drawn at a quarter, so its edge at a
    /// silhouette is as smooth as the picture's. With MSAA they are the pixel's own samples; without, all four are its one depth.
    /// </summary>
    Four,

    /// <summary>
    /// Four depths taken from the pictures of temporal anti-aliasing, which draws every frame a part of a pixel beside the last:
    /// the ones nearest to the centres of the pixel's quarters, held while the view stands still. The frame's shift is taken out,
    /// so the edges stand still where the scene's depth jumps from frame to frame.
    /// </summary>
    Temporal,
}

/// <summary>
/// A view's depth for shaders outside Godot's 3D pass (docs/remake/renderer.md §16.2): a compositor effect that copies the
/// camera's depth, once its 3D picture is drawn, into a float picture any shader may read. Godot's own depth texture is only
/// bound inside the 3D pass, and its format (a packed depth and stencil) cannot be wrapped as a <c>Texture2D</c>.
/// <para>
/// The value is Godot's reversed depth: 1 at the near plane, 0 at the far plane and where nothing was drawn, <c>0.5 - 0.5 *
/// clip.z / clip.w</c> of a point in the terms of <c>Camera3D.GetCameraProjection</c>. The picture is made on the main thread
/// (<see cref="DepthPicture"/>) before the view is drawn, so it holds the depth of the very frame that reads it, the first one
/// included. Only the tiles something reads are copied (<see cref="Cover"/>): the copy is a part of the frame's cost that grows
/// with the screen.
/// </para>
/// <para>
/// Needs a rendering device (Forward+ and Mobile). Set as one of the camera's compositor effects,
/// <see cref="CompositorEffect.Enabled"/> only while something reads the picture.
/// </para>
/// </summary>
public sealed partial class SceneDepth : CompositorEffect
{
    /// <summary>
    /// A tile's side in pixels of the 3D scene: what is copied is chosen by it.
    /// </summary>
    public const int Tile = 64;

    // a held sample is taken again when its phase comes round; one that is not refreshed for so many frames belonged to another
    // cycle (16 phases for TAA, 8 x (screen / scene)² for FSR 2)
    const int OldestHeld = 300;

    [StructLayout(LayoutKind.Sequential)]
    struct Params
    {
        public Vector2I First, End, Origin, Size, Scene;
        public int Take, Unused;
        public Vector2I At0, At1, At2, At3;
    }

    // where the samples stand that a pixel's first one has with MSAA (Vulkan's standard places), beside its centre
    static Vector2 FirstSample(int samples) => samples switch
    {
        2 => new(0.25f, 0.25f), 4 => new(-0.125f, -0.375f), 8 => new(0.0625f, -0.1875f), _ => Vector2.Zero,
    };

    readonly DepthShaders shaders = null!;
    // the main thread's: where the picture is, and the tiles of the next frame
    DepthPicture? picture;
    Vector2I origin, size;
    DepthSamples samples;
    bool[] tiles = [], spare = [];
    int across, down;
    bool everywhere = true;
    // the render thread's; the view's buffers are kept, as Godot gives the same object in every frame while something holds it
    RenderSceneBuffersRD? buffers;
    Rid set, setDepth, setPicture;
    (int, DepthSamples) setKind;
    (Vector2I, Vector2I, DepthSamples) heldFor;
    Projection heldView, heldProjection;
    float[] held = [];
    int[] age = [], takes = [];

    /// <summary>
    /// For Godot, which makes a resource type's objects itself in some cases.
    /// </summary>
    public SceneDepth() { }

    internal SceneDepth(DepthShaders shaders)
    {
        this.shaders = shaders;
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
        Enabled = false;
    }

    /// <summary>
    /// Where the next frames' depth goes: the part of <paramref name="into"/> of the view's <paramref name="size"/> at
    /// <paramref name="origin"/>, and what a pixel of it holds.
    /// </summary>
    internal void Into(DepthPicture into, Vector2I origin, Vector2I size, DepthSamples samples)
    {
        (picture, this.origin, this.size, this.samples) = (into, origin, size, samples);
        across = (size.X + Tile - 1) / Tile;
        down = (size.Y + Tile - 1) / Tile;
    }

    /// <summary>
    /// The frame's tiles, before any is asked for: none, or the whole view.
    /// </summary>
    internal void Begin(bool whole)
    {
        everywhere = whole;
        // the render thread may still read the last frame's
        (tiles, spare) = (spare, tiles);
        if (tiles.Length != across * down) tiles = new bool[across * down];
        else Array.Clear(tiles);
    }

    /// <summary>
    /// Asks for the tiles of a part of the view, in fractions of it (0 .. 1).
    /// </summary>
    internal void Cover(Rect2 part)
    {
        if (everywhere) return;
        // a pixel more on every side: a bilinear or a neighbour's sample
        int x0 = Math.Clamp((int)MathF.Floor(part.Position.X * size.X - 2) / Tile, 0, across - 1), x1 = Math.Clamp((int)(part.End.X * size.X + 2) / Tile, 0, across - 1);
        int y0 = Math.Clamp((int)MathF.Floor(part.Position.Y * size.Y - 2) / Tile, 0, down - 1), y1 = Math.Clamp((int)(part.End.Y * size.Y + 2) / Tile, 0, down - 1);
        for (int y = y0; y <= y1; y++) tiles.AsSpan(y * across + x0, x1 - x0 + 1).Fill(true);
    }

    /// <summary>
    /// The share of the view copied in the last frame drawn, for a report.
    /// </summary>
    public float Copied { get; private set; }

    public override void _RenderCallback(int effectCallbackType, RenderData renderData)
    {
        // Godot makes this object for every call: about 400 bytes, given back at once (performance.md §3.4)
        using var _ = renderData;
        var of = renderData.GetRenderSceneBuffers();
        if (of != buffers)
        {
            buffers?.Dispose();
            buffers = of as RenderSceneBuffersRD;
        }
        if (buffers is null || RenderingServer.GetRenderingDevice() is not { } rd) return;
        if (picture is not { } into || !into.Texture.IsValid || (samples == DepthSamples.Temporal && !into.Misses.IsValid)) return;
        var from = buffers.GetInternalSize();
        if (from.X <= 0 || from.Y <= 0) return;
        int msaa = buffers.GetMsaa3D() switch
        {
            RenderingServer.ViewportMsaa.Msaa2X => 2, RenderingServer.ViewportMsaa.Msaa4X => 4, RenderingServer.ViewportMsaa.Msaa8X => 8, _ => 0,
        };
        // a picture of one depth a pixel cannot show the samples: it takes the first
        var kind = (msaa, samples);
        if (shaders.Pipeline(rd, kind, into.Samples) is not { } pipeline) return;
        // (the overload without the second argument is Godot's old one: with MSAA it gives the texture of the samples)
        var depth = buffers.GetDepthLayer(0, msaa > 0);
        // the set goes with the textures it names: Godot frees it when one of them is freed
        if (depth != setDepth || into.Texture != setPicture || kind != setKind || !rd.UniformSetIsValid(set))
        {
            if (rd.UniformSetIsValid(set)) rd.FreeRid(set);
            using var source = new RDUniform { UniformType = RenderingDevice.UniformType.SamplerWithTexture, Binding = 0 };
            source.AddId(shaders.Sampler);
            source.AddId(depth);
            using var target = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = 1 };
            target.AddId(into.Texture);
            if (samples == DepthSamples.Temporal)
            {
                using var misses = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = 2 };
                misses.AddId(into.Misses);
                set = rd.UniformSetCreate([source, target, misses], pipeline.Shader, 0);
            }
            else set = rd.UniformSetCreate([source, target], pipeline.Shader, 0);
            (setDepth, setPicture, setKind) = (depth, into.Texture, kind);
        }
        int count = across * down;
        if (takes.Length != count) takes = new int[count];
        var p = new Params { Origin = origin, Size = size, Scene = from };
        if (samples == DepthSamples.Temporal) Temporal(renderData, ref p, msaa);
        else
            for (int t = 0; t < count; t++) takes[t] = everywhere || tiles[t] ? 15 : 0;
        long list = rd.ComputeListBegin();
        rd.ComputeListBindComputePipeline(list, pipeline.Pipeline);
        rd.ComputeListBindUniformSet(list, set, 0);
        Copied = Dispatch(rd, list, ref p) / (float)Math.Max(1, count);
        rd.ComputeListEnd();
    }

    // Which channels of which tiles this frame has a better sample for than the picture holds, 16 for a tile that is read and
    // keeps all it has. Every pixel of a tile has the same: the frame is shifted as a whole.
    void Temporal(RenderData renderData, ref Params p, int msaa)
    {
        using var data = renderData.GetRenderSceneData();
        var view = new Projection(data.GetCamTransform());
        var projection = data.GetCamProjection();
        // The frame's shift is added to clip.xy times clip.w (RenderSceneDataRD::get_cam_projection), so a camera's straight
        // projection has it, negative, in its third column; y points down there, as in the picture. A pixel shows the scene at
        // its centre less the shift.
        var shift = new Vector2(-projection.Z.X, -projection.Z.Y);
        var at = -shift * (Vector2)p.Scene / 2 + FirstSample(msaa);
        (projection.Z.X, projection.Z.Y) = (0, 0);
        Span<Vector2I> beside = stackalloc Vector2I[4];
        Span<float> off = stackalloc float[4];
        for (int c = 0; c < 4; c++)
        {
            var quarter = new Vector2((c & 1) != 0 ? 0.25f : -0.25f, (c & 2) != 0 ? 0.25f : -0.25f);
            beside[c] = (Vector2I)(quarter - at).Round();
            off[c] = ((Vector2)beside[c] + at - quarter).Length();
        }
        (p.At0, p.At1, p.At2, p.At3) = (beside[0], beside[1], beside[2], beside[3]);
        int count = across * down;
        if (held.Length != count * 4)
        {
            held = new float[count * 4];
            age = new int[count * 4];
            heldFor = default;
        }
        // another view, or another picture: nothing held is of use
        if (heldFor != (origin, p.Scene, samples) || view != heldView || projection != heldProjection) Array.Fill(held, float.MaxValue);
        (heldFor, heldView, heldProjection) = ((origin, p.Scene, samples), view, projection);
        for (int t = 0; t < count; t++)
        {
            var best = held.AsSpan(t * 4, 4);
            if (!everywhere && !tiles[t])
            {
                best.Fill(float.MaxValue);
                takes[t] = 0;
                continue;
            }
            int take = 0;
            for (int c = 0; c < 4; c++)
            {
                ref int old = ref age[t * 4 + c];
                if (off[c] > best[c] + 1e-4f && ++old < OldestHeld) continue;
                best[c] = off[c];
                old = 0;
                take |= 1 << c;
            }
            // (a tile that keeps all it holds is still looked at: something may have moved)
            takes[t] = take | 16;
        }
    }

    // the tiles that do the same, in rectangles; returns how many tiles they are
    int Dispatch(RenderingDevice rd, long list, ref Params p)
    {
        int copied = 0;
        for (int y = 0; y < down; y++)
            for (int x = 0; x < across; x++)
            {
                int take = takes[y * across + x];
                if (take == 0) continue;
                int x1 = x + 1, y1 = y + 1;
                while (x1 < across && takes[y * across + x1] == take) x1++;
                while (y1 < down && Same(y1)) y1++;
                for (int row = y; row < y1; row++) Array.Clear(takes, row * across + x, x1 - x);
                copied += (x1 - x) * (y1 - y);
                p.First = new Vector2I(x, y) * Tile;
                p.End = (new Vector2I(x1, y1) * Tile).Min(p.Size);
                p.Take = take & 15;
                rd.ComputeListSetPushConstant(list, MemoryMarshal.AsBytes(new ReadOnlySpan<Params>(in p)), (uint)Marshal.SizeOf<Params>());
                rd.ComputeListDispatch(list, (uint)(p.End.X - p.First.X + 7) / 8, (uint)(p.End.Y - p.First.Y + 7) / 8, 1);

                bool Same(int row)
                {
                    for (int i = x; i < x1; i++)
                        if (takes[row * across + i] != take) return false;
                    return true;
                }
            }
        return copied;
    }

    /// <summary>
    /// Gives the rendering device's objects back; the effect copies nothing any more.
    /// </summary>
    internal void Release()
    {
        Enabled = false;
        picture = null;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            if (RenderingServer.GetRenderingDevice() is { } rd && set.IsValid && rd.UniformSetIsValid(set)) rd.FreeRid(set);
            set = setDepth = setPicture = default;
            buffers?.Dispose();
            buffers = null;
        }));
    }
}

/// <summary>
/// A picture <see cref="SceneDepth"/> copies into, for one view or for several beside one another. Its size and what a pixel
/// holds are fixed; another view size takes another picture.
/// </summary>
internal sealed class DepthPicture
{
    /// <summary>
    /// The picture as shaders read it.
    /// </summary>
    public Texture2D View => view;

    public Vector2I Size { get; }

    /// <summary>
    /// Whether a pixel holds four depths.
    /// </summary>
    public bool Samples { get; }

    /// <summary>
    /// Whether it holds depths over several frames (<see cref="DepthSamples.Temporal"/>).
    /// </summary>
    public bool Holds { get; }

    /// <summary>
    /// The rendering device's texture, for the render thread; invalid once the picture is freed.
    /// </summary>
    internal Rid Texture { get; private set; }

    /// <summary>
    /// For how many frames each held depth has not been seen, eight bits a channel.
    /// </summary>
    internal Rid Misses { get; private set; }

    readonly Texture2Drd view = new();

    public DepthPicture(Vector2I size, bool four, bool holds = false)
    {
        (Size, Samples, Holds) = (size, four, holds);
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            if (RenderingServer.GetRenderingDevice() is not { } rd) return;
            using var format = new RDTextureFormat
            {
                Format = four ? RenderingDevice.DataFormat.R32G32B32A32Sfloat : RenderingDevice.DataFormat.R32Sfloat,
                Width = (uint)size.X, Height = (uint)size.Y,
                UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanCopyToBit,
            };
            using var whole = new RDTextureView();
            Texture = rd.TextureCreate(format, whole);
            // nothing is in front where nothing was copied
            rd.TextureClear(Texture, new Color(0, 0, 0, 0), 0, 1, 0, 1);
            if (!holds) return;
            format.Format = RenderingDevice.DataFormat.R32Uint;
            format.UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.CanCopyToBit;
            Misses = rd.TextureCreate(format, whole);
            rd.TextureClear(Misses, new Color(0, 0, 0, 0), 0, 1, 0, 1);
        }));
        // the texture is there from here on, whichever thread renders
        RenderingServer.ForceSync();
        view.TextureRdRid = Texture;
    }

    /// <summary>
    /// Gives the texture back, once nothing reads <see cref="View"/> any more.
    /// </summary>
    public void Free()
    {
        view.TextureRdRid = default;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            if (RenderingServer.GetRenderingDevice() is { } rd)
            {
                if (Texture.IsValid) rd.FreeRid(Texture);
                if (Misses.IsValid) rd.FreeRid(Misses);
            }
            Texture = Misses = default;
        }));
    }
}

/// <summary>
/// The compute shaders of <see cref="SceneDepth"/>, one per kind of depth, shared by the views of a display pass. The render
/// thread's.
/// </summary>
internal sealed class DepthShaders
{
    const string Copy = """
        layout(local_size_x = 8, local_size_y = 8) in;
        #ifdef SAMPLES
        layout(set = 0, binding = 0) uniform sampler2DMS depth;
        #else
        layout(set = 0, binding = 0) uniform sampler2D depth;
        #endif
        layout(FORMAT, set = 0, binding = 1) uniform restrict image2D copy;
        #ifdef HOLD
        layout(r32ui, set = 0, binding = 2) uniform restrict uimage2D misses;
        const uint PATIENCE = 4u;
        #endif
        layout(push_constant, std430) uniform Params {
            ivec2 first, end;      // the pixels copied
            ivec2 origin;          // of the view in the picture
            ivec2 size, scene;     // of the view in the picture and of its 3D scene, normally the same
            int take, unused;      // the channels taken from this frame, a bit each
            ivec2 at[4];           // the pixel each channel is nearest to in this frame, beside its own
        } p;

        ivec2 inside(ivec2 q) { return clamp(q, ivec2(0), p.scene - 1); }
        float depth_at(ivec2 q) { return texelFetch(depth, inside(q), 0).r; }

        void main() {
            ivec2 q = p.first + ivec2(gl_GlobalInvocationID.xy);
            if (any(greaterThanEqual(q, p.end))) return;
            ivec2 s = p.size == p.scene ? q : ivec2((vec2(q) + 0.5) * vec2(p.scene) / vec2(p.size));
            vec4 d;
        #if defined(HOLD)
            d = vec4(depth_at(s + p.at[0]), depth_at(s + p.at[1]), depth_at(s + p.at[2]), depth_at(s + p.at[3]));
            uint missed = 0u;
            if (p.take != 15) {
                vec4 held = imageLoad(copy, p.origin + q);
                uint before = imageLoad(misses, p.origin + q).r;
                // what this frame shows around the pixel: a held depth outside of it for some frames belongs to something that
                // moved on (one frame alone can miss what is thinner than a pixel)
                float lo = 1.0, hi = 0.0;
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++) {
                        float n = depth_at(s + ivec2(x, y));
                        lo = min(lo, n);
                        hi = max(hi, n);
                    }
                lo *= 0.98;
                hi *= 1.02;
                for (int c = 0; c < 4; c++) {
                    if ((p.take & (1 << c)) != 0) continue;
                    uint count = held[c] >= lo && held[c] <= hi ? 0u : (before >> (8 * c) & 255u) + 1u;
                    if (count >= PATIENCE) continue;
                    d[c] = held[c];
                    missed |= count << (8 * c);
                }
            }
            imageStore(misses, p.origin + q, uvec4(missed));
        #elif defined(SAMPLES)
            // a sample out of each quarter of the pixel, at Vulkan's standard places: left to right, top to bottom
        #if SAMPLES == 8
            const ivec4 which = ivec4(3, 7, 4, 6);
        #elif SAMPLES == 4
            const ivec4 which = ivec4(0, 1, 2, 3);
        #else
            const ivec4 which = ivec4(1, 0, 1, 0);
        #endif
            ivec2 i = inside(s);
            for (int c = 0; c < 4; c++) d[c] = texelFetch(depth, i, which[c]).r;
        #else
            d = vec4(depth_at(s));
        #endif
            imageStore(copy, p.origin + q, d);
        }
        """;

    readonly Dictionary<((int, DepthSamples), bool), (Rid Shader, Rid Pipeline)?> made = new();

    /// <summary>
    /// The sampler every copy reads with.
    /// </summary>
    public Rid Sampler { get; private set; }

    /// <summary>
    /// The copy from a depth of <paramref name="kind"/>'s MSAA samples (0: none) and way into a picture of four depths a pixel or
    /// one; null (reported once) when it does not compile.
    /// </summary>
    public (Rid Shader, Rid Pipeline)? Pipeline(RenderingDevice rd, (int Msaa, DepthSamples Way) kind, bool four)
    {
        if (made.TryGetValue((kind, four), out var known)) return known;
        if (!Sampler.IsValid)
        {
            using var nearest = new RDSamplerState();
            Sampler = rd.SamplerCreate(nearest);
        }
        string head = "#version 450\n#define FORMAT " + (four ? "rgba32f\n" : "r32f\n")
                      + (kind.Msaa > 0 ? $"#define SAMPLES {kind.Msaa}\n" : "") + (kind.Way == DepthSamples.Temporal ? "#define HOLD\n" : "");
        using var source = new RDShaderSource { Language = RenderingDevice.ShaderLanguage.Glsl, SourceCompute = head + Copy };
        using var code = rd.ShaderCompileSpirVFromSource(source);
        if (code.CompileErrorCompute is { Length: > 0 } error)
        {
            GD.PrintErr($"scene depth: {error}");
            return made[(kind, four)] = null;
        }
        var shader = rd.ShaderCreateFromSpirV(code);
        return made[(kind, four)] = (shader, rd.ComputePipelineCreate(shader));
    }

    /// <summary>
    /// Gives them back, after the effects that use them.
    /// </summary>
    public void Free() => RenderingServer.CallOnRenderThread(Callable.From(() =>
    {
        if (RenderingServer.GetRenderingDevice() is not { } rd) return;
        // (a pipeline goes with its shader)
        foreach (var m in made.Values)
            if (m is { } one) rd.FreeRid(one.Shader);
        if (Sampler.IsValid) rd.FreeRid(Sampler);
        made.Clear();
        Sampler = default;
    }));
}
