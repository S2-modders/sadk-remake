using System.Globalization;
using Core.Game.Rendering;
using Core.Game.Rendering.Selection;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Hud;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;

namespace League.Client.Feel;

/// <summary>
/// What tells a player that his hero does something: the flash and the number of a hit, the ring under each hero, the ring around
/// the one his hero attacks, the reach of an attack or ability while he aims it. The screen (<see cref="LeagueScreen"/>) hands it the
/// events and the frames.
/// </summary>
public sealed class LaneFeel : IDisposable
{
    /// <summary>
    /// A heal of the own hero below this is not worth a number.
    /// </summary>
    const int LeastHeal = 15;

    // how long the ability's reach is shown after it was refused as too far
    const double ReachSeconds = 0.8;

    // how long a unit that is hit lights up
    const float FlashSeconds = 0.2f;

    // the numbers of the own hero's hurt stand left of him, clear of his name and bar; the coin of a kill right of its damage
    static readonly Vector2 BesideHero = new(-52, 6), BesideDamage = new(40, -8);

    static readonly Color Dealt = new(1f, 0.96f, 0.8f), DealtHero = new(1f, 0.72f, 0.25f), Taken = new(1f, 0.32f, 0.24f), Healed = new(0.45f, 1f, 0.45f),
        Coin = new(1f, 0.84f, 0.25f), Aimed = new(1f, 0.2f, 0.12f), AttackReach = new(1f, 0.58f, 0.12f), AbilityReach = new(0.3f, 0.5f, 1f);

    // a hit of the record that was heard last, put on the screen with the next frame, when its figure is placed
    readonly record struct Hit(EntityId Unit, EntityId By, int Amount);

    readonly LeagueScreen screen;
    readonly MatchContext c;
    readonly HitSparks sparks;
    readonly DamageNumbers numbers;
    readonly GroundRing aimed, reach;
    readonly GroundRing[] under = new GroundRing[LeagueNames.Teams];
    readonly StandingQuery<HeroAim?>? aim;
    readonly List<Hit> hits = new();
    readonly Dictionary<EntityId, int> buildings = new();
    // the coin last heard of and where the own hero's last kill of this record fell
    int coin = -1;
    EntityId killed = EntityId.None;
    int bounty;
    // a cell's width in the world, and the time the rings turn by
    readonly float cell;
    float turned;
    double reachLeft;

    internal LaneFeel(LeagueScreen screen, Node3D world)
    {
        this.screen = screen;
        c = screen.Match;
        cell = MapGeometry.VertexStepsPerCell * c.Geometry.StepX;
        world.AddChild(sparks = new HitSparks(c));
        for (int team = 0; team < under.Length; team++) world.AddChild(under[team] = new GroundRing(c.Render, $"HeroRing{team}", fill: 0.22f) { Ground = c.Geometry });
        world.AddChild(aimed = new GroundRing(c.Render, "AimRing", gaps: 4) { Ground = c.Geometry });
        world.AddChild(reach = new GroundRing(c.Render, "ReachRing", fill: 0.05f) { Ground = c.Geometry });
        numbers = new DamageNumbers(c);
        if (c.Services.Get<IMatchHud>() is { } hud) hud.AddOverWorld(numbers);
        if (c.Local is >= 0 and < LeagueNames.Teams) aim = c.Watch(new HeroAimQuery(c.Local));
    }

    /// <summary>
    /// What a match had before its screen came (a loaded one): the buildings' life and the coin that the next events are counted from.
    /// </summary>
    public void Know(LaneStanding standing)
    {
        foreach (var b in standing.Lane.Buildings)
            if (b.Id.IsValid) buildings[b.Id] = b.Life;
        if (c.Local is >= 0 and < LeagueNames.Teams && standing.Sides[c.Local] is { Champ.Length: > 0 } own) coin = own.Coin;
    }

    /// <summary>
    /// What the own hero is about as the shown frame has it; null without one.
    /// </summary>
    public HeroAim? Aim { get; private set; }

