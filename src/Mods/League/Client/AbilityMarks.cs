using Core.Game.Rendering;
using Core.Game.Rendering.Selection;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Particles;
using Godot;
using League.Client.Feel;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League.Client;

/// <summary>
/// What an ability shows, by its numbers (<see cref="LeagueAbilityDef"/>) and its entry in the marks' document
/// (<see cref="MarkTable"/>): one that works at a cell draws its ring there while it is on its way and a column of light where it
/// lands; one that works around the hero spreads a ring from him to its reach; and a unit that gets the effect of one
/// (<see cref="LaneUnitAffected"/>) stands in a ring of its colour as long as it lasts.
/// </summary>
sealed partial class AbilityMarks : Node3D
{
    const float BeamSeconds = 0.4f, BeamHeight = 14f;

    // how long and how high a ring rises along a unit; how long it waits for the unit to be drawn
    const float RiseSeconds = 0.8f, RiseHeight = 2.2f, WaitSeconds = 1f;

    // of a cell's width: the width of a ring on the ground, the radius of one around a soldier and around a hero (outside those
    // that show the heroes and the own hero's target)
    const float RingWidth = 0.035f, SoldierRing = 0.24f, HeroRing = 0.34f;

    // on the ground
    sealed class Mark
    {
        public required GroundRing Ring;
        public MeshInstance3D? Beam, Streak;
        public required MarkLook Look;
        public required Color Colour;
        public RingMove Move;
        public Vector3 Middle;
        // the hero it goes with; 0: it stays where it is
        public long Hero;
        // it lands at its end: the ground glows more and more until then
        public bool Lands;
        public float Radius, Until, Age;
    }

    // around a unit until a tick
    sealed class Halo
    {
        public required GroundRing Ring;
        public required string Source;
        public Color Colour;
        public float Radius;
        public long Unit;
        public int UntilTick;
    }

    // once on a unit: it waits for the unit to be drawn, as the event that tells of it comes before a new unit's figure
    sealed class Once
    {
        public Color Colour;
        public MeshInstance3D? Ring;
        public long Unit;
        public float Age;
    }

    readonly LeagueScreen screen = null!;
    readonly MatchContext c = null!;
    readonly MarkTable table = null!;
    // a cell's width in the world
    readonly float cell;
    readonly List<Mark> marks = new();
    readonly List<Halo> halos = new();
    readonly List<Once> onces = new();
    readonly List<IDisposable> heard = new();

    public AbilityMarks() { }

    public AbilityMarks(LeagueScreen screen)
    {
        this.screen = screen;
        c = screen.Match;
        Name = "LeagueAbilityMarks";
        cell = MapGeometry.VertexStepsPerCell * c.Geometry.StepX;
        table = new MarkTable(c.Render.Document(MarkTable.File));
        heard.Add(c.Events.On<LaneUnitAffected>(e => Affect(e, begins: true)));
        heard.Add(c.Events.On<EntityRemoved>(e => Forget(e.Id.Value)));
        heard.Add(c.Events.On<LaneUnitDied>(e => Forget(e.Unit.Value)));
    }

    public override void _ExitTree()
    {
        foreach (var h in heard) h.Dispose();
        heard.Clear();
    }

    ICharacterPlaces? Places => c.Renderer.Services.Get<ICharacterPlaces>();

    IParticles? Particles => c.Renderer.Services.Get<IParticles>();

    // ── what begins ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// What a match had before its screen came (a loaded one): the rings of what lies on its units, and the abilities on their way to a
    /// cell with the time they still have.
    /// </summary>
    public void Know(LaneStanding standing)
    {
        foreach (var e in standing.Effects) Affect(new LaneUnitAffected(e.Unit, e.Source, e.UntilTick), begins: false);
        foreach (var a in standing.Abilities)
            if (a.UntilTick > c.Clock.Tick)
                Show(new AbilityUsed(a.Hero, a.Player, a.Ability, a.Cell, a.Target, 0), (a.UntilTick - c.Clock.Tick) * (float)c.Clock.TickInterval);
    }

