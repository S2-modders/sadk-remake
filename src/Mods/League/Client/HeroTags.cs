using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Hud;
using Godot;
using Sadk.Engine;
using Sadk.Presentation.Ui;

namespace League.Client;

/// <summary>
/// The names over the heroes' life bars: the player's, in his colour. One label a player, moved with his hero. The own hero has an
/// arrow over his name, and one at the edge of the screen that points to him while he is out of the picture.
/// </summary>
sealed partial class HeroTags : Control
{
    // above the bar, in pixels
    const float Above = 48f;

    // the arrow's place above the name and, for a hero out of the picture, from the screen's edge, in pixels
    const float ArrowAbove = 6f, FromEdge = 34f;

    readonly LeagueScreen screen = null!;
    readonly Label[] labels = new Label[LeagueNames.Teams];
    readonly string[] names = new string[LeagueNames.Teams], shown = ["", ""];
    readonly int[] shownLevel = new int[LeagueNames.Teams];
    // whose hero is seen this frame
    readonly bool[] seen = new bool[LeagueNames.Teams];
    readonly Polygon2D arrow = null!, arrowEdge = null!;

    public HeroTags() { }

    public HeroTags(LeagueScreen screen)
    {
        this.screen = screen;
        Name = "LeagueHeroNames";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        var c = screen.Match;
        for (int i = 0; i < labels.Length; i++)
        {
            names[i] = c.Players.NameOf(i);
            labels[i] = new Label
            {
                ThemeTypeVariation = ThemeVariations.Hud, MouseFilter = MouseFilterEnum.Ignore, Visible = false,
                SelfModulate = c.Colours.Of(i).Lightened(0.45f), HorizontalAlignment = HorizontalAlignment.Center, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            };
            labels[i].AddThemeConstantOverride("outline_size", 5);
            labels[i].AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
            AddChild(labels[i]);
        }
        // an arrow head that points down, with a dark edge
        AddChild(arrowEdge = new Polygon2D { Polygon = [new(-12, -16), new(12, -16), new(0, 4)], Color = new Color(0.05f, 0.03f, 0f, 0.9f), Visible = false });
        arrowEdge.AddChild(arrow = new Polygon2D { Polygon = [new(-8, -13.5f), new(8, -13.5f), new(0, 0)], Color = new Color(1f, 0.88f, 0.5f) });
    }

    [HotPath]
    public void Place()
    {
        var places = screen.Match.Renderer.Services.Get<ICharacterPlaces>();
        var camera = screen.Match.Renderer.Camera;
        arrowEdge.Visible = false;
        Array.Clear(seen);
        if (places is not null)
        {
            var toCanvas = GetGlobalTransformWithCanvas().AffineInverse();
            foreach (var unit in screen.State.Units)
                if (unit.Hero && unit.Team is >= 0 and < LeagueNames.Teams) seen[unit.Team] |= Place(unit, places, camera, toCanvas);
        }
        for (int i = 0; i < labels.Length; i++)
            if (labels[i].Visible != seen[i]) labels[i].Visible = seen[i];
    }

    // false when the hero is not seen
    bool Place(ShownUnit unit, ICharacterPlaces places, Camera3D camera, Transform2D toCanvas)
    {
        int team = unit.Team;
        bool own = team == screen.Match.Local;
        if (!places.TryHead(unit.Id.Value, out var top))
        {
            if (own && places.TryPlace(unit.Id.Value, out var away)) PointTo(away, camera, toCanvas);
            return false;
        }
        var label = labels[team];
        string champ = screen.State.Champs[team];
        int level = screen.State.Levels[team];
        if (shown[team] != champ || shownLevel[team] != level)
        {
            shown[team] = champ;
            shownLevel[team] = level;
            label.Text = Tag(level, NameOf(team, champ));
            // a label takes its size from its text only while it is seen, and one without a height draws no line: not left to that
            label.Size = label.GetCombinedMinimumSize();
        }
        // the canvas may be scaled against the window the camera draws
        var at = toCanvas * camera.UnprojectPosition(top + new Vector3(0, screen.HatOf(team), 0));
        var size = label.Size;
        label.Position = new Vector2(at.X - size.X / 2f, at.Y - Above).Round();
        if (!own) return true;
        // under the top of the picture the name may already be out of it
        if (!new Rect2(Vector2.Zero, Size).HasPoint(label.Position)) PointTo(top, camera, toCanvas);
        else Arrow(label.Position + new Vector2(size.X / 2f, -ArrowAbove), 0f);
        return true;
    }

    void Arrow(Vector2 at, float turn)
    {
        (arrowEdge.Position, arrowEdge.Rotation, arrowEdge.Visible) = (at.Round(), turn, true);
    }

    // the arrow at the edge of the screen on the way from its middle to a point out of the picture
    void PointTo(Vector3 to, Camera3D camera, Transform2D toCanvas)
    {
        var half = Size / 2f;
        var way = toCanvas * camera.UnprojectPosition(to) - half;
        // behind the camera the projection is mirrored
        if (camera.IsPositionBehind(to)) way = -way;
        if (way.LengthSquared() < 1f) return;
        var room = half - new Vector2(FromEdge, FromEdge);
        float share = Math.Min(room.X / Math.Max(1f, Math.Abs(way.X)), room.Y / Math.Max(1f, Math.Abs(way.Y)));
        Arrow(half + way * share, way.Angle() - Mathf.Pi / 2f);
    }

    // the name with the hero's level before it; made only when one of them changed
    static string Tag(int level, string name) => $"{level}  {name}";

    // a player without a name of his own (a match started without a menu) is his champ
    string NameOf(int team, string champ) => string.IsNullOrWhiteSpace(names[team]) || names[team][0] == '!' ? Panels.LeagueLayout.Text($"!{champ}") : names[team];
}
