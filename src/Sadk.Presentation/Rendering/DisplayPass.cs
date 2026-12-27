using Godot;
using Sadk.Engine;
using Sadk.Presentation.Simulation;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The display pass (docs/remake/renderer.md §16.2): draws blended layers of the 3D world the way the original's Direct3D 9 does,
/// on the finished picture's 8-bit display values. The original adds and mixes on its back buffer, so ten faint flames add up to
/// white; Godot's transparent pass blends linear light, where the same ten stay dark and coloured, and no shader can correct a
/// layer for the ones under it. After the 3D scene, its tone mapping and its anti-aliasing, Godot draws the viewport's 2D canvases
/// into the same 8-bit target with the hardware's plain blending: this is the lowest of them, under the whole interface.
/// <para>
/// What is drawn here is an item (<see cref="Add"/>): a mesh drawn at many places with a <c>canvas_item</c> shader that includes
/// <c>shaders/sadk/display.gdshaderinc</c>, which projects world points through the view's camera and hides what lies behind the
/// scene (<see cref="SceneDepth"/>). Items are drawn in their order, the instances of one in theirs; every draw is one blend,
/// rounded and limited to 0..1 as the original's. A shader has <c>blend_premul_alpha</c> and hands over its colour times its
/// alpha: with alpha 0 that adds (One / One), with alpha a it mixes (SrcAlpha / InvSrcAlpha), so one draw can hold both.
/// </para>
/// <para>
/// Every view of the world has the pass: the main one, the mirror (<see cref="MirrorView"/>), and any other viewport that shows
/// the renderer's world through a camera of its own (<see cref="Attach"/>: the selection's picture, the info boxes').
/// </para>
/// <para>
/// Without a rendering device (the Compatibility renderer) there is no depth to read and <see cref="Supported"/> is false: that
/// renderer's 3D pass blends display values itself, so the layers stay in it.
/// </para>
/// <code><![CDATA[
/// // a layer's Show: a glow of its own, one instance per place, over the scene and under the particles
/// if (renderer.Display is { } display) item = display.Add(mesh, material.GetRid(), order: 500, RenderLayers.Objects);
/// // its Frame, or whenever its places change: sixteen floats an instance, or eight (DisplayItem)
/// item.Set(floats, count);
/// item.Cover(boxes);           // where they are, so only that part of the depth is copied
/// ]]></code>
/// </summary>
public sealed partial class DisplayPass : CanvasLayer
{
    /// <summary>
    /// The canvas layer of the pass: below every layer of the interface (which start at 0).
    /// </summary>
    public const int BelowTheInterface = -100;

    /// <summary>
    /// Whether the running renderer has the pass.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public static bool Supported => supported ??= RenderingServer.GetRenderingDevice() is not null;

    static bool? supported;

    // The visibility layers of items that are not drawn in every view, above the twenty of RenderLayers: in the main view and
    // the mirror (whose layers they were tested against), in the main view alone, in one attached view
    const uint InMirror = 1u << 31, InMain = 1u << 30;
    internal const uint InOwnView = 1u << 29;

    readonly Camera3D camera = null!;
    readonly MirrorView mirror = null!;
    readonly DepthShaders shaders = new();
    readonly View main = null!, mirrored = null!;
    // the parent of every item of the shared canvas, hidden while there is nothing to draw
    readonly Rid root;
    readonly List<DisplayItem> items = new();
    readonly List<DisplayView> attached = new();
    // the items of Warm and the frames each is still drawn
    readonly List<(DisplayItem Item, int Left)> warm = new();
    // the attached views' depths beside one another, and their matrices, a row each (display.gdshaderinc)
    DepthPicture? others;
    int othersUsed;
    Image? rows;
    ImageTexture? rowsPicture;
    // pictures no view reads any more, and how many frames ago that was
    readonly List<(DepthPicture Picture, int Left)> retired = new();
    ViewportTexture? target;
    bool mirrorAttached, shown;
    Vector2 kinds = -Vector2.One;
    uint mainLayers, mirrorLayers;

    // the main view or the mirror's: a depth picture of its own, its matrices in globals
    sealed class View(SceneDepth depth, string global)
    {
        public readonly SceneDepth Depth = depth;
        public readonly string Global = global;
        public DepthPicture? Picture;
        public Vector2I Size;
        public DepthSamples Samples;
        // how the shader reads it (display_cover in display.gdshaderinc)
        public int Kind;
        public Projection ToClip;
    }

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public DisplayPass() { }

