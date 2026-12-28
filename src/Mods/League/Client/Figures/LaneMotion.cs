using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Godot;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace League.Client.Figures;

/// <summary>
/// How the lane's units move on the screen, on top of the settlers' feed: after each record the feed has drawn, the units' poses
/// are set anew (<see cref="ICharacterStage"/>).
/// <list type="bullet">
/// <item><description>A soldier or hero walks the straight leg the simulation announced (<see cref="UnitHeads"/>) at an even pace,
/// where the fine grid's steps zigzag, and turns by <see cref="MostTurn"/> a tick where a settler takes most of a second to turn round.
/// A new leg takes over smoothly from where the figure was drawn. Standing it faces what it strikes at.</description></item>
/// <item><description>Soldiers drawn closer than <see cref="RoomSteps"/> are moved apart, and out of a hero's way: a crowd that walks
/// through each other still shows every figure.</description></item>
/// <item><description>A unit that is hit is pushed back for a moment, away from who hit it.</description></item>
/// <item><description>A blow's clip runs so fast that its hit falls on the tick the simulation deals the damage in
/// (<see cref="BlowBegins"/>), and it starts anew with every blow.</description></item>
/// </list>
/// Nothing here goes back to the simulation.
/// </summary>
/// <param name="places">where the match's figures are drawn, once there is a scene</param>
/// <param name="stage">what sets them elsewhere, the same</param>
/// <param name="geometry">the map's geometry</param>
/// <param name="hitTicks">the ticks from the start of a blow's clip to its hit, for a unit in the look (<see cref="BlowTimes"/>)</param>
public sealed class LaneMotion(Func<ICharacterPlaces?> places, Func<ICharacterStage?> stage, MapGeometry geometry, Func<RegistryEntry?, int> hitTicks)
{
    /// <summary>
    /// The most a figure turns in a tick, in radians: round in two and a half.
    /// </summary>
    public const float MostTurn = 1.3f;

    /// <summary>
    /// The room between two drawn soldiers, in the fine grid's steps (four a cell).
    /// </summary>
    public const float RoomSteps = 1.7f;

    // of the way to where it belongs, the share a pushed figure goes in a tick; the share of a turn's jump that is left a tick later
    const float PushShare = 0.35f, CarryLeft = 0.5f;

    // how far a hit pushes a soldier and a hero, in fine steps, and what is left of it a tick later
    const float HitSoldier = 0.4f, HitHero = 0.2f, HitLeft = 0.45f;

    // a blow's clip no slower and no faster than this
    const float SlowestClip = 0.6f, FastestClip = 4f;

    sealed class Mover(EntityId id, bool hero)
    {
        public readonly EntityId Id = id;
        public readonly bool Hero = hero;
        public MotionSample? Last;
        // the leg under way: its two ends, on the fine grid and in the world
        public FinePos From, To;
        public bool Heads, NewLeg;
        // the pose the feed gave it last, the one set here last and what the layer made of that
        public CharacterPose Base, Sent, Kept;
        public bool Known, Dead;
        // where it was drawn a tick ago and the way it made in that tick; what is left of the jump of a turn
        public Vector3 At, Way, Carry;
        public bool Walked;
        public float Yaw;
        // what it looks at while it stands: a unit or a point
        public EntityId Faces = EntityId.None;
        public Vector3? FacesPoint;
        public Vector3 Push, Hit, Wanted;
        // when the clip of its blow hits
        public int HitTicks;
    }

    readonly Dictionary<EntityId, Mover> movers = new();
    // what a match had before its screen came, until the unit appears
    readonly Dictionary<EntityId, LaneUnitFacts> standing = new();
    int lastTick = int.MinValue;

    float Step => geometry.StepX;

    /// <summary>
    /// The units a match had before its screen came (a loaded one): the legs they walk and whom they strike at, which no event tells
    /// again.
    /// </summary>
    public void Know(IEnumerable<LaneUnitFacts> units)
    {
        foreach (var u in units) standing[u.Id] = u;
    }

    /// <summary>
    /// A record the feed has just taken.
    /// </summary>
    public void Apply(TickRecord record)
    {
        var to = places();
        foreach (var e in record.Events.Span) Hear(e, record.Tick, to);
        foreach (ref readonly var m in record.Motion.Span)
            if (movers.TryGetValue(m.Id, out var mover)) mover.Last = m;
        if (record.MoreFollow || to is null || stage() is not { } on) return;
        // the ticks since the last one drawn; none for commands between two
        int steps = lastTick == int.MinValue ? 1 : Math.Min(record.Tick - lastTick, 10);
        if (steps <= 0) return;
        lastTick = record.Tick;
        foreach (var m in movers.Values) Follow(m, to, steps);
        foreach (var m in movers.Values)
            if (m.Known && !m.Hero && !m.Dead) m.Wanted = RoomFor(m);
        foreach (var m in movers.Values)
            if (m.Known) Send(m, to, on, record.Tick, steps);
    }

