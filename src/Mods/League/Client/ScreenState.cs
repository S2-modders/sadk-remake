using Sadk.Engine.Simulation;

namespace League.Client;

/// <summary>
/// A living lane unit on the screen.
/// </summary>
public sealed class ShownUnit(EntityId id, int team, bool hero)
{
    public EntityId Id { get; } = id;

    public int Team { get; } = team;

    public bool Hero { get; } = hero;

    /// <summary>
    /// Its life; both 0 while no event has said it: such a unit is unhurt.
    /// </summary>
    public int Life, MaxLife;

    /// <summary>
    /// Until this tick something lies on it (a rally, a slow, a root: <see cref="LaneUnitAffected"/>).
    /// </summary>
    public int AffectedUntil = -1;

    /// <summary>
    /// The share of its life it has left.
    /// </summary>
    public float Share => MaxLife <= 0 ? 1f : Math.Clamp((float)Life / MaxLife, 0f, 1f);
}

/// <summary>
/// What the screen knows of the units on the lane, from the match's events (and, for a loaded match, from
/// <see cref="LaneStanding"/>): who lives, on whose side, with how much life; each player's champ, level and items and when a dead hero
/// comes back. Without Godot, so that it is tested as it is.
/// </summary>
public sealed class ScreenState
{
    readonly Dictionary<EntityId, ShownUnit> units = new();

    /// <summary>
    /// The living units.
    /// </summary>
    public Dictionary<EntityId, ShownUnit>.ValueCollection Units => units.Values;

    /// <summary>
    /// Each team's champ (a <see cref="LeagueChampDef"/>'s key), empty before its hero appears.
    /// </summary>
    public string[] Champs { get; } = ["", ""];

    /// <summary>
    /// The level of each team's hero, from 1.
    /// </summary>
    public int[] Levels { get; } = [1, 1];

    /// <summary>
    /// The tick a dead hero comes back at, by its team; -1 while it lives.
    /// </summary>
    public int[] ReturnsAt { get; } = [-1, -1];

    /// <summary>
    /// What each team's hero wears: the key of the item in each <see cref="ItemSlot"/>.
    /// </summary>
    public string[][] Worn { get; } = [[], []];

    /// <summary>
    /// The unit of an id, or null when it is none of the lane's or dead.
    /// </summary>
    public ShownUnit? Unit(EntityId id) => units.GetValueOrDefault(id);

    /// <summary>
    /// One event of the match, in the order they come.
    /// </summary>
    public void Apply(SimEvent e)
    {
        switch (e)
        {
            // a loaded match announces its settlers again, the dying among them: who lives is known already (LaneStanding)
            case EntityAdded { Reason: AddReason.Loaded }:
                break;
            // before the lane's own events of the same tick, which say its life
            case EntityAdded { Type.Key: LeagueNames.MinionGood or LeagueNames.HeroGood } a:
                Add(a.Id, a.Owner, a.Type.Key == LeagueNames.HeroGood);
                break;
            case HeroLevelled l when IsTeam(l.Player):
                Levels[l.Player] = l.Level;
                break;
            case HeroStatsChanged h when IsTeam(h.Player):
                Levels[h.Player] = h.Level;
                break;
            case HeroSpawned s when IsTeam(s.Player):
                Champs[s.Player] = s.Champ;
                ReturnsAt[s.Player] = -1;
                break;
            case LaneUnitLifeChanged l when units.TryGetValue(l.Unit, out var hurt):
                (hurt.Life, hurt.MaxLife) = (l.Life, l.MaxLife);
                break;
            case LaneUnitAffected a when units.TryGetValue(a.Unit, out var affected):
                affected.AffectedUntil = Math.Max(affected.AffectedUntil, a.UntilTick);
                break;
            case LaneUnitDied d:
                units.Remove(d.Unit);
                break;
            case HeroReturns r when IsTeam(r.Player):
                ReturnsAt[r.Player] = r.AtTick;
                break;
            case LoadoutChanged l when IsTeam(l.Player):
                Worn[l.Player] = l.Worn;
                break;
            case EntityRemoved r:
                units.Remove(r.Id);
                break;
        }
    }

    /// <summary>
    /// What a match had before its screen came (a loaded one): the units with their life and what lies on them, each player's champ,
    /// level and items, and the return of a dead hero.
    /// </summary>
    public void Take(LaneStanding standing)
    {
        foreach (var f in standing.Units)
        {
            var unit = Add(f.Id, f.Team, f.Hero);
            (unit.Life, unit.MaxLife) = (f.Life, f.MaxLife);
        }
        foreach (var e in standing.Effects)
            if (units.TryGetValue(e.Unit, out var affected)) affected.AffectedUntil = Math.Max(affected.AffectedUntil, e.UntilTick);
        for (int p = 0; p < standing.Sides.Length; p++)
            if (IsTeam(p) && standing.Sides[p] is { Champ.Length: > 0 } side)
                (Champs[p], Levels[p], ReturnsAt[p], Worn[p]) = (side.Champ, Math.Max(1, side.Level), side.ReturnsAtTick, side.Worn);
    }

    ShownUnit Add(EntityId id, int team, bool hero)
    {
        if (!units.TryGetValue(id, out var unit)) units[id] = unit = new ShownUnit(id, team, hero);
        return unit;
    }

    static bool IsTeam(int player) => player is >= 0 and < LeagueNames.Teams;
}