    public DisplayPass(Camera3D camera, MirrorView mirror)
    {
        this.camera = camera;
        this.mirror = mirror;
        Name = "DisplayPass";
        Layer = BelowTheInterface;
        root = NewRoot(GetCanvas());
        RenderingServer.CanvasItemSetVisible(root, false);
        mainLayers = camera.CullMask;
        mirrorLayers = mirror.Layers;
        main = new View(new SceneDepth(shaders), "sadk_display_depth");
        mirrored = new View(new SceneDepth(shaders), "sadk_display_mirror_depth");
        camera.Compositor = new Compositor { CompositorEffects = [main.Depth] };
        mirror.Compositor = new Compositor { CompositorEffects = [mirrored.Depth] };
    }

    static Rid NewRoot(Rid canvas)
    {
        var made = RenderingServer.CanvasItemCreate();
        RenderingServer.CanvasItemSetParent(made, canvas);
        RenderingServer.CanvasItemSetVisibilityLayer(made, uint.MaxValue);
        return made;
    }

    /// <summary>
    /// The items, in no order.
    /// </summary>
    public IReadOnlyList<DisplayItem> Items => items;

    /// <summary>
    /// The views attached beside the main one and the mirror.
    /// </summary>
    public IReadOnlyList<DisplayView> Views => attached;

    /// <summary>
    /// A new item: <paramref name="mesh"/> drawn with <paramref name="material"/> (a <c>canvas_item</c> shader's) once per
    /// instance, after the items of a lower <paramref name="order"/>, in the views whose camera draws one of
    /// <paramref name="layers"/> (<see cref="RenderLayers"/>), as an instance of the 3D scene is. What the main camera leaves out is
    /// left out of every view. It draws nothing until it has instances.
    /// </summary>
    /// <param name="mesh">the rendering server's mesh of 2D vertices</param>
    /// <param name="material">the material every instance is drawn with</param>
    /// <param name="order">the item's place: the base game's are <c>Core.Game.Rendering.DrawOrder</c>'s <c>Display…</c></param>
    /// <param name="layers">the render layers it belongs to</param>
    /// <param name="everyView">false for an item whose instances are sorted for the main camera: only the main view and the
    /// mirror draw it, and the owner gives each attached view an item of its own (<see cref="DisplayView.Add"/>)</param>
    /// <param name="stride">the floats of an instance, <see cref="DisplayItem.Stride"/> or
    /// <see cref="DisplayItem.PlainStride"/></param>
    [ModApi(Since = "0.4.1")]
    public DisplayItem Add(Rid mesh, Rid material, int order, uint layers, bool everyView = true, int stride = DisplayItem.Stride)
    {
        var item = new DisplayItem(items, root, mesh, material, order, layers, stride) { EveryView = everyView };
        Place(item);
        items.Add(item);
        return item;
    }

    /// <summary>
    /// Draws a mesh with a material for a few frames without anything to see (one instance whose floats are all zero, which a
    /// shader must take for nothing), so that the pipelines it needs are made while the world loads and not in the middle of
    /// play; <see cref="WorldRenderer.Preparing"/> waits for it. As <see cref="PipelineWarmup.Add"/> does for the 3D scene.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public void Warm(Rid mesh, Rid material, uint layers)
    {
        var item = Add(mesh, material, int.MinValue, layers);
        item.Set(new float[DisplayItem.Stride], 1);
        warm.Add((item, PipelineWarmup.Frames));
    }

    internal bool Warming => warm.Count > 0;

    /// <summary>
    /// The world is taken away, and the meshes with it: nothing is warmed up any more, and the pass, which has no frame without a
    /// world, looks once more what is left to draw.
    /// </summary>
    internal void ClearWarm()
    {
        foreach (var (item, _) in warm) item.Free();
        warm.Clear();
        due = true;
    }

    void Place(DisplayItem item)
    {
        item.Seen = (item.Layers & mainLayers) != 0;
        if (!item.EveryView) item.SetVisibilityLayer(InMain | ((item.Layers & mirrorLayers) != 0 ? InMirror : 0));
    }

    /// <summary>
    /// Gives another viewport that shows the renderer's world the pass (the same view again when it has one): its items are drawn
    /// over its 3D picture through <paramref name="view"/>, its current camera. The viewport draws when it is asked to
    /// (<see cref="DisplayView.Draw"/>), and goes with its node.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public DisplayView Attach(SubViewport viewport, Camera3D view)
    {
        foreach (var known in attached)
            if (known.Viewport == viewport) return known;
        // the lowest free number: it is the row of its matrices, and small in its canvas transform
        int number = 0;
        while (attached.Exists(v => v.Number == number)) number++;
        var made = new DisplayView(this, viewport, view, number, new SceneDepth(shaders));
        attached.Add(made);
        RenderingServer.ViewportAttachCanvas(made.Rid, GetCanvas());
        RenderingServer.ViewportSetCanvasStacking(made.Rid, GetCanvas(), BelowTheInterface, 0);
        RenderingServer.ViewportSetCanvasTransform(made.Rid, GetCanvas(), made.Canvas2D);
        return made;
    }

