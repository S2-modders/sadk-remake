using Core.Game.Rendering;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;

namespace League.Client.Feel;

/// <summary>
/// The spark where a building is hit (a unit lights up itself, <c>ICharacterStage.Flash</c>): one MultiMesh for all of them, written only
/// while one is seen
/// (<c>shaders/league/hit_spark.gdshader</c>).
/// </summary>
sealed partial class HitSparks : MultiMeshInstance3D
{
    /// <summary>
    /// The shader; a mod replaces the flashes' look by shipping the file.
    /// </summary>
    public const string ShaderPath = "shaders/league/hit_spark.gdshader";

    const float Seconds = 0.28f;

    // a transform's twelve floats, the colour's four, four of the flash's own
    const int Floats = 20;

    // more at once are not told apart: the oldest goes
    const int Most = 48;

    readonly record struct Spark(Vector3 At, float Size, Color Colour, float Turn, float Age);

    readonly List<Spark> sparks = new();
    readonly float[] buffer = new float[Most * Floats];
    uint made;

    public HitSparks() { }

    public HitSparks(MatchContext c)
    {
        Name = "LeagueHitSparks";
        CastShadow = ShadowCastingSetting.Off;
        CustomAabb = new Aabb(new Vector3(-10000, -1000, -10000), new Vector3(20000, 2000, 20000));
        Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = new QuadMesh { Size = Vector2.One },
            InstanceCount = Most, VisibleInstanceCount = 0,
        };
        try
        {
            MaterialOverride = new ShaderMaterial { Shader = c.Render.Assets.Load<Shader>(ShaderPath, AssetKinds.Shader), RenderPriority = 90 };
        }
        catch (AssetLoadException e)
        {
            GD.PrintErr($"league: {ShaderPath}: {e.Message}: no flashes");
            Visible = false;
        }
    }

    /// <summary>
    /// A hit at a point of the world, <paramref name="size"/> its radius there.
    /// </summary>
    public void Add(Vector3 at, float size, Color colour)
    {
        if (sparks.Count == Most) sparks.RemoveAt(0);
        // each turned its own way, by the golden angle
        sparks.Add(new Spark(at, size, colour, made++ * 2.4f % Mathf.Tau, 0f));
    }

    /// <summary>
    /// A frame, in the game's time.
    /// </summary>
    [HotPath]
    public void Step(float seconds)
    {
        if (!Visible || sparks.Count == 0 && Multimesh.VisibleInstanceCount == 0) return;
        int n = 0;
        for (int i = 0; i < sparks.Count; i++)
        {
            var s = sparks[i];
            if (s.Age >= Seconds) continue;
            var b = buffer.AsSpan(n * Floats, Floats);
            b.Clear();
            (b[0], b[5], b[10]) = (s.Size, s.Size, s.Size);
            (b[3], b[7], b[11]) = (s.At.X, s.At.Y, s.At.Z);
            (b[12], b[13], b[14], b[15]) = (s.Colour.R, s.Colour.G, s.Colour.B, 1f);
            (b[16], b[17]) = (s.Age / Seconds, s.Turn);
            sparks[n++] = s with { Age = s.Age + seconds };
        }
        sparks.RemoveRange(n, sparks.Count - n);
        Multimesh.VisibleInstanceCount = n;
        if (n > 0) RenderingServer.MultimeshSetBuffer(Multimesh.GetRid(), buffer);
    }
}
