using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Previews;

/// <summary>
/// One model shown on the map without being on it (docs/remake/renderer.md §12 "Previews"): what an action would put down, before it
/// does (the map editor's ghost object). It is drawn by the kind's own visuals and shaders, as the thing itself will be, with a tint
/// of its own (<see cref="ModelTint"/>), and lies in no layer: no picking, no visibility regions, no ground occlusion, not in the
/// minimap's overview.
/// <code><![CDATA[
/// using var preview = new MapObjectPreview(renderer, map, "oak_01") { Tint = new Color(1, 0.2f, 0.1f, 0.6f) };
/// preview.ShowAt(vertex);
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4.1")]
public abstract class ModelPreview : IDisposable
{
    readonly MapRenderer renderer;

    /// <summary>
    /// A preview on a renderer's map; freed at the latest when the renderer leaves the tree (at the game's end nobody else frees it).
    /// </summary>
    protected ModelPreview(MapRenderer renderer)
    {
        this.renderer = renderer;
        renderer.TreeExiting += Dispose;
    }

    /// <summary>
    /// The renderer whose map it is shown on.
    /// </summary>
    protected MapRenderer Renderer => renderer;

    /// <summary>
    /// The tint over the model's texture; none at first.
    /// </summary>
    public abstract Color Tint { get; set; }

    /// <summary>
    /// Shows the model where the thing would stand at a vertex, or moves it there; false when it cannot be drawn.
    /// </summary>
    public abstract bool ShowAt(FinePos vertex);

    /// <summary>
    /// Takes the model off the picture until the next <see cref="ShowAt"/>.
    /// </summary>
    public abstract void Hide();

    /// <summary>
    /// Takes the model off and frees what was made for it.
    /// </summary>
    public virtual void Dispose()
    {
        if (GodotObject.IsInstanceValid(renderer)) renderer.TreeExiting -= Dispose;
        Hide();
    }
}

/// <summary>
/// A landscape element of <c>map_objects.xml</c> (a deposit, a doodad, a cave, a chest) as a preview: standing as the next object
/// placed will, with the turn and the scales of its draws (<see cref="ObjectLayer.NextAt"/>).
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class MapObjectPreview : ModelPreview
{
    static readonly ObjectId Id = new(-1);

    readonly ObjectVisuals visuals;
    readonly string element;
    ObjectBatch? batch;
    Transform3D shown;

    /// <param name="renderer">the map's renderer</param>
    /// <param name="map">the map it shows</param>
    /// <param name="element">the element's name</param>
    public MapObjectPreview(MapRenderer renderer, MapData map, string element) : base(renderer)
    {
        this.element = element;
        var rc = renderer.Context;
        visuals = new ObjectVisuals(rc, map.Settings, ShaderMap.Of(rc), MapObjectVisuals.Of(rc), renderer.Settings.BlendedFoliage,
            renderer.Settings.Reflections);
    }

    public override Color Tint { get => visuals.Tint; set => visuals.Tint = value; }

    /// <summary>
    /// The visual, or null when the element has none.
    /// </summary>
    public ObjectVisual? Visual => visuals.Get(element);

    /// <summary>
    /// How it stands now, or null while it is hidden.
    /// </summary>
    public Transform3D? Transform => batch is null ? null : shown;

    public override bool ShowAt(FinePos vertex)
    {
        if (Renderer.Layer<ObjectLayer>()?.NextAt(element, vertex) is not { } at || Visual is not { } visual)
        {
            Hide();
            return false;
        }
        if (batch is not null && at == shown) return true;
        // made anew at every place: a batch's box only grows
        Hide();
        shown = at;
        batch = new ObjectBatch(visual, (0, 0), shadowOnly: false) { InOverview = false };
        batch.Add(Id, at, Colors.White, new Color(1, 0, 0, 0));
        batch.Flush(Renderer.GetWorld3D().Scenario);
        return true;
    }

    public override void Hide()
    {
        batch?.Free();
        batch = null;
    }

    public override void Dispose()
    {
        base.Dispose();
        visuals.Free();
    }
}

