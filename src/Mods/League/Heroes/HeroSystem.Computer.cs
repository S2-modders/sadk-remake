using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// The hero of a player nobody plays, a few rules looked through from the top every <see cref="LeagueHeroRulesDef.ThinkTicks"/>
/// ticks:
/// <list type="number">
/// <item>buy what the champ's build (<see cref="LeagueBuildDef"/>) wants next;</item>
/// <item>go home with little life and stay until it is healed;</item>
/// <item>bring down the enemy's building when a few blows are enough (<see cref="CanFinish"/>), whoever stands in the way;</item>
/// <item>keep out of the enemy tower's range without soldiers there;</item>
/// <item>step back when it would soon be dead where it stands (<see cref="SoonDead"/>): too many enemies on it alone;</item>
/// <item>use the ability when it does something there (<see cref="IHeroAbility.Choose"/>, each ability's own judgement);</item>
/// <item>attack (<see cref="Prey"/>): the enemy's hero when it wins the duel, the enemy's building, a soldier its next blow kills, the
/// nearest one;</item>
/// <item>walk with its wave.</item>
/// </list>
/// It gives its hero the orders a player gives and knows nothing a player does not see. It draws no dice: the same match, the same
/// orders.
/// </summary>
public sealed partial class HeroSystem
{
    void Think(HeroPlayer p)
    {
        // both players' in the same tick: one of them a tick before the other answered what happens every ten ticks (a wave, the coin,
        // the healing) sooner, and won more matches of the same champ against itself
        if (HeroOf(p.Player) is not { Recalling: false } hero || World.Tick % Math.Max(1, Numbers.ThinkTicks) != 0) return;
        bool atBase = AtBase(hero);
        if (hero.Life * 100 <= hero.MaxLife * Numbers.RetreatPercent) p.Retreating = true;
        else if (atBase && hero.Life * 100 >= hero.MaxLife * Numbers.LeavePercent) p.Retreating = false;
        // it buys while it heals, but does not turn back for the shop on its way out of a fight
        if ((atBase || !p.Retreating) && Shops(p, hero)) return;
        var around = Lane.UnitsNear(hero.Cell, Numbers.Sight).Where(u => u is not Ward).ToList();
        if (p.Retreating)
        {
            TryAbility(p, hero, around, null, fleeing: true);
            GoHome(p, hero);
            return;
        }

        bool alone = AloneAtTower(hero);
        if (CanFinish(hero) is { } last)
        {
            TryAbility(p, hero, around, last, fleeing: false);
            if (hero.Order != HeroOrder.Attack || hero.Target != last.Id) Attack(p.Player, last.Id);
        }
        else if (alone && UnderTower(hero, hero.Cell, 0)) WalkHome(p);
        else if (SoonDead(hero, around))
        {
            TryAbility(p, hero, around, null, fleeing: true);
            WalkHome(p);
        }
        else if (Prey(hero, around, alone) is { } prey)
        {
            TryAbility(p, hero, around, prey, fleeing: false);
            if (hero.Order != HeroOrder.Attack || hero.Target != prey.Id) Attack(p.Player, prey.Id);
        }
        else if (Front(p.Player) is { } front && HexGrid.Distance(hero.Cell, front) > 1) Move(p.Player, front);
    }

    // uses the ability where it judges it worth it now, if it can
    void TryAbility(HeroPlayer p, Hero hero, List<LaneUnit> around, HeroTarget? prey, bool fleeing)
    {
        if (World.Tick < p.AbilityReadyAtTick) return;
        var use = NewUse(hero, hero.Cell, EntityId.None);
        var rival = around.OfType<Hero>().FirstOrDefault(h => h.Team != hero.Team);
        if (PieceOf(use.Def).Choose(use, new HeroMoment(prey, rival, fleeing, around)) is { } at && CanUseAbility(p.Player, at.Cell, at.Target).Accepted)
            UseAbility(p.Player, at.Cell, at.Target);
    }

    // ── home ───────────────────────────────────────────────────────────────────────────────────────────────────────

    bool AtBase(Hero hero) => IsHome(hero) || AtShop(hero);

    void WalkHome(HeroPlayer p)
    {
        if (Lane.Point(LeagueNames.SpawnPoint, p.Player) is { } spawn) Move(p.Player, spawn);
    }

    // to the spawn point by a recall, on foot while an enemy is near; there it stays
    void GoHome(HeroPlayer p, Hero hero)
    {
        if (IsHome(hero)) return;
        if (!AtShop(hero) && IsClear(hero) && CanRecall(p.Player).Accepted) Recall(p.Player);
        else WalkHome(p);
    }

