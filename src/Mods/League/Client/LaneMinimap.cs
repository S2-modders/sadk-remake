using Core.Game.Rendering.Minimap;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;

namespace League.Client;

/// <summary>
/// The lane's marks on the minimap, over the view frame: a square with a roof for a headquarters, a battlement for a tower, a disc for
/// a hero, each in its player's colour with a light rim and a dark edge, to stand out on the territory of the same colour; the own hero
/// larger, with a golden rim. A mark on a cell the fog of war keeps
/// from the local player is left out, and so is a building that fell and a hero that waits for his return.
/// </summary>
sealed class LaneMinimap : IMinimapContributor
{
    // sizes in pixels of the minimap
    const float HeroRadius = 4f, OwnRadius = 5f, TowerSize = 4f, HeadquartersSize = 5f, Rim = 1.5f, Edge = 1f;

    static readonly Color Dark = new(0.05f, 0.03f, 0f, 0.95f), Light = new(1f, 0.98f, 0.92f), Gold = new(1f, 0.80f, 0.20f);

    // each shape around (0, 0), one unit from its middle to its side
    static readonly Vector2[] Headquarters = [new(-1, 1), new(-1, -0.2f), new(0, -1.2f), new(1, -0.2f), new(1, 1)],
        Tower = [new(-0.8f, 1), new(-0.8f, -1), new(-0.3f, -1), new(-0.3f, -0.5f), new(0.3f, -0.5f), new(0.3f, -1), new(0.8f, -1), new(0.8f, 1)];

    readonly record struct Mark(MapPos Cell, int Team, bool Hero, bool Headquarters);

    readonly StandingQuery<HeroState?>?[] heroes = new StandingQuery<HeroState?>?[LeagueNames.Teams];
    readonly Mark[] now = new Mark[3 * LeagueNames.Teams], shown = new Mark[3 * LeagueNames.Teams];
    int shownCount;
    MinimapContext? minimap;
    StandingQuery<LaneFacts>? lane;
    MarkCanvas? canvas;

    public Control? Build(MinimapContext minimap)
    {
        this.minimap = minimap;
        return canvas = new MarkCanvas(Draw) { Name = "leagueMarks", MouseFilter = Control.MouseFilterEnum.Ignore, Material = minimap.SymbolMask };
    }

    // asks once a match runs; without a host (the map editor's minimap) there is nothing to mark
    [HotPath]
    public void Process(double delta)
    {
        if (minimap?.Host is not { } host) return;
        if (lane is null) Watch(host);
        if (!host.TryAnswer(lane!, out var facts) || !facts.HasLane) return;
        int count = 0;
        foreach (var b in facts.Buildings)
            if (b.Id.IsValid) Add(new(b.Cell, b.Team, false, b.Headquarters));
        for (int team = 0; team < heroes.Length; team++)
        {
            if (host.TryAnswer(heroes[team]!, out var state) && state is { Hero.IsValid: true }) Add(new(state.Cell, team, true, false));
        }
        if (now.AsSpan(0, count).SequenceEqual(shown.AsSpan(0, shownCount))) return;
        now.AsSpan(0, count).CopyTo(shown);
        shownCount = count;
        canvas?.QueueRedraw();

        void Add(Mark mark)
        {
            if (count < now.Length && minimap.IsExplored(mark.Cell.X, mark.Cell.Y)) now[count++] = mark;
        }
    }

    void Watch(IMatchHost host)
    {
        lane = host.Watch(new LaneQuery());
        for (int team = 0; team < heroes.Length; team++) heroes[team] = host.Watch(new HeroQuery(team));
    }

    public void SourceChanged() => canvas?.QueueRedraw();

    // the minimap may enter the tree again: the questions are asked anew then
    public void Close()
    {
        lane?.Dispose();
        lane = null;
        for (int team = 0; team < heroes.Length; team++)
        {
            heroes[team]?.Dispose();
            heroes[team] = null;
        }
    }

    void Draw(CanvasItem on)
    {
        // the own hero over everything else
        for (int i = 0; i < shownCount; i++)
            if (!IsOwn(shown[i])) Draw(on, shown[i], false);
        for (int i = 0; i < shownCount; i++)
            if (IsOwn(shown[i])) Draw(on, shown[i], true);
    }

    bool IsOwn(in Mark m) => m.Hero && m.Team == minimap!.Local;

    void Draw(CanvasItem on, in Mark m, bool own)
    {
        var at = minimap!.CellToLocal(m.Cell);
        var colour = minimap.PlayerColour(m.Team);
        if (m.Hero)
        {
            float radius = own ? OwnRadius : HeroRadius;
            on.DrawCircle(at, radius + Rim + Edge, Dark);
            on.DrawCircle(at, radius + Rim, own ? Gold : Light);
            on.DrawCircle(at, radius, colour);
            return;
        }
        var shape = m.Headquarters ? Headquarters : Tower;
        float size = m.Headquarters ? HeadquartersSize : TowerSize;
        on.DrawColoredPolygon(At(size + Rim + Edge), Dark);
        on.DrawColoredPolygon(At(size + Rim), Light);
        on.DrawColoredPolygon(At(size), colour);

        // the points as they lie on the minimap: its round mask is read at them, so no drawing transform
        Vector2[] At(float scale) => Array.ConvertAll(shape, p => at + p * scale);
    }
}

/// <summary>
/// The control the marks are drawn on.
/// </summary>
sealed partial class MarkCanvas : Control
{
    readonly Action<CanvasItem>? draw;

    public MarkCanvas() { }

    public MarkCanvas(Action<CanvasItem> draw) => this.draw = draw;

    public override void _Draw() => draw?.Invoke(this);
}