    /// <summary>
    /// An ability used; <paramref name="left"/> the seconds until it is over, for one that was used before the screen came.
    /// </summary>
    public void Show(AbilityUsed used, float? left = null)
    {
        if (c.Registry is not { } r || !r.TryGet(HeroNames.AbilityKind, used.Ability, out var e) || e?.Definition is not LeagueAbilityDef ability) return;
        var look = table.Of(used.Ability);
        bool atCell = look.AtCell ?? ability.Range > 0;
        // around the hero it was a moment at its use
        if (left is not null && !atCell) return;
        if ((atCell ? c.Geometry.CellCenter(used.Cell) : Places?.Position(used.Hero.Value)) is not { } place) return;
        var middle = OnGround(place);
        var mark = new Mark
        {
            Ring = Ring(), Look = look, Colour = look.Colour ?? c.Colours.Of(used.Player).Lightened(0.3f), Move = look.Ring ?? (atCell ? RingMove.Stay : RingMove.Spread),
            Middle = middle, Hero = atCell ? 0 : used.Hero.Value, Lands = atCell && look.Seconds is null,
            Radius = ((look.Radius ?? screen.RadiusOf(ability, used.Player)) + 0.5f) * cell,
            Until = look.Seconds ?? (atCell ? (float)(ability.Ticks * c.Clock.TickInterval) : table.Seconds),
        };
        if (left is { } rest) mark.Age = Math.Max(0f, mark.Until - rest);
        if (atCell && look.Beam > 0)
        {
            float radius = look.Beam * cell;
            mark.Beam = Piece(new CylinderMesh { TopRadius = radius * 1.6f, BottomRadius = radius * 0.6f, Height = BeamHeight, RadialSegments = 16, CapTop = false },
                look.BeamColour);
            // over the buildings, which are drawn among the transparent things
            ((StandardMaterial3D)mark.Beam.MaterialOverride).RenderPriority = 50;
            mark.Beam.Position = middle + new Vector3(0, BeamHeight / 2f, 0);
        }
        if (atCell && look.Streak && Places?.Position(used.Hero.Value) is { } from) mark.Streak = StreakBetween(from, middle, mark.Colour);
        marks.Add(mark);
    }

    // a unit gets an ability's effect until a tick (the present one: it is over at once, or before its time); one it has already
    // shows no more what it showed when it began
    void Affect(LaneUnitAffected e, bool begins)
    {
        var look = table.Of(e.Source);
        var halo = halos.Find(h => h.Unit == e.Unit.Value && h.Source == e.Source);
        if (begins && halo is null && look.Rise is { } rise) onces.Add(new Once { Colour = rise, Unit = e.Unit.Value });
        if (look.Units is not { } colour) return;
        if (halo is null)
            halos.Add(halo = new Halo
            {
                Ring = Ring(), Source = e.Source, Unit = e.Unit.Value, Colour = colour with { A = 0.9f },
                Radius = (screen.State.Unit(e.Unit) is { Hero: true } ? HeroRing : SoldierRing) * cell,
            });
        halo.UntilTick = e.UntilTick;
    }

    void Forget(long unit)
    {
        for (int i = halos.Count - 1; i >= 0; i--)
            if (halos[i].Unit == unit) EndHalo(i);
    }

    void EndHalo(int i)
    {
        halos[i].Ring.QueueFree();
        halos.RemoveAt(i);
    }

    // ── a frame ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The marks of a frame, in the game's time.
    /// </summary>
    [HotPath]
    public void Step(float seconds)
    {
        if (marks.Count == 0 && halos.Count == 0 && onces.Count == 0 || Places is not { } places) return;
        for (int i = marks.Count - 1; i >= 0; i--)
            if (!Draw(marks[i], places, seconds))
            {
                marks[i].Ring.QueueFree();
                marks[i].Beam?.QueueFree();
                marks[i].Streak?.QueueFree();
                marks.RemoveAt(i);
            }
        int tick = c.Clock.Tick;
        for (int i = halos.Count - 1; i >= 0; i--)
        {
            var h = halos[i];
            if (tick >= h.UntilTick)
            {
                EndHalo(i);
                continue;
            }
            h.Ring.Visible = false;
            if (places.Get(h.Unit) is { Drawn: true } figure) h.Ring.Draw(OnGround(figure.Transform.Origin), h.Radius, RingWidth * cell, h.Colour);
        }
        for (int i = onces.Count - 1; i >= 0; i--)
            if (!Rise(onces[i], places, seconds))
            {
                onces[i].Ring?.QueueFree();
                onces.RemoveAt(i);
            }
    }

