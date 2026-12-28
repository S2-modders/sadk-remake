using Core.Game.Rendering;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Audio;
using Sadk.Session;

namespace League.Client.Fx;

/// <summary>
/// The lane's sounds and effects: each moment (<see cref="FxMoments"/>) as <c>assets/league/fx.xml</c> has it, heard where it happens
/// (<c>Play3D</c>) or, for the local player's own things, as an interface sound (<c>PlayUi</c>), with one of the game's particle effects.
/// What the fog hides is neither heard nor seen. The screen hands it the records (<see cref="Take"/>).
/// </summary>
public sealed class LaneFx : IDisposable
{
    // a hero whose recall is heard until it ends, wherever it stands
    sealed class Channelling(Func<Vector3> at) : ISoundSource
    {
        public Vector3 SoundPosition => at();
    }

    // the most fires on a building
    const int MostFires = 4;

    readonly MatchContext c;
    readonly FxTable table;
    readonly FxGate gate;
    // the effects' distances, unit by unit
    readonly FxGate seen = new(0, 1);
    readonly FxMoments moments;
    readonly AudioService? audio;
    readonly Dictionary<EntityId, Channelling> channels = new();
    // the burning buildings with their fires, none while the fog hides them
    readonly Dictionary<EntityId, List<IEffectHandle>> fires = new();
    // the effects that end after a time, by the tick they do
    readonly List<(IEffectHandle Effect, int Until)> lasting = new();
    // where each of the lane's buildings stands, kept for its fall
    readonly Dictionary<EntityId, Vector3> places = new();
    int tick;

    internal LaneFx(LeagueScreen screen, LaneStanding standing)
    {
        c = screen.Match;
        tick = standing.Tick;
        table = new FxTable(c.Render.Document(FxTable.File));
        gate = new FxGate(table.Crowd, table.CrowdTicks);
        audio = c.Services.Get<AudioService>() ?? AudioService.Current;
        moments = new FxMoments(c.Local, TicksOf, Show) { Burns = Burn };
        moments.Know(standing);
    }

    IParticles? Particles => c.Renderer.Services.Get<IParticles>();

    /// <summary>
    /// The events of a tick.
    /// </summary>
    internal void Take(TickRecord record)
    {
        tick = record.Tick;
        foreach (var e in record.Events.Span) moments.Hear(e, tick);
        moments.Pass(tick);
        Fires();
        for (int i = lasting.Count - 1; i >= 0; i--)
        {
            if (tick < lasting[i].Until) continue;
            Particles?.Stop(lasting[i].Effect, immediate: true);
            lasting.RemoveAt(i);
        }
        // a recall that ended is silent at once
        foreach (var hero in channels.Keys.Where(h => !moments.Recalls.ContainsKey(h)).ToList()) Silence(hero);
    }

    int TicksOf(string ability) =>
        c.Registry is { } r && r.TryGet(HeroNames.AbilityKind, ability, out var e) && e?.Definition is LeagueAbilityDef def ? def.Ticks : 0;

    // ── a moment ──────────────────────────────────────────────────────────────────────────────────────────────────────

    void Show(FxMoment m)
    {
        if (table.Of(m.Name) is not { } look) return;
        if (look.Interface)
        {
            if (gate.Passes(m.Name, look.Every, tick, own: true))
                foreach (string sound in look.Sounds)
                    if (audio?.IdOfSound(sound) is { } id and not -1) audio.PlayUi(id);
            return;
        }
        if (PlaceOf(m) is not { } at) return;
        // an effect is each unit's own: the crowd that is not to be heard is to be seen all the same
        if (look.Effect.Length > 0 && (look.Every == 0 || seen.Passes($"{m.Name}/{m.At.Value}", look.Every, tick, own: false))) Glow(look, m, at);
        if (look.Sounds.Length == 0 || !gate.Passes(m.Name, look.Every, tick, m.Own)) return;
        ISoundSource? source = m.Name == FxMoments.Recall ? channels[m.At] = new Channelling(() => PlaceOf(m) ?? at) : null;
        foreach (string sound in look.Sounds)
            if (audio?.IdOfSound(sound) is { } id and not -1) audio.Play3D(id, at, source);
    }

