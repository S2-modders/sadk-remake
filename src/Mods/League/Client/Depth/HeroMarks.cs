using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League.Client.Depth;

/// <summary>
/// What a hero shows on the ground of its recall and its levels: while it recalls a ring in its player's colour closes in on it
/// inside a still one, and when it is home a pillar of light stands where it left and where it is; a new level spreads a golden
/// ring.
/// </summary>
sealed partial class HeroMarks : Node3D
{
    // in the world's units: the recall's still ring, wider than the one every hero stands in, and what the other closes in to; the
    // level's ring at its widest
    const float Wide = 2.3f, Narrow = 0.4f, LevelReach = 3f;

    const float PillarSeconds = 0.8f, PillarHeight = 9f, LevelSeconds = 1.1f;

    // the ground a mark lies over
    static readonly Vector3 Above = new(0, 0.12f, 0);

    sealed class Channel
    {
        public required MeshInstance3D Closing, Still;
        public long Hero;
        public int Until;
        // the ticks it takes and the seconds of game time it has run
        public float Ticks, Age;
        public Color Colour;
    }

    // a mark that fades, on its hero while it has one; one that spreads grows to LevelReach
    sealed class Fading
    {
        public required MeshInstance3D Node;
        public long Hero;
        public bool Spreads;
        public float Age, Seconds;
    }

    readonly MatchContext c = null!;
    readonly List<Channel> channels = new();
    readonly List<Fading> fading = new();

    public HeroMarks() { }

    public HeroMarks(MatchContext c)
    {
        this.c = c;
        Name = "LeagueHeroMarks";
        ProcessMode = ProcessModeEnum.Always;
        // after the figures took their places of the frame
        ProcessPriority = Sadk.Presentation.Rendering.WorldRenderer.CameraProcessPriority + 1;
    }

    /// <summary>
    /// A hero's recall began, or ended in the tick with <paramref name="homeAtTick"/> 0. One that began before the screen came (a
    /// loaded match's) takes <paramref name="ticks"/> in all; without it, from now on.
    /// </summary>
    public void Recall(EntityId hero, int player, int homeAtTick, int tick, int ticks = 0)
    {
        int at = channels.FindIndex(ch => ch.Hero == hero.Value);
        if (at >= 0)
        {
            var ended = channels[at];
            channels.RemoveAt(at);
            if (homeAtTick == 0 && tick >= ended.Until)
            {
                Pillar(ended.Colour, 0).Position = ended.Still.Position + new Vector3(0, PillarHeight / 2f, 0);
                Pillar(ended.Colour, ended.Hero);
            }
            ended.Closing.QueueFree();
            ended.Still.QueueFree();
        }
        if (homeAtTick <= tick) return;
        var colour = c.Colours.Of(player).Lightened(0.65f);
        channels.Add(new Channel
        {
            Closing = Piece(Ring(0.88f), colour), Still = Piece(Ring(0.95f), colour with { A = 0.5f }),
            Hero = hero.Value, Until = homeAtTick, Ticks = Math.Max(ticks, homeAtTick - tick), Colour = colour,
            Age = Math.Max(0, ticks - (homeAtTick - tick)) * (float)c.Clock.TickInterval,
        });
    }

    /// <summary>
    /// A hero reached a level.
    /// </summary>
    public void LevelUp(EntityId hero) =>
        fading.Add(new Fading { Node = Piece(Ring(0.85f), new Color(1f, 0.82f, 0.3f)), Hero = hero.Value, Spreads = true, Seconds = LevelSeconds });

    MeshInstance3D Pillar(Color colour, long hero)
    {
        var node = Piece(new CylinderMesh { TopRadius = 0.7f, BottomRadius = 0.45f, Height = PillarHeight, RadialSegments = 16, CapTop = false, CapBottom = false }, colour);
        fading.Add(new Fading { Node = node, Hero = hero, Seconds = PillarSeconds });
        return node;
    }

    static TorusMesh Ring(float inner) => new() { InnerRadius = inner, OuterRadius = 1f, Rings = 48, RingSegments = 6 };

    MeshInstance3D Piece(Mesh mesh, Color colour)
    {
        var piece = new MeshInstance3D
        {
            Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = colour,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled, DisableFog = true, NoDepthTest = true,
            },
        };
        AddChild(piece);
        return piece;
    }

    public override void _Process(double delta)
    {
        if (channels.Count == 0 && fading.Count == 0) return;
        float seconds = (float)c.Renderer.Clock.GameDelta;
        var places = c.Renderer.Services.Get<ICharacterPlaces>();
        for (int i = 0; i < channels.Count; i++)
        {
            var ch = channels[i];
            ch.Age += seconds;
            // a hero in the fog has no place
            var hero = places?.Position(ch.Hero);
            ch.Closing.Visible = ch.Still.Visible = hero is not null;
            if (hero is not { } at) continue;
            float part = Math.Clamp(ch.Age / Math.Max(0.1f, ch.Ticks * (float)c.Clock.TickInterval), 0f, 1f);
            ch.Closing.Position = ch.Still.Position = at + Above;
            Size(ch.Still, Wide);
            Size(ch.Closing, Mathf.Lerp(Wide, Narrow, part));
        }
        for (int i = fading.Count - 1; i >= 0; i--)
        {
            var f = fading[i];
            f.Age += seconds;
            float part = f.Age / f.Seconds;
            if (part >= 1f)
            {
                f.Node.QueueFree();
                fading.RemoveAt(i);
                continue;
            }
            if (f.Hero != 0)
            {
                if (places?.Position(f.Hero) is not { } at)
                {
                    f.Node.Visible = false;
                    continue;
                }
                f.Node.Position = at + (f.Spreads ? Above : new Vector3(0, PillarHeight / 2f, 0));
            }
            if (f.Spreads) Size(f.Node, LevelReach * MathF.Sqrt(part));
            f.Node.Visible = true;
            var material = (StandardMaterial3D)f.Node.MaterialOverride;
            material.AlbedoColor = material.AlbedoColor with { A = 0.85f * (1f - part) };
        }
    }

    static void Size(MeshInstance3D ring, float radius) => ring.Scale = new Vector3(Math.Max(0.01f, radius), 0.6f, Math.Max(0.01f, radius));
}