    // false when it is over
    bool Draw(Mark m, ICharacterPlaces places, float seconds)
    {
        float before = m.Age;
        m.Age += seconds;
        float past = m.Age - m.Until, part = Math.Clamp(m.Age / Math.Max(0.01f, m.Until), 0f, 1f);
        if (m.Hero != 0 && places.Position(m.Hero) is { } hero) m.Middle = OnGround(hero);
        m.Ring.Visible = false;
        if (past < 0)
        {
            float radius = m.Radius * (m.Move switch { RingMove.Spread => part, RingMove.Gather => 1f - part, _ => 1f });
            float strength = m.Move == RingMove.Spread ? 1f - part * part : 0.85f;
            m.Ring.Draw(m.Middle, Math.Max(0.01f, radius), RingWidth * cell, m.Colour with { A = strength }, fill: m.Look.Fill * (m.Lands ? part : 1f - part));
        }
        if (m.Streak is { } streak) Fade(streak, 0.8f * (1f - part));
        if (m.Beam is { } beam) Fade(beam, past < 0 ? 0f : 0.8f * (1f - past / BeamSeconds));
        if (past >= 0 && before < m.Until && m.Look.Effect.Length > 0) Particles?.OneShot(m.Look.Effect, m.Middle);
        return past < (m.Beam is null ? 0f : BeamSeconds);
    }

    // false when it is over, or its unit was never drawn
    bool Rise(Once o, ICharacterPlaces places, float seconds)
    {
        o.Age += seconds;
        Vector3? at = places.Get(o.Unit) is { Drawn: true } figure ? figure.Transform.Origin : null;
        if (o.Ring is not { } ring)
        {
            if (at is null) return o.Age < WaitSeconds;
            o.Age = 0;
            o.Ring = ring = Piece(new TorusMesh { InnerRadius = 0.85f, OuterRadius = 1f, Rings = 32, RingSegments = 6 }, o.Colour);
            ring.Scale = new Vector3(SoldierRing, SoldierRing, SoldierRing) * 0.7f * cell;
        }
        if (o.Age >= RiseSeconds) return false;
        float part = o.Age / RiseSeconds;
        ring.Visible = at is not null;
        if (at is { } now) ring.Position = now + new Vector3(0, RiseHeight * part, 0);
        Fade(ring, 1f - part * part);
        return true;
    }

    static void Fade(MeshInstance3D piece, float alpha)
    {
        var material = (StandardMaterial3D)piece.MaterialOverride;
        material.AlbedoColor = material.AlbedoColor with { A = Math.Clamp(alpha, 0f, 1f) };
    }

    // ── the pieces ────────────────────────────────────────────────────────────────────────────────────────────────────

    Vector3 OnGround(Vector3 at) => at with { Y = c.Geometry.HeightAt(at.X, at.Z) };

    GroundRing Ring()
    {
        var ring = new GroundRing(c.Render, "AbilityRing") { Ground = c.Geometry };
        AddChild(ring, forceReadableName: true);
        return ring;
    }

    // a wedge lying in the air, its point where the hero came from
    MeshInstance3D StreakBetween(Vector3 from, Vector3 to, Color colour)
    {
        var way = to - from;
        float length = Math.Max(0.1f, way.Length());
        var streak = Piece(new PrismMesh { Size = new Vector3(0.9f, length, 0.06f) }, colour);
        var along = way / length;
        var side = along.Cross(Vector3.Up).Normalized();
        if (side.IsZeroApprox()) side = Vector3.Right;
        streak.Transform = new Transform3D(new Basis(side, -along, side.Cross(-along)), from + way / 2f + new Vector3(0, 0.6f, 0));
        return streak;
    }

    // drawn over everything, invisible until a frame gives it its strength
    MeshInstance3D Piece(Mesh mesh, Color colour)
    {
        var piece = new MeshInstance3D
        {
            Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = colour with { A = 0f },
                CullMode = BaseMaterial3D.CullModeEnum.Disabled, DisableFog = true, NoDepthTest = true,
            },
        };
        AddChild(piece);
        return piece;
    }
}
