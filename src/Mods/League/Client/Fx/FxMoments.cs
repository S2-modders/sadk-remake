using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League.Client.Fx;

/// <summary>
/// Something to be heard or seen on the lane.
/// </summary>
/// <param name="Name">the moment's name in <c>assets/league/fx.xml</c></param>
/// <param name="At">the unit or building it happens at; none for one with a cell alone, or one of the interface</param>
/// <param name="Cell">the cell it happens at, also where <paramref name="At"/> is no more to be found; none when only the unit says it</param>
/// <param name="Own">the own hero does or suffers it</param>
public readonly record struct FxMoment(string Name, EntityId At, MapPos Cell, bool Own);

/// <summary>
/// Reads the lane's moments out of the match's events: a blow that lands, a hero that levels, a tower that falls. The swings, the shots
/// and the cries of the dying are none of them: those come with the settlers' own clips. Without Godot, so that it is tested as it is.
/// </summary>
/// <param name="local">the local player; one beyond the two teams only watches</param>
/// <param name="abilityTicks">how long an ability runs, by its key: its strike lands then</param>
/// <param name="happens">takes each moment, in the tick it happens</param>
public sealed class FxMoments(int local, Func<string, int> abilityTicks, Action<FxMoment> happens)
{
    /// <summary>
    /// The moments with no more to their names; <c>cast.</c>, <c>land.</c> and <c>on.</c> are followed by an ability's or an effect's key.
    /// </summary>
    public const string Hit = "hit", HitBuilding = "hit.building", Crumble = "crumble", Death = "death", HeroDeath = "death.hero", TowerShot = "shot.tower",
        Cast = "cast.", Land = "land.", On = "on.", Level = "level", Recall = "recall", Home = "home", Spawn = "spawn", TowerFalls = "fall.tower",
        HeadquartersFalls = "fall.headquarters", OwnLevel = "own.level", OwnBuy = "own.buy", OwnItem = "own.item", OwnMeal = "own.meal", OwnCoin = "own.coin";

    /// <summary>
    /// The share of its life, in percent, from which on a building burns.
    /// </summary>
    public const int BurnsPercent = 35;

    // a strike on its way
    readonly record struct Strike(string Ability, MapPos Cell, bool Own, int Tick);

    readonly EntityId[] hero = [EntityId.None, EntityId.None];
    readonly bool[] came = new bool[LeagueNames.Teams];
    readonly Dictionary<EntityId, (int Until, int Player)> recalls = new();
    readonly HashSet<EntityId> units = new();
    readonly List<Strike> strikes = new();
    // the teams' buildings that have been hit, and the one that burns
    readonly EntityId[] towers = [EntityId.None, EntityId.None], headquarters = [EntityId.None, EntityId.None];
    string[] worn = [];
    int bag, coin = -1;
    // the own coin went down in this record, and something was put into the bag or on
    bool paid, bought;

    /// <summary>
    /// The heroes' recalls under way: until when each stands still.
    /// </summary>
    public IReadOnlyDictionary<EntityId, (int Until, int Player)> Recalls => recalls;

    /// <summary>
    /// A building burns from now on (its life fell to <see cref="BurnsPercent"/>), or no longer: it fell.
    /// </summary>
    public Action<EntityId, bool>? Burns { get; init; }

    readonly HashSet<EntityId> burning = new();

    static bool IsTeam(int player) => player is >= 0 and < LeagueNames.Teams;

    bool IsOwn(EntityId id) => id.IsValid && IsTeam(local) && hero[local] == id;

    /// <summary>
    /// What a match had before its screen came (a loaded one), which no event tells again: the heroes and their recalls, the strikes on
    /// their way, a building that burns, and the own bag, items and coin that the next purchase is counted from.
    /// </summary>
    public void Know(LaneStanding standing)
    {
        foreach (var u in standing.Units) units.Add(u.Id);
        for (int p = 0; p < standing.Sides.Length; p++)
        {
            if (!IsTeam(p) || standing.Sides[p] is not { Champ.Length: > 0 } side) continue;
            hero[p] = side.Hero;
            came[p] = side.Hero.IsValid || side.ReturnsAtTick >= 0;
            if (p == local) (worn, bag, coin) = (side.Worn, side.Bag.Length, side.Coin);
            if (side.HomeAtTick <= standing.Tick) continue;
            recalls[side.Hero] = (side.HomeAtTick, p);
            Happens(Recall, side.Hero, own: p == local);
        }
        foreach (var a in standing.Abilities) strikes.Add(new(a.Ability, a.Cell, IsOwn(a.Hero), a.UntilTick));
        foreach (var b in standing.Lane.Buildings)
        {
            if (!IsTeam(b.Team) || !b.Id.IsValid) continue;
            (b.Headquarters ? headquarters : towers)[b.Team] = b.Id;
            Watch(b.Id, b.Life, b.MaxLife);
        }
    }