    /// <summary>
    /// One event of the match, before <see cref="ScreenState.Apply"/> takes it: the life before a hit is still known there.
    /// </summary>
    public void Hear(SimEvent e)
    {
        switch (e)
        {
            case LaneUnitLifeChanged l when screen.State.Unit(l.Unit) is { } unit:
                int before = unit.MaxLife > 0 ? unit.Life : l.MaxLife;
                if (l.Life < before || l.Life - before >= LeastHeal && IsOwn(unit)) hits.Add(new(l.Unit, l.By, before - l.Life));
                break;
            case LaneBuildingHit b:
                int stood = buildings.GetValueOrDefault(b.Building, b.MaxLife);
                buildings[b.Building] = b.Life;
                if (b.Life < stood) hits.Add(new(b.Building, b.By, stood - b.Life));
                break;
            case LaneUnitDied d when d.By == OwnHero:
                killed = d.Unit;
                break;
            case CoinChanged m when m.Player == c.Local:
                if (coin >= 0 && killed.IsValid) bounty += Math.Max(0, m.Coin - coin);
                coin = m.Coin;
                break;
        }
    }

    bool IsOwn(ShownUnit unit) => unit.Hero && unit.Team == c.Local;

    // by the events, which know it a frame before the answers do
    EntityId OwnHero
    {
        get
        {
            foreach (var u in screen.State.Units)
                if (IsOwn(u)) return u.Id;
            return Aim?.Hero ?? EntityId.None;
        }
    }

    /// <summary>
    /// The ability was refused because its place was too far away: its reach is shown for a moment.
    /// </summary>
    public void TooFar() => reachLeft = ReachSeconds;

    /// <summary>
    /// A frame, after its figures are placed; <paramref name="seconds"/> of the game's time.
    /// </summary>
    [HotPath]
    internal void Update(float seconds, double real)
    {
        if (aim is not null && c.Host.TryAnswer(aim, out var now)) Aim = now;
        if (c.Renderer.Services.Get<ICharacterPlaces>() is not { } places) return;
        ShowHits(places);
        sparks.Step(seconds);
        numbers.Step(seconds);
        turned = (turned + seconds * 0.12f) % 1f;
        ShowRings(places, real);
    }

    void ShowHits(ICharacterPlaces places)
    {
        if (hits.Count > 0)
        {
            var own = OwnHero;
            foreach (var h in hits) Show(h, places, own);
            hits.Clear();
        }
        if (bounty > 0 && places.TryHead(killed.Value, out var top)) numbers.Add(top, $"+{bounty}", Coin, 18, BesideDamage);
        (bounty, killed) = (0, EntityId.None);
    }

    // a unit that is seen to be hit lights up, a building has a spark where it was hit; a number for what the own hero hits and what hits him
    void Show(Hit h, ICharacterPlaces places, EntityId own)
    {
        Vector3 at, top;
        bool building = false;
        if (places.TryHead(h.Unit.Value, out top) && places.Get(h.Unit.Value) is { } figure)
        {
            at = figure.Transform.Origin.Lerp(top, 0.55f);
        }
        else if (Seen.Bounds(c.Renderer.Services.Get<IBuildingPlaces>(), h.Unit) is { } box)
        {
            building = true;
            at = box.GetCenter() with { Y = box.Position.Y + 0.3f * box.Size.Y };
            top = box.GetCenter() with { Y = box.Position.Y + 0.75f * box.Size.Y };
        }
        else return;
        bool mine = h.By == own && own.IsValid, me = h.Unit == own && own.IsValid;
        if (h.Amount < 0)
        {
            numbers.Add(at, $"+{(-h.Amount).ToString(CultureInfo.CurrentCulture)}", Healed, 20, -BesideHero);
            return;
        }
        // a light added to the figure's colours, weaker for the crowd's hits among each other
        var colour = me ? Taken.Darkened(0.35f) : mine ? DealtHero.Darkened(0.2f) : Dealt.Darkened(0.55f);
        if (!building) c.Renderer.Services.Get<ICharacterStage>()?.Flash(h.Unit.Value, colour, FlashSeconds);
        else
        {
            // on the side the hit came from
            if (places.Get(h.By.Value) is { } by && (by.Transform.Origin - at) with { Y = 0 } is var from && from.LengthSquared() > 1e-4f)
                at += from.Normalized() * (0.3f * cell);
            sparks.Add(at, 0.35f * cell * (mine ? 1.5f : 0.9f), mine ? DealtHero : Dealt);
        }
        if (!mine && !me) return;
        bool hero = screen.State.Unit(h.Unit) is { Hero: true };
        string text = h.Amount.ToString(CultureInfo.CurrentCulture);
        if (me) numbers.Add(at, text, Taken, 20, BesideHero, rise: 30f);
        else numbers.Add(top, text, hero ? DealtHero : Dealt, hero ? 22 : 18);
    }