    internal void Detach(DisplayView view)
    {
        if (!attached.Remove(view)) return;
        RenderingServer.ViewportRemoveCanvas(view.Rid, GetCanvas());
        // its depth may have been a large one (a picture of the whole map): the views that are left take a new one
        if (others is not null && view.Picture == others)
        {
            RenderGlobals.Set("sadk_display_views_depth", default);
            retired.Add((others, 2));
            others = null;
        }
        view.Release();
    }

    /// <summary>
    /// Raised right before the pass is made ready for the picture, in Godot's <c>RenderingServer.frame_pre_draw</c>, after
    /// everything of the frame: the last moment for an item's instances. A layer that computes them on other threads starts there in
    /// its own frame and hands them over here. Also raised when the pass goes, so that nothing is still at work on its items.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public event Action? Finishing;

    // a frame of the world waits to be drawn, with this exposure
    bool due;
    float exposure;

    /// <summary>
    /// The frame begins, before the layers have theirs: which attached views it draws (<see cref="DisplayView.Drawing"/>).
    /// </summary>
    internal void Begin()
    {
        foreach (var v in attached) v.Begin(due);
    }

    /// <summary>
    /// The world has its frame, and the pass gets its own right before Godot draws. <paramref name="exposure"/> is the tone
    /// mapper's, which the layers did not pass through.
    /// </summary>
    internal void Frame(float exposure) => (due, this.exposure) = (true, exposure);

    void BeforeDraw()
    {
        if (!due) return;
        due = false;
        using (FrameProfile.Time("DisplayPass.Finishing")) Finishing?.Invoke();
        using (FrameProfile.Time("DisplayPass.Frame")) Frame();
    }

    // The frame's views, after the camera and the mirror have theirs: the shaders' view, projection, depth and exposure
    // (shaders/sadk/display.gdshaderinc).
    void Frame()
    {
        for (int i = retired.Count - 1; i >= 0; i--)
        {
            var (picture, left) = retired[i];
            if (left > 0) retired[i] = (picture, left - 1);
            else
            {
                picture.Free();
                retired.RemoveAt(i);
            }
        }
        for (int i = warm.Count - 1; i >= 0; i--)
        {
            var (item, left) = warm[i];
            if (left > 0) warm[i] = (item, left - 1);
            else
            {
                item.Free();
                warm.RemoveAt(i);
            }
        }
        if (mainLayers != camera.CullMask || mirrorLayers != mirror.Layers)
        {
            (mainLayers, mirrorLayers) = (camera.CullMask, mirror.Layers);
            foreach (var i in items) Place(i);
            if (mirrorAttached) RenderingServer.ViewportSetCanvasCullMask(mirror.GetViewportRid(), mirrorLayers | InMirror);
        }
        uint drawn = 0;
        foreach (var i in items)
        {
            if (i.Drawn) drawn |= i.Layers;
            i.Sighted = i.Boxes.IsEmpty;
        }
        bool any = (drawn & mainLayers) != 0;
        if (any)
        {
            RenderGlobals.Set("sadk_display_exposure", exposure);
            var view = new Projection(camera.GetCameraTransform().AffineInverse());
            var projection = camera.GetCameraProjection();
            RenderGlobals.Set("sadk_display_view", view);
            RenderGlobals.Set("sadk_display_proj", projection);
            main.ToClip = projection * view;
            target ??= camera.GetViewport().GetTexture();
            Prepare(main, new Vector2I(target.GetWidth(), target.GetHeight()), camera.GetViewport());
            Cover(main, mainLayers);
        }
        main.Depth.Enabled = any;
        Show(any);
        // (an item the main view leaves out is left out of the mirror as well)
        bool reflected = any && mirror.Draws && (drawn & mainLayers & mirror.Layers) != 0;
        if (reflected)
        {
            RenderGlobals.Set("sadk_display_mirror_view", mirror.View);
            RenderGlobals.Set("sadk_display_mirror_proj", mirror.Projection);
            mirrored.ToClip = mirror.Projection * mirror.View;
            Prepare(mirrored, mirror.Size, mirror);
            Cover(mirrored, mainLayers & mirror.Layers);
            ShowInMirror(true);
        }
        else if (!mirror.Keeps) ShowInMirror(false);
        mirrored.Depth.Enabled = reflected;
        if (kinds != new Vector2(main.Kind, mirrored.Kind)) RenderGlobals.Set("sadk_display_samples", kinds = new Vector2(main.Kind, mirrored.Kind));
        bool others = false;
        // every view's place first: a picture made anew for one of them has places for all, and those before it take theirs again
        for (int i = 0; i < attached.Count; i++)
            if (attached[i].Drawing && MakePlace(attached[i])) i = -1;
        foreach (var v in attached)
            if (v.Drawing)
            {
                Draw(v);
                others = true;
            }
        // an item out of every view costs nothing; an attached view, drawn once in a while, looks at all of them
        foreach (var i in items) i.InView = others || i.Sighted;
    }