    // no enemy near enough to end a recall
    bool IsClear(Hero hero) => !UnderTower(hero, hero.Cell, 1) && !EnemiesNear(hero, Numbers.RecallClear).Any();

    IEnumerable<LaneUnit> EnemiesNear(Hero hero, int radius) => Lane.UnitsNear(hero.Cell, radius).Where(u => u.Team != hero.Team && u is not Ward);

    // ── the shop ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The champ's own build, else the first general one whose minimums it reaches; null when there is none.
    /// </summary>
    public LeagueBuildDef? BuildOf(string champ)
    {
        var builds = World.Registry!.Entries(HeroNames.BuildKind).Select(e => e.As<LeagueBuildDef>()).ToList();
        var stats = World.Registry.Get<LeagueChampDef>(champ);
        return builds.Find(b => b.Champ == champ) ?? builds.Find(b => b.Champ.Length == 0 && stats.Life >= b.MinLife && stats.Range >= b.MinRange);
    }

    // buys what it can of its build's next item at home, or starts home for the whole of it; false when there is nothing to do
    bool Shops(HeroPlayer p, Hero hero)
    {
        if (NextWare(p) is not { } next) return false;
        if (!AtBase(hero))
        {
            if (p.Coin < next.Whole || !IsClear(hero) || !CanRecall(p.Player).Accepted) return false;
            Recall(p.Player);
            return true;
        }
        if (p.Coin < next.Price) return false;
        if (AtShop(hero))
        {
            if (!CanBuy(p.Player, next.Key).Accepted) return false;
            Buy(p.Player, next.Key);
        }
        else if (Lane.Point(LeagueNames.ShopPoint, p.Player) is { } shop) Move(p.Player, shop);
        return true;
    }

    // what the build wants next: a good its next item is built from, or that item; and what the item costs from here on
    (string Key, int Price, int Whole)? NextWare(HeroPlayer p)
    {
        if (BuildOf(p.Champ) is not { } build) return null;
        var keys = build.ItemKeys();
        // on from the last one it wears: an earlier one may have given way to it
        int next = Array.FindLastIndex(keys, key => p.Worn.Contains(key)) + 1;
        if (next == keys.Length)
        {
            int free = LeagueGoodDef.Bag - p.Bag.Count;
            return build.Filling.Length > 0 && free > 0 ? (build.Filling, Good(build.Filling).Price, Good(build.Filling).Price * free) : null;
        }
        var item = Item(keys[next]);
        var bag = p.Bag.ToList();
        var missing = new[] { item.First, item.Second }.Where(good => !bag.Remove(good)).ToList();
        int whole = item.Price + missing.Sum(good => Good(good).Price);
        return missing.Count > 0 ? (missing[0], Good(missing[0]).Price, whole) : (keys[next], item.Price, whole);
    }

    // ── the fight ──────────────────────────────────────────────────────────────────────────────────────────────────

    // the enemy's tower stands and none of the hero's own soldiers draws its shots
    bool AloneAtTower(Hero hero) => Lane.Tower(1 - hero.Team) is { } tower
        && !Lane.UnitsNear(tower.Cell, Lane.Numbers.TowerRange).Any(u => u.Team == hero.Team && u is not (Hero or Ward));

    // whether the cell is in the range of the enemy's tower, made so many cells wider
    bool UnderTower(Hero hero, MapPos cell, int wider) =>
        Lane.Tower(1 - hero.Team) is { } tower && HexGrid.Distance(cell, tower.Cell) <= Lane.Numbers.TowerRange + wider;

    /// <summary>
    /// Whether the hero would be dead within <see cref="LeagueHeroRulesDef.DangerTicks"/> if it stayed and the enemies in reach of it struck
    /// it: the enemy's soldiers share their blows between it and its own soldiers beside it, the enemy's hero strikes it alone.
    /// </summary>
    internal bool SoonDead(Hero hero, List<LaneUnit> around)
    {
        // what a tick costs it, in thousandths of life
        long soldiers = 0, rival = 0;
        int beside = 1;
        foreach (var u in around)
        {
            int distance = HexGrid.Distance(u.Cell, hero.Cell);
            if (u.Team == hero.Team)
            {
                if (u is WaveSoldier && distance <= Near) beside++;
            }
            else if (u is WaveSoldier s && distance <= s.Range + Near) soldiers += 1000L * LaneUnit.AfterArmour(s.Damage, hero.Armour) / Math.Max(1, s.AttackTicks);
            else if (u is Hero h && distance <= h.Range + Near) rival += 1000L * LaneUnit.AfterArmour(h.Damage, hero.Armour) / Math.Max(1, h.AttackTicks);
        }
        return (soldiers / beside + rival) * Numbers.DangerTicks > 1000L * hero.Life;
    }