    void Hear(SimEvent e, int tick, ICharacterPlaces? to)
    {
        switch (e)
        {
            case EntityAdded { Type.Key: LeagueNames.MinionGood or LeagueNames.HeroGood } a:
                var mover = movers[a.Id] = new Mover(a.Id, a.Type.Key == LeagueNames.HeroGood) { HitTicks = hitTicks(null) };
                if (a.Reason != AddReason.Loaded) break;
                // one that nobody counts among the living is just dying
                if (!standing.Remove(a.Id, out var was)) mover.Dead = true;
                else if (was.Leg is { } leg) (mover.From, mover.To, mover.Heads) = (leg.From, leg.To, true);
                else mover.Faces = was.Target;
                break;
            // the feed draws the figure anew then
            case SettlerLookChanged l when movers.TryGetValue(l.Settler, out var dressed):
                dressed.HitTicks = hitTicks(l.Look);
                break;
            case EntityRemoved r:
                movers.Remove(r.Id);
                break;
            case LaneUnitDied d when movers.TryGetValue(d.Unit, out var dead):
                dead.Dead = true;
                break;
            case UnitHeads h when movers.TryGetValue(h.Unit, out var walker):
                (walker.From, walker.To, walker.Heads, walker.NewLeg) = (h.From, h.To, true, true);
                (walker.Faces, walker.FacesPoint) = (EntityId.None, null);
                break;
            case AbilityUsed u when movers.TryGetValue(u.Hero, out var caster):
                (caster.Faces, caster.FacesPoint) = (u.Target.Value == u.Hero.Value ? EntityId.None : u.Target, geometry.CellCenter(u.Cell));
                break;
            case LaneUnitLifeChanged { Life: > 0 } l when movers.TryGetValue(l.Unit, out var hit) && l.By.IsValid:
                Push(hit, l.By);
                break;
            case BlowBegins b when movers.TryGetValue(b.Unit, out var striker):
                (striker.Faces, striker.FacesPoint) = (b.Target, null);
                Strike(b, tick, striker.HitTicks, to);
                break;
        }
    }

    // the clip of a blow from its start, so fast that its hit is seen when the blow lands
    void Strike(BlowBegins blow, int tick, int hits, ICharacterPlaces? to)
    {
        if (to?.Get(blow.Unit.Value) is not { Once: true, Clip.Length: > 0 } r) return;
        float speed = hits / (float)Math.Max(1, blow.LandsAtTick - tick);
        stage()?.PlayClip(blow.Unit.Value, r.Clip, tick, once: true, Math.Clamp(speed, SlowestClip, FastestClip));
    }

    void Push(Mover hit, EntityId by)
    {
        if (!movers.TryGetValue(by, out var from) || !from.Known || !hit.Known) return;
        var away = Flat(hit.At - from.At);
        hit.Hit += away.Normalized() * (Step * (hit.Hero ? HitHero : HitSoldier));
        // many at once do not carry a figure off
        hit.Hit = hit.Hit.LimitLength(0.6f * Step);
    }

    static Vector3 Flat(Vector3 v) => v with { Y = 0 };

    // ── a tick ────────────────────────────────────────────────────────────────────────────────────────────────────────

    // where the unit belongs: on its leg, or where it stands
    void Follow(Mover m, ICharacterPlaces to, int steps)
    {
        if (to.Get(m.Id.Value) is not { } r) return;
        // the feed gives a pose only when it has a new one
        if (!m.Known || r.Current != m.Kept)
        {
            m.Base = r.Current;
            if (!m.Known) (m.At, m.Yaw) = (m.Base.Position, m.Base.Heading);
        }
        bool first = !m.Known;
        m.Known = true;
        if (m.Dead) return;
        var before = m.At;
        Walk(m, steps, first);
        m.Way = Flat(m.At - before) / steps;
    }