    // the view's depth picture for the size and the anti-aliasing its viewport draws with in this frame
    void Prepare(View view, Vector2I screen, Viewport viewport)
    {
        // RendererViewport::_configure_3d_render_buffers; where it decides otherwise the copy scales
        float scale = viewport.Scaling3DScale;
        var size = scale is > 0.9999f and < 1.0001f ? screen
            : new Vector2I(Math.Clamp((int)(screen.X * scale), 1, 16384), Math.Clamp((int)(screen.Y * scale), 1, 16384));
        size = size.Max(Vector2I.One);
        var samples = viewport.UseTaa || viewport.Scaling3DMode is Viewport.Scaling3DModeEnum.Fsr2 or Viewport.Scaling3DModeEnum.MetalfxTemporal
            ? DepthSamples.Temporal : viewport.Msaa3D != Viewport.Msaa.Disabled ? DepthSamples.Four : DepthSamples.One;
        view.Kind = (samples == DepthSamples.One ? 0 : 2) + (size == screen ? 0 : 1);
        if (view.Picture is null || size != view.Size || samples != view.Samples)
        {
            bool four = samples != DepthSamples.One, holds = samples == DepthSamples.Temporal;
            if (view.Picture is not { } old || old.Size != size || old.Samples != four || old.Holds != holds)
            {
                if (view.Picture is { } gone) retired.Add((gone, 2));
                view.Picture = new DepthPicture(size, four, holds);
                RenderGlobals.Set(view.Global, view.Picture.View);
            }
            (view.Size, view.Samples) = (size, samples);
            view.Depth.Into(view.Picture, Vector2I.Zero, size, samples);
        }
    }

    // The parts of the depth the items of a view read, and which items it has in sight.
    void Cover(View view, uint layers)
    {
        bool whole = false;
        foreach (var i in items)
            if (i.Drawn && (i.Layers & layers) != 0 && i.Boxes.IsEmpty)
            {
                whole = true;
                break;
            }
        view.Depth.Begin(whole);
        foreach (var i in items)
        {
            if (!i.Drawn || (i.Layers & layers) == 0) continue;
            foreach (ref readonly var box in i.Boxes)
                if (OnScreen(view.ToClip, box) is { } part)
                {
                    i.Sighted = true;
                    if (whole) break;
                    view.Depth.Cover(part);
                }
        }
    }

    // the part of the picture a box takes, in fractions of it, y down; null outside of it, all of it for one that reaches
    // behind the eye
    static Rect2? OnScreen(in Projection toClip, in Aabb box)
    {
        Vector2 lo = new(float.MaxValue, float.MaxValue), hi = new(float.MinValue, float.MinValue);
        // a corner is the first one and the box's edges, each through the matrix once
        var at = toClip * new Vector4(box.Position.X, box.Position.Y, box.Position.Z, 1);
        Vector4 x = toClip.X * box.Size.X, y = toClip.Y * box.Size.Y, z = toClip.Z * box.Size.Z;
        int behind = 0;
        for (int i = 0; i < 8; i++)
        {
            var c = at;
            if ((i & 1) != 0) c += x;
            if ((i & 2) != 0) c += y;
            if ((i & 4) != 0) c += z;
            if (c.W < 0.01f)
            {
                behind++;
                continue;
            }
            var p = new Vector2(c.X, -c.Y) / c.W;
            lo = lo.Min(p);
            hi = hi.Max(p);
        }
        if (behind == 8) return null;
        if (behind > 0) return new Rect2(0, 0, 1, 1);
        (lo, hi) = ((lo + Vector2.One) / 2, (hi + Vector2.One) / 2);
        if (hi.X < 0 || hi.Y < 0 || lo.X > 1 || lo.Y > 1) return null;
        lo = lo.Max(Vector2.Zero);
        return new Rect2(lo, hi.Min(Vector2.One) - lo);
    }