/// <summary>
/// A character (an animal, a ship) as a preview, in one clip: its first level of detail at a vertex, on the ground or on the water.
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class CharacterPreview : ModelPreview
{
    const long Id = 1;

    readonly MapData map;
    readonly CharacterVisual? visual;
    readonly CharacterLook? look;
    CharacterBatch? batch;
    Transform3D shown;
    Color tint = ModelTint.None;

    /// <param name="renderer">the map's renderer</param>
    /// <param name="map">the map it shows</param>
    /// <param name="family">the character's family (<see cref="CharacterFamily"/>)</param>
    /// <param name="type">its type in the family</param>
    public CharacterPreview(MapRenderer renderer, MapData map, string family, string type) : base(renderer)
    {
        this.map = map;
        visual = CharacterLibrary.Of(renderer.Context).Get(family, type);
        look = visual is null ? null : CharacterLibrary.Copy(visual.Look);
    }

    /// <summary>
    /// The clip it plays, by its name in the type's animations.
    /// </summary>
    public string Clip { get; init; } = "";

    /// <summary>
    /// Its turn as a character's heading (<see cref="CharacterPose.Heading"/>).
    /// </summary>
    public float Heading { get; init; }

    /// <summary>
    /// The owner's colour index (<see cref="CharacterInstance"/>), -1 for none.
    /// </summary>
    public int Colour { get; init; } = -1;

    /// <summary>
    /// On the water's surface where the ground lies below it (ships).
    /// </summary>
    public bool OnWater { get; init; }

    /// <summary>
    /// Its instance value (<see cref="CharacterInstance.Custom"/>): 1 for a ship at rest.
    /// </summary>
    public float Value { get; init; }

    public override Color Tint
    {
        get => tint;
        set
        {
            if (tint == value) return;
            tint = value;
            if (look is not null) ModelTint.Set(look.Materials, value);
        }
    }

    public override bool ShowAt(FinePos vertex)
    {
        if (visual is null || look is null) return false;
        var at = map.Geometry.Vertex(vertex.X, vertex.Y);
        if (OnWater) at.Y = Mathf.Max(at.Y, map.Geometry.WaterY);
        var transform = new Transform3D(new Basis(Vector3.Up, -Heading).Scaled(Vector3.One * look.Scale), at);
        if (batch is not null && transform == shown) return true;
        Hide();
        shown = transform;
        batch = new CharacterBatch(look, look.Meshes[0], 0, (0, 0));
        batch.Add(Id, transform, CharacterInstance.Colour(Colour, null, 1), CharacterInstance.Custom(visual.ClipOf(Clip), false, 0, Value));
        batch.Grow(transform * look.Bounds);
        batch.Flush(Renderer.GetWorld3D().Scenario);
        return true;
    }

    public override void Hide()
    {
        batch?.Free();
        batch = null;
    }
}

/// <summary>
/// A finished building as a preview: its parts at rest, turned as its descriptor says, at the cell of a vertex, with a visual and
/// materials of its own.
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class BuildingPreview : ModelPreview
{
    readonly MapData map;
    readonly BuildingVisual? visual;
    Node3D? node;
    Color tint = ModelTint.None;

    /// <param name="renderer">the map's renderer</param>
    /// <param name="map">the map it shows</param>
    /// <param name="type">the registry key of the building type</param>
    /// <param name="tribe">the registry key of the tribe it is drawn for</param>
    public BuildingPreview(MapRenderer renderer, MapData map, string type, string tribe) : base(renderer)
    {
        this.map = map;
        var rc = renderer.Context;
        if (renderer.Layer<BuildingLayer>()?.DescriptorOf(type, tribe) is { } name)
            visual = new BuildingVisuals(rc, BuildingDescriptors.Of(rc), BuildingLooks.Of(rc), animationSpeed: 1).Get(name);
    }

    public override Color Tint
    {
        get => tint;
        set
        {
            if (tint == value) return;
            tint = value;
            if (visual is not null) ModelTint.Set(visual.Parts.SelectMany(p => p.WholeWith(0)), value);
        }
    }

    public override bool ShowAt(FinePos vertex)
    {
        if (visual is null) return false;
        if (node is null)
        {
            node = new Node3D { Name = "Building preview" };
            Renderer.AddChild(node);
            _ = new BuildingParts(visual, node);
        }
        var cell = HexGrid.NearestCell(vertex, map.Map.Width, map.Map.Height);
        node.Transform = new Transform3D(new Basis(Vector3.Up, -Mathf.DegToRad(visual.Descriptor.Heading)), map.Geometry.CellCenter(cell));
        node.Visible = true;
        return true;
    }

    public override void Hide()
    {
        if (GodotObject.IsInstanceValid(node)) node.Visible = false;
    }

    public override void Dispose()
    {
        base.Dispose();
        // with the renderer's other nodes when that is on its way out
        if (GodotObject.IsInstanceValid(node)) node.QueueFree();
        node = null;
    }
}
