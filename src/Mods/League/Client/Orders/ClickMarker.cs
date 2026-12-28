using Core.Game.Rendering;
using Core.Game.Rendering.Selection;
using Godot;
using League.Client.Feel;

namespace League.Client.Orders;

/// <summary>
/// What a click ordered, shown where it was for half a second: a move as green arrows that point at the cell and close in on it, an
/// attack-move as orange ones with a ring, an attack as a red ring that closes around the unit or building it is aimed at.
/// </summary>
sealed partial class ClickMarker : Node3D
{
    /// <summary>
    /// The kinds of order.
    /// </summary>
    public enum Kind { Move, AttackMove, Attack }

    const float Seconds = 0.5f;

    const int Arrows = 4;

    static readonly Color Move = new(0.35f, 1f, 0.35f), AttackMove = new(1f, 0.55f, 0.1f), Attack = new(1f, 0.16f, 0.1f);

    readonly StandardMaterial3D material = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, NoDepthTest = true, DisableFog = true,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };
    readonly MeshInstance3D[] arrows = new MeshInstance3D[Arrows];
    readonly GroundRing ring = null!;
    // a third of a cell's width in the world
    readonly float unit = 1f;
    Kind kind;
    float left, radius;
    Vector3 middle;
    Color colour;

    public ClickMarker() { }

    public ClickMarker(MatchContext c)
    {
        Name = "ClickMarker";
        TopLevel = true;
        unit = 1.3f * c.Geometry.StepX;
        AddChild(ring = new GroundRing(c.Render, "Ring") { Ground = c.Geometry });
        // an arrow head that points along -z, notched at its back
        var head = new ArrayMesh();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[] { new(0, 0, 0), new(0.3f, 0, 0.55f), new(0, 0, 0.36f), new(0, 0, 0), new(0, 0, 0.36f), new(-0.3f, 0, 0.55f) };
        head.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        for (int i = 0; i < Arrows; i++)
        {
            arrows[i] = new MeshInstance3D { Mesh = head, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(arrows[i]);
        }
        Visible = false;
    }

    /// <summary>
    /// An order given at a point of the ground; <paramref name="around"/> the radius of what it is aimed at, 0 for a cell.
    /// </summary>
    public void Show(Vector3 at, Kind of, float around = 0f)
    {
        (kind, left, middle, radius) = (of, Seconds, at, around > 0 ? around : unit);
        colour = of switch { Kind.Move => Move, Kind.AttackMove => AttackMove, _ => Attack };
        foreach (var a in arrows) a.Visible = of != Kind.Attack;
        Visible = true;
        SetProcess(true);
        Draw();
    }

    public override void _Process(double delta)
    {
        left -= (float)delta;
        Draw();
    }

    void Draw()
    {
        if (left <= 0)
        {
            Visible = false;
            SetProcess(false);
            return;
        }
        float part = left / Seconds, alpha = Math.Min(1f, 2f * part);
        material.AlbedoColor = colour with { A = alpha };
        // fast at first, then slowly onto the point
        float out_ = part * part;
        if (kind == Kind.Move) ring.Visible = false;
        else ring.Draw(middle, radius * (kind == Kind.Attack ? 1f + 0.9f * out_ : 0.45f + 0.9f * out_), 0.12f * unit, colour with { A = alpha });
        if (kind == Kind.Attack) return;
        for (int i = 0; i < Arrows; i++)
        {
            var turned = new Basis(Vector3.Up, Mathf.Tau * i / Arrows + Mathf.Pi / 4f);
            arrows[i].GlobalTransform = new Transform3D(turned.Scaled(new Vector3(unit, unit, unit)), middle + new Vector3(0, 0.1f, 0) + turned.Z * unit * (0.15f + 1.1f * out_));
        }
    }
}