    void Walk(Mover m, int steps, bool first)
    {
        bool moving = m.Last is { Moving: true };
        var at = m.Last is { } s ? moving && m.Heads ? OnLeg(m, s) : Vertex(s.From).Lerp(Vertex(s.To), Mathf.Clamp(s.Progress, 0f, 1f)) : m.Base.Position;
        if (moving)
        {
            // a new leg goes on from where the old one would have been drawn now, or from where the unit stood; what lies between is made
            // good over the next ticks
            if (m.NewLeg) m.Carry = Flat(m.Walked ? m.At + m.Way - at : m.At - Vertex(m.From)).LimitLength(1.5f * Step);
            else m.Carry *= MathF.Pow(CarryLeft, steps);
            m.NewLeg = false;
        }
        // stopped: on to the end of its way, but not back to it
        else if (m.Walked) m.Carry = Flat(at - m.At).Dot(m.Way) > 0 ? Vector3.Zero : Flat(m.At - at);
        m.Walked = moving;
        // set down somewhere else: at once
        if (first || Flat(at + m.Carry - m.At).Length() > 12 * Step)
        {
            m.Carry = Vector3.Zero;
            m.Base = m.Base with { Position = at };
            m.Sent = m.Sent with { Position = at };
        }
        m.At = at + m.Carry;
        // one that appears looks where it goes or strikes at once
        if (Towards(m, moving || first) is { } yaw) m.Yaw = first ? yaw : Turned(m.Yaw, yaw, MostTurn * steps);
    }

    // the drawn place on the leg, by the steps still to go: the last step of the leg before is drawn as it is
    Vector3 OnLeg(Mover m, in MotionSample s)
    {
        if (s.To == m.From && s.From != m.From || HexGrid.Distance(s.From, m.To) > HexGrid.Distance(m.From, m.To))
            return Vertex(s.From).Lerp(Vertex(s.To), Mathf.Clamp(s.Progress, 0f, 1f));
        int whole = HexGrid.Distance(m.From, m.To);
        float gone = whole - HexGrid.Distance(s.From, m.To) + Mathf.Clamp(s.Progress, 0f, 1f);
        return Vertex(m.From).Lerp(Vertex(m.To), Mathf.Clamp(gone / whole, 0f, 1f));
    }

    Vector3 Vertex(FinePos p) => geometry.Vertex(p.X, p.Y);

    // the yaw it turns to: along its leg, at what it strikes, at where its ability goes; null: as it stands
    float? Towards(Mover m, bool moving)
    {
        if (moving && m.Heads) return CharacterPose.HeadingTowards(Vertex(m.From), Vertex(m.To));
        var point = m.Faces.IsValid && movers.TryGetValue(m.Faces, out var other) && other.Known ? other.At : m.FacesPoint;
        if (point is null && m.Faces.IsValid) point = BuildingAt?.Invoke(m.Faces);
        return point is { } p && Flat(p - m.At).LengthSquared() > 1e-4f ? CharacterPose.HeadingTowards(m.At, p) : null;
    }

    /// <summary>
    /// The middle of a building, for who strikes it.
    /// </summary>
    public Func<EntityId, Vector3?>? BuildingAt { get; set; }

    /// <summary>
    /// A yaw turned towards another by at most <paramref name="most"/>, the shorter way round.
    /// </summary>
    public static float Turned(float yaw, float to, float most) => yaw + Mathf.Clamp(Mathf.AngleDifference(yaw, to), -most, most);

    // how far a soldier has to step aside from the figures too near to it: all of it from a hero, half from another soldier
    Vector3 RoomFor(Mover m)
    {
        float room = RoomSteps * Step;
        var push = Vector3.Zero;
        foreach (var other in movers.Values)
        {
            if (other == m || !other.Known || other.Dead) continue;
            var away = Flat(m.At - other.At);
            float distance = away.Length();
            if (distance >= room) continue;
            // on the same spot: each its own way, by their ids
            var way = distance > 0.01f ? away / distance
                : new Vector3(MathF.Cos(m.Id.Value * 2.4f), 0, MathF.Sin(m.Id.Value * 2.4f)) * (m.Id.Value > other.Id.Value ? 1f : -1f);
            push += way * ((room - distance) * (other.Hero ? 1f : 0.5f));
        }
        return push.LimitLength(room);
    }

    void Send(Mover m, ICharacterPlaces to, ICharacterStage on, int tick, int steps)
    {
        for (int i = 0; i < steps; i++)
        {
            if (m.Dead) break;
            m.Push = m.Wanted == Vector3.Zero && m.Push.Length() < 0.01f ? Vector3.Zero : m.Push.Lerp(m.Wanted, PushShare);
            m.Hit = m.Hit.Length() < 0.01f ? Vector3.Zero : m.Hit * HitLeft;
        }
        // a dying figure stays where it was drawn last; its sinking (the pose's height) is the feed's
        var pose = m.Base with { Position = m.At + m.Push + m.Hit, Heading = m.Yaw };
        var r = to.Get(m.Id.Value)!;
        // as it is drawn already
        if (pose == m.Sent && r.Current == m.Kept) return;
        on.Place(m.Id.Value, tick, pose, m.Sent == default ? pose : m.Sent);
        m.Sent = pose;
        m.Kept = r.Current;
    }
}