    // the moment's effect: one that ends by itself where it began, any other for its seconds with its unit
    void Glow(FxLook look, FxMoment m, Vector3 at)
    {
        if (Particles is not { } particles) return;
        if (look.Seconds <= 0)
        {
            particles.OneShot(look.Effect, at);
            return;
        }
        if (particles.Start(look.Effect, null, at) is not { } effect) return;
        lasting.Add((effect, tick + Math.Max(1, (int)(look.Seconds / c.Clock.TickInterval))));
        if (m.At.IsValid) particles.Follow(effect, _ => at = PlaceOf(m) ?? at);
    }

    void Silence(EntityId hero)
    {
        if (!channels.Remove(hero, out var source) || table.Of(FxMoments.Recall) is not { } look) return;
        foreach (string sound in look.Sounds)
            if (audio?.IdOfSound(sound) is { } id and not -1) audio.StopSourceSound(id, source);
        audio?.RemoveSource(source);
    }

    // a building at the end of its life burns until it falls
    void Burn(EntityId building, bool burns)
    {
        if (burns) fires[building] = [];
        else if (fires.Remove(building, out var burning)) PutOut(burning, atOnce: false);
    }

    // the fires are there while their building is seen: under the fog they would glow in the dark and give it away
    void Fires()
    {
        if (fires.Count == 0 || Particles is not { } particles || table.Of("burns") is not { Effect.Length: > 0 } look
            || c.Renderer.Services.Get<IBuildingPlaces>() is not { } buildings) return;
        foreach (var (building, burning) in fires)
            if (Seen.Bounds(buildings, building) is null) PutOut(burning, atOnce: true);
            else if (burning.Count == 0)
            {
                string[] effects = look.Effect.Split(' ');
                foreach (var at in buildings.FirePoints(building.Value).Take(MostFires)) Light(effects[0], at);
                if (PlaceOfBuilding(building) is { } middle)
                    foreach (string over in effects[1..]) Light(over, middle);

                void Light(string effect, Vector3 at)
                {
                    if (particles.Start(effect, null, at) is { } fire) burning.Add(fire);
                }
            }
    }

    void PutOut(List<IEffectHandle> burning, bool atOnce)
    {
        foreach (var fire in burning) Particles?.Stop(fire, immediate: atOnce);
        burning.Clear();
    }

    // ── where ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    // where a moment happens; null when nobody sees it
    Vector3? PlaceOf(FxMoment m)
    {
        if (c.Renderer.Services.Get<ICharacterPlaces>() is { } figures && m.At.IsValid && figures.Position(m.At.Value) is { } figure)
            return figures.IsExplored(m.At.Value) ? figure : null;
        if (m.At.IsValid && PlaceOfBuilding(m.At) is { } building) return building;
        if (m.Cell.IsNone) return null;
        var at = c.Geometry.CellCenter(m.Cell);
        return at with { Y = c.Geometry.HeightAt(at.X, at.Z) };
    }

    // the upper half of a building, where one sees it over the figures before it; null for one under the fog. One that has just fallen
    // stood where it was seen last
    Vector3? PlaceOfBuilding(EntityId id)
    {
        var buildings = c.Renderer.Services.Get<IBuildingPlaces>();
        if (Seen.Bounds(buildings, id) is { } box) places[id] = box.GetCenter() with { Y = box.Position.Y + 0.55f * box.Size.Y };
        else if (buildings?.Node(id.Value) is not null) places.Remove(id);
        return places.TryGetValue(id, out var at) ? at : null;
    }

    public void Dispose()
    {
        foreach (var hero in channels.Keys.ToList()) Silence(hero);
        foreach (var burning in fires.Values) PutOut(burning, atOnce: true);
        fires.Clear();
        foreach (var (effect, _) in lasting) Particles?.Stop(effect, immediate: true);
        lasting.Clear();
    }
}