    /// <summary>
    /// One event of a tick, in the order they come.
    /// </summary>
    public void Hear(SimEvent e, int tick)
    {
        switch (e)
        {
            case EntityAdded { Type.Key: LeagueNames.MinionGood or LeagueNames.HeroGood } a:
                units.Add(a.Id);
                break;
            case EntityRemoved r:
                units.Remove(r.Id);
                break;
            case HeroSpawned s when IsTeam(s.Player):
                hero[s.Player] = s.Hero;
                if (came[s.Player]) Happens(Spawn, s.Hero, own: s.Player == local);
                came[s.Player] = true;
                break;
            // a hit has somebody who struck it; a life gained and a new full life have not
            case LaneUnitLifeChanged l when l.By.IsValid:
                Happens(Hit, l.Unit, own: IsOwn(l.Unit) || IsOwn(l.By));
                break;
            case LaneUnitDied d:
                units.Remove(d.Unit);
                happens(new(d.Hero ? HeroDeath : Death, d.Unit, d.Cell, IsOwn(d.Unit) || IsOwn(d.By)));
                if (IsOwn(d.By)) Happens(OwnCoin, EntityId.None, own: true);
                break;
            case LaneBuildingHit b:
                HearBuilding(b);
                break;
            case TowerFell t when IsTeam(t.Team):
                Falls(TowerFalls, towers[t.Team], t.Team != local);
                break;
            // a verdict leaves both standing
            case LeagueDecided w when IsTeam(w.Winner) && headquarters[1 - w.Winner].IsValid && fallen == 1 - w.Winner:
                Falls(HeadquartersFalls, headquarters[1 - w.Winner], w.Winner == local);
                break;
            // a tower's arrow; the units' shots come with their clips
            case ProjectileAdded p when p.Source.IsValid && !units.Contains(p.Source):
                Happens(TowerShot, p.Source, own: IsOwn(p.Target));
                break;
            case AbilityUsed u:
                Happens(Cast + u.Ability, u.Hero, own: IsOwn(u.Hero));
                strikes.Add(new(u.Ability, u.Cell, IsOwn(u.Hero), tick + abilityTicks(u.Ability)));
                break;
            case LaneUnitAffected a:
                Happens(On + a.Source, a.Unit, own: IsOwn(a.Unit));
                break;
            case HeroLevelled l:
                Happens(Level, l.Hero, own: IsOwn(l.Hero));
                if (IsOwn(l.Hero)) Happens(OwnLevel, EntityId.None, own: true);
                break;
            case HeroRecalls { HomeAtTick: > 0 } r:
                recalls[r.Hero] = (r.HomeAtTick, r.Player);
                Happens(Recall, r.Hero, own: IsOwn(r.Hero));
                break;
            case HeroRecalls r when recalls.Remove(r.Hero, out var under):
                if (tick >= under.Until) Happens(Home, r.Hero, own: IsOwn(r.Hero));
                break;
            case CoinChanged m when m.Player == local:
                paid |= coin >= 0 && m.Coin < coin;
                coin = m.Coin;
                break;
            case LoadoutChanged l when l.Player == local:
                HearPurchase(l);
                break;
        }
    }

    /// <summary>
    /// The end of a tick's events.
    /// </summary>
    public void Pass(int tick)
    {
        // paid, and neither the bag nor the worn items changed: a meal, which is gone at once
        if (paid && !bought) Happens(OwnMeal, EntityId.None, own: true);
        paid = bought = false;
        for (int i = 0; i < strikes.Count; i++)
        {
            if (tick < strikes[i].Tick) continue;
            happens(new(Land + strikes[i].Ability, EntityId.None, strikes[i].Cell, strikes[i].Own));
            strikes.RemoveAt(i--);
        }
    }

    // the team whose headquarters has no life left
    int fallen = -1;

    void HearBuilding(LaneBuildingHit b)
    {
        if (!IsTeam(b.Team)) return;
        (b.Headquarters ? headquarters : towers)[b.Team] = b.Building;
        if (b.Headquarters && b.Life <= 0) fallen = b.Team;
        Happens(b.By.IsValid ? HitBuilding : Crumble, b.Building, own: IsOwn(b.By));
        Watch(b.Building, b.Life, b.MaxLife);
    }

    // a building with little life left burns
    void Watch(EntityId building, int life, int full)
    {
        if (life > 0 && life * 100 <= full * BurnsPercent && burning.Add(building)) Burns?.Invoke(building, true);
    }

    void Falls(string moment, EntityId building, bool own)
    {
        Happens(moment, building, own);
        if (burning.Remove(building)) Burns?.Invoke(building, false);
    }

    void HearPurchase(LoadoutChanged l)
    {
        bool item = false;
        for (int i = 0; i < l.Worn.Length; i++) item |= l.Worn[i].Length > 0 && (i >= worn.Length || worn[i] != l.Worn[i]);
        if (paid && (item || l.Bag.Length > bag))
        {
            bought = true;
            Happens(item ? OwnItem : OwnBuy, EntityId.None, own: true);
        }
        (worn, bag) = (l.Worn, l.Bag.Length);
    }

    void Happens(string name, EntityId at, bool own) => happens(new(name, at, MapPos.None, own));
}