    // An attached view's place in the depth picture the views share, side by side; a place is not given back before the picture
    // is made anew. True when it was, and the other views' places are in the old one.
    bool MakePlace(DisplayView v)
    {
        var size = v.Viewport.Size;
        if (size.X <= 0 || size.Y <= 0 || v.Size == size && v.Picture is not null && v.Picture == others) return false;
        bool anew = others is null || othersUsed + size.X > others.Size.X || size.Y > others.Size.Y;
        if (anew)
        {
            if (others is { } gone) retired.Add((gone, 2));
            int width = size.X, height = size.Y;
            foreach (var o in attached)
                if (o != v && o.Picture is not null)
                {
                    width += o.Size.X;
                    height = Math.Max(height, o.Size.Y);
                }
            others = new DepthPicture(new Vector2I(Math.Max(512, width), Math.Max(256, height)), true);
            othersUsed = 0;
            RenderGlobals.Set("sadk_display_views_depth", others.View);
        }
        v.Into(others!, new Vector2I(othersUsed, 0), size);
        othersUsed += size.X;
        return anew;
    }

    // an attached view's picture of this frame: its row of matrices and one drawing
    void Draw(DisplayView v)
    {
        var size = v.Viewport.Size;
        if (size.X <= 0 || size.Y <= 0) return;
        if (rows is null || rows.GetHeight() <= v.Number)
        {
            int height = Math.Max(4, rows is null ? 0 : rows.GetHeight() * 2);
            while (height <= v.Number) height *= 2;
            var larger = Image.CreateEmpty(10, height, false, Image.Format.Rgbaf);
            if (rows is not null) larger.BlitRect(rows, new Rect2I(0, 0, 10, rows.GetHeight()), Vector2I.Zero);
            rows = larger;
            rowsPicture = null;
        }
        var view = new Projection(v.Camera.GetCameraTransform().AffineInverse());
        var projection = v.Camera.GetCameraProjection();
        for (int c = 0; c < 4; c++)
        {
            rows.SetPixel(c, v.Number, Texel(view[c]));
            rows.SetPixel(4 + c, v.Number, Texel(projection[c]));
        }
        rows.SetPixel(8, v.Number, new Color(v.Origin.X, v.Origin.Y, size.X, size.Y));
        rows.SetPixel(9, v.Number, new Color((v.Camera.CullMask & RenderLayers.OverviewMarker) != 0 ? 1 : 0, 0, 0, 0));
        if (rowsPicture is null) RenderGlobals.Set("sadk_display_views", rowsPicture = ImageTexture.CreateFromImage(rows));
        else rowsPicture.Update(rows);
        v.Prepared(v.Camera.CullMask & mainLayers);
        Show(true);

        static Color Texel(Vector4 v) => new(v.X, v.Y, v.Z, v.W);
    }

    void Show(bool on)
    {
        if (on == shown) return;
        shown = on;
        RenderingServer.CanvasItemSetVisible(root, on);
    }

    // the mirror's picture gets the same canvas, under a transform that turns the x axis round: the shader tells the mirror by it
    // (display_index in display.gdshaderinc) and takes the picture's own coordinates, so the turn itself changes nothing
    void ShowInMirror(bool on)
    {
        if (on == mirrorAttached || !mirror.IsInsideTree()) return;
        mirrorAttached = on;
        var viewport = mirror.GetViewportRid();
        if (on)
        {
            RenderingServer.ViewportAttachCanvas(viewport, GetCanvas());
            RenderingServer.ViewportSetCanvasTransform(viewport, GetCanvas(), new Transform2D(-1, 0, 0, 1, 0, 0));
            RenderingServer.ViewportSetCanvasCullMask(viewport, mirrorLayers | InMirror);
        }
        else RenderingServer.ViewportRemoveCanvas(viewport, GetCanvas());
    }

    /// <summary>
    /// The share of the main view's and the mirror's depth that was copied for the last frame drawn, for a report.
    /// </summary>
    public (float Main, float Mirror) Copied => (main.Depth.Enabled ? main.Depth.Copied : 0, mirrored.Depth.Enabled ? mirrored.Depth.Copied : 0);

    // the passes in the tree, for Of
    static readonly List<DisplayPass> live = new();

    /// <summary>
    /// The display pass of the renderer that shows the world a node stands in; null without one.
    /// </summary>
    public static DisplayPass? Of(Node3D node)
    {
        var world = node.GetWorld3D();
        foreach (var pass in live)
            if (pass.camera.IsInsideTree() && pass.camera.GetWorld3D() == world) return pass;
        return null;
    }

    public override void _EnterTree()
    {
        live.Add(this);
        RenderingServer.FramePreDraw += BeforeDraw;
    }

    protected override void Dispose(bool disposing)
    {
        if (root.IsValid) RenderingServer.FreeRid(root);
        base.Dispose(disposing);
    }