    // ── the rings ─────────────────────────────────────────────────────────────────────────────────────────────────────

    void ShowRings(ICharacterPlaces places, double real)
    {
        foreach (var r in under) r.Visible = false;
        Vector3? own = null;
        foreach (var u in screen.State.Units)
        {
            if (!u.Hero || u.Team is not (>= 0 and < LeagueNames.Teams) || places.Get(u.Id.Value) is not { Drawn: true } figure) continue;
            var at = Ground(figure.Transform.Origin);
            bool mine = IsOwn(u);
            if (mine) own = at;
            under[u.Team].Draw(at, 0.23f * cell, (mine ? 0.035f : 0.022f) * cell, c.Colours.Of(u.Team).Lightened(mine ? 0.35f : 0.15f) with { A = mine ? 1f : 0.9f });
        }
        aimed.Visible = false;
        if (Aim is { Target.IsValid: true } a && PlaceOf(a.Target, places) is var (place, radius)) aimed.Draw(place, radius, 0.035f * cell, Aimed, turned);
        reach.Visible = false;
        reachLeft -= real;
        if (own is not { } middle) return;
        var aiming = screen.Orders?.Aiming ?? Orders.HeroOrders.Aims.Nothing;
        bool ability = reachLeft > 0 || aiming == Orders.HeroOrders.Aims.Ability;
        float range = ability ? AbilityRange() + 0.5f
            : aiming == Orders.HeroOrders.Aims.Attack && Aim is { } striker ? (float)LaneAim.ReachOfUnit(striker.Range) / LaneSystem.FineSteps : 0f;
        if (range > 0.5f) reach.Draw(middle, range * cell, 0.035f * cell, (ability ? AbilityReach : AttackReach) with { A = 0.85f });
    }

    // the reach of the own champ's ability in cells; one that works around the hero reaches as far as it works
    int AbilityRange()
    {
        if (c.Registry is not { } r || c.Local is not (>= 0 and < LeagueNames.Teams) || !r.TryGet(LeagueNames.ChampKind, screen.State.Champs[c.Local], out var champ)
            || champ?.Definition is not LeagueChampDef def || !r.TryGet(HeroNames.AbilityKind, def.Ability, out var e) || e?.Definition is not LeagueAbilityDef ability) return 0;
        return ability.Range > 0 ? ability.Range : screen.RadiusOf(ability, c.Local);
    }

    Vector3 Ground(Vector3 at) => at with { Y = c.Geometry.HeightAt(at.X, at.Z) };

    /// <summary>
    /// Where a unit or building stands on the ground and the radius of a ring around it; null when it is not seen.
    /// </summary>
    internal (Vector3 At, float Radius)? PlaceOf(EntityId id, ICharacterPlaces places)
    {
        if (places.Get(id.Value) is { Drawn: true } figure)
            return (Ground(figure.Transform.Origin), (screen.State.Unit(id) is { Hero: true } ? 0.29f : 0.19f) * cell);
        return Seen.Bounds(c.Renderer.Services.Get<IBuildingPlaces>(), id) is { } box
            ? (Ground(box.GetCenter()), 0.5f * Math.Max(box.Size.X, box.Size.Z)) : null;
    }

    public void Dispose()
    {
        aim?.Dispose();
        if (GodotObject.IsInstanceValid(numbers)) numbers.QueueFree();
    }
}