    // how near a soldier is beside the hero, in cells
    const int Near = 2;

    /// <summary>
    /// The enemy's tower, or his headquarters once it fell, when <see cref="LeagueHeroRulesDef.FinishBlows"/> of the hero's blows bring it
    /// down and he has half his life for the way through the enemy's soldiers; null otherwise.
    /// </summary>
    internal HeroTarget? CanFinish(Hero hero) =>
        hero.Life * 2 >= hero.MaxLife && Next(hero) is { } building && Lane.LifeOf(building.Id).Life <= Numbers.FinishBlows * hero.Damage
            ? new(null, building, building.Cell) : null;

    /// <summary>
    /// The ticks the one hero's basic attacks need to kill the other one as both are now.
    /// </summary>
    static long TicksToKill(Hero by, Hero other) => (long)other.Life * by.AttackTicks / LaneUnit.AfterArmour(by.Damage, other.Armour);

    /// <summary>
    /// What a computer player's hero attacks now, the first of: the enemy's hero when it wins the duel or its next two blows end it; the
    /// enemy's building when it sees it, for that ends the match, and from anywhere while the enemy's hero is dead; a soldier in reach that its next
    /// blow kills; the nearest enemy unit. Alone at the enemy's tower only what it reaches from outside the tower's range, and the enemy's
    /// hero at its tower only to end it.
    /// </summary>
    internal HeroTarget? Prey(Hero hero, List<LaneUnit> around, bool alone)
    {
        var rival = HeroOf(1 - hero.Team);
        if (rival is { Targetable: true } && Sees(hero, rival.Cell) && Reaches(rival.Cell))
        {
            bool nearlyDead = rival.Life <= 2 * LaneUnit.AfterArmour(hero.Damage, rival.Armour);
            if (nearlyDead || TicksToKill(hero, rival) < TicksToKill(rival, hero) && !UnderTower(hero, rival.Cell, -hero.Range)) return new(rival, null, rival.Cell);
        }
        if (Next(hero) is { } building && (rival is null || Sees(hero, building.Cell))
            && (!alone || !UnderTower(hero, Beside(new(null, building, building.Cell), hero), 0))) return new(null, building, building.Cell);
        LaneUnit? last = null, nearest = null;
        int least = int.MaxValue;
        // by their ids, so of equally near ones the first stays
        foreach (var u in around)
        {
            if (u.Team == hero.Team || !Reaches(u.Cell)) continue;
            int distance = HexGrid.Distance(u.Cell, hero.Cell);
            if (last is null && !u.IsHero && distance <= hero.Range + 1 && u.Life <= LaneUnit.AfterArmour(hero.Damage, u.Armour)) last = u;
            if (distance < least) (nearest, least) = (u, distance);
        }
        return (last ?? nearest) is { } unit ? new(unit, null, unit.Cell) : null;

        bool Reaches(MapPos cell) => !alone || !UnderTower(hero, cell, 1 - hero.Range);
    }

    bool Sees(Hero hero, MapPos cell) => HexGrid.Distance(cell, hero.Cell) <= Numbers.Sight;

    // the building the hero's team has to bring down next: the enemy's tower, then its headquarters
    Building? Next(Hero hero) => Lane.Tower(1 - hero.Team) ?? Lane.Headquarters(1 - hero.Team);

    static LaneUnit? Nearest(IEnumerable<LaneUnit> units, MapPos cell) =>
        units.OrderBy(u => HexGrid.Distance(u.Cell, cell)).ThenBy(u => u.Id.Value).FirstOrDefault();

    // the nearest enemy unit in sight, else the enemy's tower, else its headquarters, if in sight
    internal (EntityId Id, MapPos Cell)? NearestEnemy(Hero hero)
    {
        if (Nearest(EnemiesNear(hero, Numbers.Sight), hero.Cell) is { } unit) return (unit.Id, unit.Cell);
        return Next(hero) is { } building && Sees(hero, building.Cell) ? (building.Id, building.Cell) : null;
    }

    // the cell of the player's soldier nearest to the enemy's base, else his own end of the lane
    MapPos? Front(int player)
    {
        if (Lane.Point(LeagueNames.BasePoint, 1 - player) is { } goal
            && Nearest(Lane.UnitsNear(goal, Map.Width + Map.Height).Where(u => u.Team == player && u is not (Hero or Ward)), goal) is { } soldier) return soldier.Cell;
        var lane = Lane.LanePoints;
        return lane.Count == 0 ? null : player == 0 ? lane[0] : lane[^1];
    }
}