    public override void _ExitTree()
    {
        live.Remove(this);
        RenderingServer.FramePreDraw -= BeforeDraw;
        due = false;
        Finishing?.Invoke();
        ShowInMirror(false);
        foreach (var v in attached.ToArray()) Detach(v);
        foreach (var i in items.ToArray()) i.Free();
        main.Depth.Release();
        mirrored.Depth.Release();
        // no global keeps a picture that goes
        foreach (var v in new[] { main, mirrored })
            if (v.Picture is { } picture)
            {
                RenderGlobals.Set(v.Global, default);
                picture.Free();
                v.Picture = null;
            }
        if (others is not null)
        {
            RenderGlobals.Set("sadk_display_views_depth", default);
            others.Free();
            others = null;
        }
        if (rowsPicture is not null) RenderGlobals.Set("sadk_display_views", default);
        rowsPicture = null;
        rows = null;
        foreach (var (picture, _) in retired) picture.Free();
        retired.Clear();
        shaders.Free();
        target = null;
        Show(false);
    }
}

/// <summary>
/// Another viewport that shows the renderer's world with the display pass over it (<see cref="DisplayPass.Attach"/>): the picture
/// of a selected object, of a target. It is drawn when <see cref="Draw"/> asks for it.
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class DisplayView
{
    readonly DisplayPass pass;
    readonly SceneDepth depth;
    readonly List<DisplayItem> items = new();
    Rid canvas, root;
    bool asked;

    internal DisplayView(DisplayPass pass, SubViewport viewport, Camera3D camera, int number, SceneDepth depth)
    {
        (this.pass, Viewport, Camera, Number, this.depth) = (pass, viewport, camera, number, depth);
        Rid = viewport.GetViewportRid();
        // a compositor of the camera's own keeps its effects
        var effects = camera.Compositor?.CompositorEffects ?? [];
        effects.Add(depth);
        camera.Compositor = new Compositor { CompositorEffects = effects };
        viewport.TreeExiting += Leave;
    }

    public SubViewport Viewport { get; }

    public Camera3D Camera { get; }

    /// <summary>
    /// Whether the frame being made draws the view: a layer whose instances are sorted for a camera fills the view's own items
    /// (<see cref="Add"/>) in this frame.
    /// </summary>
    public bool Drawing { get; private set; }

    /// <summary>
    /// Asks for one picture, drawn with the next frame, through the camera as it stands then. (The viewport's own
    /// <c>RenderTargetUpdateMode</c> stays with the pass, which sets it to <c>Once</c> when the view's depth is ready.)
    /// </summary>
    public void Draw() => asked = true;

    /// <summary>
    /// A new item of this view alone, drawn after the ones every view shares; otherwise as <see cref="DisplayPass.Add"/>'s.
    /// </summary>
    public DisplayItem Add(Rid mesh, Rid material, int order, int stride = DisplayItem.Stride)
    {
        if (!canvas.IsValid)
        {
            canvas = RenderingServer.CanvasCreate();
            root = RenderingServer.CanvasItemCreate();
            RenderingServer.CanvasItemSetParent(root, canvas);
            RenderingServer.CanvasItemSetVisibilityLayer(root, uint.MaxValue);
            RenderingServer.ViewportAttachCanvas(Rid, canvas);
            RenderingServer.ViewportSetCanvasStacking(Rid, canvas, DisplayPass.BelowTheInterface + 1, 0);
            RenderingServer.ViewportSetCanvasTransform(Rid, canvas, Canvas2D);
        }
        var item = new DisplayItem(items, root, mesh, material, order, DisplayPass.InOwnView, stride);
        items.Add(item);
        return item;
    }

    internal Rid Rid { get; }

    internal int Number { get; }

    // the shader tells the view by the canvas transform (display_index in display.gdshaderinc)
    internal Transform2D Canvas2D => new(1, 0, 0, -(Number + 1), 0, 0);

    internal DepthPicture? Picture { get; private set; }

    internal Vector2I Origin { get; private set; }

    internal Vector2I Size { get; private set; }

    // `kept`: the last frame was not drawn, and what it was to draw is still wanted
    internal void Begin(bool kept) => (Drawing, asked) = (asked || kept && Drawing, false);

    internal void Into(DepthPicture picture, Vector2I origin, Vector2I size)
    {
        (Picture, Origin, Size) = (picture, origin, size);
        depth.Into(picture, origin, size, Viewport.Msaa3D != Godot.Viewport.Msaa.Disabled ? DepthSamples.Four : DepthSamples.One);
        depth.Begin(true);
        depth.Enabled = true;
    }

    internal void Prepared(uint layers)
    {
        RenderingServer.ViewportSetCanvasCullMask(Rid, layers | DisplayPass.InOwnView);
        Viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    void Leave() => pass.Detach(this);

    internal void Release()
    {
        if (GodotObject.IsInstanceValid(Viewport)) Viewport.TreeExiting -= Leave;
        foreach (var i in items.ToArray()) i.Free();
        if (canvas.IsValid)
        {
            RenderingServer.ViewportRemoveCanvas(Rid, canvas);
            RenderingServer.FreeRid(root);
            RenderingServer.FreeRid(canvas);
        }
        canvas = root = default;
        Picture = null;
        depth.Release();
        if (GodotObject.IsInstanceValid(Camera) && Camera.Compositor is { } c)
        {
            var effects = c.CompositorEffects;
            effects.Remove(depth);
            Camera.Compositor = effects.Count == 0 ? null : new Compositor { CompositorEffects = effects };
        }
    }
}

/// <summary>
/// One item of the display pass (<see cref="DisplayPass.Add"/>): a mesh, a <c>canvas_item</c> material and the instances it is
/// drawn at, sixteen floats each: eight that reach the shader as the first two rows of <c>MODEL_MATRIX</c> as they are given
/// (its columns are <c>(f0, f4)</c>, <c>(f1, f5)</c>, <c>(f2, f6)</c>, <c>(f3, f7)</c>), four as <c>COLOR</c>, four as
/// <c>INSTANCE_CUSTOM</c>; or the first eight alone (<see cref="PlainStride"/>), half of the memory to send.
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class DisplayItem
{
    /// <summary>
    /// The floats of one instance.
    /// </summary>
    public const int Stride = 16;

    /// <summary>
    /// The floats of one instance without <c>COLOR</c> and <c>INSTANCE_CUSTOM</c>.
    /// </summary>
    public const int PlainStride = 8;

    // an item covers whatever its instances cover: Godot does not cull it by a rectangle
    static readonly Rect2 Everywhere = new(-1e7f, -1e7f, 2e7f, 2e7f);

    readonly List<DisplayItem> owner;
    readonly Rid item, multimesh;
    readonly int stride;
    // the multimesh's instances on the rendering device
    Rid buffer;
    int capacity, order, within, boxCount, count;
    Aabb[] boxes = [];
    bool visible = true, seen = true, inView = true, shown = true, freed;

    internal DisplayItem(List<DisplayItem> owner, Rid parent, Rid mesh, Rid material, int order, uint layers, int stride)
    {
        if (stride is not (Stride or PlainStride)) throw new ArgumentOutOfRangeException(nameof(stride));
        this.stride = stride;
        Layers = layers;
        this.owner = owner;
        this.order = order;
        multimesh = RenderingServer.MultimeshCreate();
        RenderingServer.MultimeshSetMesh(multimesh, mesh);
        // set once: Godot never works one out of the instances
        RenderingServer.MultimeshSetCustomAabb(multimesh, new Aabb(-Vector3.One, 2 * Vector3.One));
        item = RenderingServer.CanvasItemCreate();
        RenderingServer.CanvasItemSetParent(item, parent);
        RenderingServer.CanvasItemSetMaterial(item, material);
        SetPlace();
        RenderingServer.CanvasItemSetVisibilityLayer(item, layers);
        RenderingServer.CanvasItemSetCustomRect(item, true, Everywhere);
        RenderingServer.CanvasItemAddMultimesh(item, multimesh);
    }

    /// <summary>
    /// The instances drawn, the first ones of what was sent.
    /// </summary>
    public int Count
    {
        get => count;
        set
        {
            if (value == count) return;
            count = value;
            RenderingServer.MultimeshSetVisibleInstances(multimesh, value);
        }
    }

    /// <summary>
    /// Whether the item is shown (its owner's culling).
    /// </summary>
    public bool Visible
    {
        get => visible;
        set
        {
            visible = value;
            Show();
        }
    }

    /// <summary>
    /// The render layers the item belongs to (<see cref="RenderLayers"/>).
    /// </summary>
    public uint Layers { get; }

    internal bool EveryView { get; init; } = true;

    // whether the main camera draws one of its layers
    internal bool Seen
    {
        set
        {
            seen = value;
            Show();
        }
    }

    internal bool Sighted { get; set; }

    // whether one of its boxes is in a view this frame draws
    internal bool InView
    {
        set
        {
            inView = value;
            Show();
        }
    }

    void Show()
    {
        bool on = visible && seen && inView;
        if (on == shown) return;
        shown = on;
        RenderingServer.CanvasItemSetVisible(item, on);
    }

    internal void SetVisibilityLayer(uint layers) => RenderingServer.CanvasItemSetVisibilityLayer(item, layers);

    /// <summary>
    /// Its place among the pass's items: lower ones are drawn before. Within ±500,000; what lies farther out has no order.
    /// </summary>
    public int Order
    {
        get => order;
        set
        {
            if (value == order) return;
            order = value;
            SetPlace();
        }
    }

    /// <summary>
    /// Its place among the items of its <see cref="Order"/>, 0 to 4095, which otherwise have no order among them.
    /// </summary>
    internal int Within
    {
        set
        {
            within = Math.Min(value, Withins - 1);
            SetPlace();
        }
    }

    const int Withins = 4096;

    void SetPlace() => RenderingServer.CanvasItemSetDrawIndex(item, (int)Math.Clamp((long)order * Withins + within, int.MinValue, int.MaxValue));

    internal bool Drawn => visible && Count > 0;

    /// <summary>
    /// The parts of the world the item is drawn in (<see cref="Cover"/>); none: anywhere.
    /// </summary>
    internal ReadOnlySpan<Aabb> Boxes => boxes.AsSpan(0, boxCount);

    /// <summary>
    /// Draws the item with another material.
    /// </summary>
    public void SetMaterial(Rid material) => RenderingServer.CanvasItemSetMaterial(item, material);

    /// <summary>
    /// Says where in the world the instances are drawn, until it says something else: the scene's depth is copied only there, so
    /// what lies outside of the boxes is not hidden rightly. Without boxes the whole view's depth is copied.
    /// </summary>
    public void Cover(ReadOnlySpan<Aabb> drawnIn)
    {
        if (drawnIn.Length > boxes.Length) boxes = new Aabb[Math.Max(drawnIn.Length, boxes.Length * 2)];
        drawnIn.CopyTo(boxes);
        boxCount = drawnIn.Length;
    }

    /// <summary>
    /// Draws the first <paramref name="count"/> instances of <paramref name="instances"/>, whose length is the whole room
    /// (<see cref="Stride"/> floats each, or <see cref="PlainStride"/>); the rest is neither sent nor drawn. A room of another size
    /// is made anew, so it should change rarely. The next picture shows them, whatever its settings. The main thread's: instances
    /// that are computed on other threads are handed over in <see cref="DisplayPass.Finishing"/>.
    /// </summary>
    [HotPath]
    public void Set(ReadOnlySpan<float> instances, int count)
    {
        Reserve(instances.Length / stride);
        if (count > 0) Send(instances[..(count * stride)]);
        Count = count;
    }

    void Reserve(int room)
    {
        if (room == capacity) return;
        bool all = stride == Stride;
        RenderingServer.MultimeshAllocateData(multimesh, room, RenderingServer.MultimeshTransformFormat.Transform2D, all, all);
        capacity = room;
        // it stays the same one until the room changes: only Godot's own setters exchange it (Send)
        buffer = room > 0 ? RenderingServer.MultimeshGetBufferRdRid(multimesh) : default;
        // (a multimesh made anew draws all it has room for)
        count = -1;
    }

    // Written into the buffer itself, from its start, which is where a canvas reads the instances. MultimeshSetBuffer keeps those of
    // the picture before for the 3D pass while any viewport has motion vectors (TAA, FSR 2): it exchanges the buffer for one twice
    // as long, which an item that was drawn before never gets to see, and writes its two halves by turns, of which a canvas always
    // draws the first (Godot 4.7.2, MeshStorage::_multimesh_enable_motion_vectors, _multimesh_set_buffer; canvas.glsl).
    [HotPath]
    void Send(ReadOnlySpan<float> instances)
    {
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(instances);
        if (RenderingServer.IsOnRenderThread()) RenderingServer.GetRenderingDevice().BufferUpdate(buffer, 0, (uint)bytes.Length, bytes);
        else SendAcross(buffer, bytes.ToArray());
    }

    // with a render thread of its own (the project's thread model is Safe, where the main thread is the one that renders)
    static void SendAcross(Rid buffer, byte[] bytes) =>
        RenderingServer.CallOnRenderThread(Callable.From(() => RenderingServer.GetRenderingDevice().BufferUpdate(buffer, 0, (uint)bytes.Length, bytes)));

    /// <summary>
    /// Draws nothing until the next <see cref="Set"/>.
    /// </summary>
    public void Clear() => Count = 0;

    /// <summary>
    /// Takes the item away.
    /// </summary>
    public void Free()
    {
        // (the pass takes what is left away when it goes, before its owner may)
        if (freed) return;
        freed = true;
        owner.Remove(this);
        RenderingServer.FreeRid(item);
        RenderingServer.FreeRid(multimesh);
    }
}
