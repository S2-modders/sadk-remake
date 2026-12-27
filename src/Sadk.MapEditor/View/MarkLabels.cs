using Godot;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor;

/// <summary>
/// The labels of the marks and overlays, written on the finished picture where the renderer has a display pass
/// (docs/remake/renderer.md §16.2): the 3D scene, where a <see cref="Label3D"/> stands, lies under the additive sheets of the
/// map objects. They are drawn through the hills, which needs no depth, at the size and place the <see cref="Label3D"/> has,
/// with its font at the size it is seen in. One node per viewport that shows them: the editor's view, the picture of the map.
/// </summary>
public sealed partial class MarkLabels : CanvasLayer
{
    // over the display pass, under the interface
    const int AboveTheDisplay = DisplayPass.BelowTheInterface + 10;

    static readonly StringName Group = "core.mapeditor.mark_label";

    readonly Func<Camera3D?> camera = null!;
    readonly Node2D paper = new() { Name = "Paper" };
    readonly List<Label3D> labels = new();
    readonly List<(float Depth, Label3D Label)> order = new();
    readonly HashSet<ulong> hidden = new();
    // a label's text (and font) may be changed in place, which only a new string shows: looked at this often, in seconds
    const double TextsEvery = 0.25;

    bool treeChanged = true, drawn;
    int written;
    double wait;

    public MarkLabels() { }

    public MarkLabels(Func<Camera3D?> camera)
    {
        this.camera = camera;
        Name = "MarkLabels";
        Layer = AboveTheDisplay;
        // after the labels are laid out (OverlayLabelLayout)
        ProcessPriority = 1001;
        ProcessMode = ProcessModeEnum.Always;
        AddChild(paper);
        paper.Draw += Write;
    }

    /// <summary>
    /// Makes a label one of the marks': always seen, whatever lies before it.
    /// </summary>
    public static Label3D Mark(Label3D label)
    {
        label.AddToGroup(Group);
        return label;
    }

    public override void _EnterTree()
    {
        treeChanged = true;
        GetTree().TreeChanged += Invalidate;
    }

    public override void _ExitTree()
    {
        GetTree().TreeChanged -= Invalidate;
        labels.Clear();
        hidden.Clear();
    }

    void Invalidate() => treeChanged = true;

    public override void _Process(double delta)
    {
        if (treeChanged) Find();
        if (labels.Count == 0 && !drawn) return;
        // what is written stands until the view or a label is another
        int now = Look();
        wait -= delta;
        if (now == written && wait > 0) return;
        (written, wait) = (now, TextsEvery);
        paper.QueueRedraw();
    }

    // the view and all that Write asks of the labels but their texts and fonts, in one number
    int Look()
    {
        if (camera() is not { } view || !IsInstanceValid(view) || !view.IsInsideTree()) return 0;
        var look = new HashCode();
        look.Add(view.GlobalTransform);
        look.Add(view.GetCameraProjection());
        look.Add(view.GetViewport().GetVisibleRect());
        look.Add(view.CullMask);
        foreach (var label in labels)
        {
            bool seen = IsInstanceValid(label) && label.IsVisibleInTree();
            look.Add(seen);
            if (!seen) continue;
            look.Add(label.GlobalPosition);
            look.Add(HashCode.Combine(label.Layers, label.PixelSize, label.FixedSize, label.FontSize, label.OutlineSize, label.Modulate, label.OutlineModulate));
        }
        return look.ToHashCode();
    }

    void Find()
    {
        treeChanged = false;
        labels.Clear();
        foreach (var n in GetTree().GetNodesInGroup(Group))
            if (n is Label3D label)
            {
                labels.Add(label);
                if (hidden.Add(label.GetInstanceId())) RenderingServer.InstanceSetLayerMask(label.GetInstance(), 0);
            }
        hidden.RemoveWhere(id => !IsInstanceIdValid(id));
    }

    void Write()
    {
        drawn = false;
        if (camera() is not { } view || !IsInstanceValid(view) || !view.IsInsideTree()) return;
        var screen = view.GetViewport().GetVisibleRect();
        // the pixels of a unit that faces the camera, at a depth of 1 (or anywhere without perspective)
        var clip = view.GetCameraProjection();
        float unit = clip.Y.Y * screen.Size.Y / 2;
        bool perspective = clip.Z.W != 0;
        var (eye, ahead) = (view.GlobalPosition, -view.GlobalBasis.Z);
        order.Clear();
        foreach (var label in labels)
        {
            if (!IsInstanceValid(label) || !label.IsVisibleInTree() || (label.Layers & view.CullMask) == 0) continue;
            float depth = (label.GlobalPosition - eye).Dot(ahead);
            if (depth > view.Near) order.Add((depth, label));
        }
        order.Sort(static (a, b) => b.Depth.CompareTo(a.Depth));
        foreach (var (depth, label) in order)
        {
            float scale = label.PixelSize * unit / (perspective && !label.FixedSize ? depth : 1);
            int size = (int)MathF.Round(label.FontSize * scale), outline = (int)MathF.Ceiling(label.OutlineSize * scale);
            if (size < 1) continue;
            var font = label.Font ?? ThemeDB.FallbackFont;
            var text = label.Text;
            var box = font.GetStringSize(text, HorizontalAlignment.Left, -1, size);
            var at = view.UnprojectPosition(label.GlobalPosition) - box / 2;
            if (!screen.Grow(outline).Intersects(new Rect2(at, box))) continue;
            at.Y += font.GetAscent(size);
            drawn = true;
            if (outline > 0) paper.DrawStringOutline(font, at, text, HorizontalAlignment.Left, -1, size, outline, label.OutlineModulate);
            paper.DrawString(font, at, text, HorizontalAlignment.Left, -1, size, label.Modulate);
        }
    }
}
