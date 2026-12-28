using Core.Game.Rendering;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;

namespace League.Client;

/// <summary>
/// The life bars over every lane unit, tower and headquarters: one MultiMesh of quads whose shader
/// (<c>shaders/league/life_bar.gdshader</c>) keeps them at a size in pixels and draws frame, life and mark. A frame writes one
/// buffer of <see cref="Floats"/> floats a bar and no node is made for a unit, so a lane full of soldiers costs one draw call. A
/// unit the fog hides or the camera does not see has no bar, and a soldier who is unhurt none either: a bar on the lane is somebody in a
/// fight. What a hit took stays in the bar as a pale piece that shrinks away, the one the own hero attacks has a red frame, and a
/// hero's bar is ruled in hundreds of life.
/// </summary>
public sealed partial class LifeBars : MultiMeshInstance3D
{
    /// <summary>
    /// The shader; a mod replaces the bars' look by shipping the file.
    /// </summary>
    public const string ShaderPath = "shaders/league/life_bar.gdshader";

    /// <summary>
    /// The floats of a bar in the buffer: its transform's twelve (the place, on the diagonal its size in pixels and the lines it is
    /// ruled in), its colour's four and four of its own (the life's share, the mark, the frame, the share it had before the last hits).
    /// </summary>
    public const int Floats = 20;

    /// <summary>
    /// The bars' sizes in pixels (of a window 900 high).
    /// </summary>
    static readonly Vector2 Soldier = new(26, 5), Hero = new(82, 11), Building = new(120, 12);

    // the life between two lines of a hero's bar; the share of its bar a lost piece shrinks by in a second
    const float Ruled = 100f, ShrinkPerSecond = 0.7f;

    readonly LeagueScreen screen = null!;
    readonly Color[] colours = new Color[LeagueNames.Teams];
    // the share each hurt unit or building showed last, running after its life
    readonly Dictionary<EntityId, float> shares = new();
    float[] buffer = new float[64 * Floats];
    int count;

    public LifeBars() { }

    internal LifeBars(LeagueScreen screen)
    {
        this.screen = screen;
        Name = "LeagueLifeBars";
        CastShadow = ShadowCastingSetting.Off;
        // the quads are placed by the shader: never culled as a whole
        CustomAabb = new Aabb(new Vector3(-10000, -1000, -10000), new Vector3(20000, 2000, 20000));
        var c = screen.Match;
        for (int team = 0; team < colours.Length; team++) colours[team] = c.Colours.Of(team);
        try
        {
            MaterialOverride = new ShaderMaterial { Shader = c.Render.Assets.Load<Shader>(ShaderPath, AssetKinds.Shader), RenderPriority = 100 };
        }
        catch (AssetLoadException e)
        {
            GD.PrintErr($"league: {ShaderPath}: {e.Message}: no life bars");
            Visible = false;
        }
        Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = new QuadMesh { Size = Vector2.One },
            InstanceCount = buffer.Length / Floats, VisibleInstanceCount = 0,
        };
    }

    /// <summary>
    /// Writes the bars of this frame, <paramref name="seconds"/> of the game's time after the last.
    /// </summary>
    [HotPath]
    public void Draw(int tick, float seconds)
    {
        if (!Visible) return;
        count = 0;
        var c = screen.Match;
        var target = screen.Feel?.Aim?.Target ?? EntityId.None;
        if (c.Renderer.Services.Get<ICharacterPlaces>() is { } places)
            foreach (var unit in screen.State.Units)
            {
                // the hero's own frame, the red one of whom he attacks
                float frame = unit.Id == target ? 2f : unit.Hero && unit.Team == c.Local ? 1f : 0f;
                bool affected = unit.AffectedUntil > tick;
                if (!unit.Hero && !affected && frame == 0f && unit.Share >= 1f) continue;
                if (!places.TryHead(unit.Id.Value, out var top)) continue;
                if (unit.Hero) Add(top + new Vector3(0, screen.HatOf(unit.Team), 0), Hero, unit.Team, unit.Share, Behind(unit.Id, unit.Share, seconds), affected, frame, unit.MaxLife / Ruled);
                else Add(top, Soldier, unit.Team, unit.Share, Behind(unit.Id, unit.Share, seconds), affected, frame, 0f);
            }
        if (c.Renderer.Services.Get<IBuildingPlaces>() is { } buildings)
            foreach (var b in screen.Lane.Buildings)
                if (b.Id.IsValid && b.MaxLife > 0 && Seen.Bounds(buildings, b.Id) is { } box)
                {
                    float share = (float)b.Life / b.MaxLife;
                    Add(box.GetCenter() with { Y = box.End.Y + 0.4f }, Building, b.Team, share, Behind(b.Id, share, seconds), false, b.Id == target ? 2f : 0f, 0f);
                }
        if (Multimesh.InstanceCount * Floats != buffer.Length) Multimesh.InstanceCount = buffer.Length / Floats;
        Multimesh.VisibleInstanceCount = count;
        if (count > 0) RenderingServer.MultimeshSetBuffer(Multimesh.GetRid(), buffer);
    }

    /// <summary>
    /// What a match had before its screen came (a loaded one): the bars begin with the life there is, without a lost piece.
    /// </summary>
    public void Know(LaneStanding standing)
    {
        foreach (var u in standing.Units)
            if (u.MaxLife > 0) shares[u.Id] = (float)u.Life / u.MaxLife;
        foreach (var b in standing.Lane.Buildings)
            if (b.MaxLife > 0) shares[b.Id] = (float)b.Life / b.MaxLife;
    }

    /// <summary>
    /// A unit that is gone: what its bar showed is forgotten.
    /// </summary>
    public void Forget(EntityId id) => shares.Remove(id);

    // the share a bar showed before the last hits, which runs after the life it has now
    float Behind(EntityId id, float share, float seconds)
    {
        float shown = shares.GetValueOrDefault(id, 1f);
        shown = shown <= share ? share : Math.Max(share, shown - ShrinkPerSecond * seconds);
        shares[id] = shown;
        return shown;
    }

    void Add(Vector3 at, Vector2 size, int team, float share, float behind, bool marked, float frame, float lines)
    {
        if (count * Floats == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
        var b = buffer.AsSpan(count++ * Floats, Floats);
        b.Clear();
        (b[0], b[5], b[10]) = (size.X, size.Y, Math.Max(1f, lines));
        (b[3], b[7], b[11]) = (at.X, at.Y, at.Z);
        var colour = colours[team is >= 0 and < LeagueNames.Teams ? team : 0];
        (b[12], b[13], b[14], b[15]) = (colour.R, colour.G, colour.B, 1f);
        (b[16], b[17], b[18], b[19]) = (share, marked ? 1f : 0f, frame, behind);
    }
}
