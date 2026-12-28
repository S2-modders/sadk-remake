using Core.Game;
using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// What the match remembers of a player's side of the game: his champ and hero, its level, coin, bag and worn items.
/// </summary>
public sealed class HeroPlayer
{
    [Saved] public int Player;

    /// <summary>The chosen champ's key; empty before the choice.</summary>
    [Saved] public string Champ = "";

    /// <summary>His hero, also after its death until the next one appears.</summary>
    [Saved] public EntityId Hero = EntityId.None;

    /// <summary>The tick the dead hero comes back at; -1 while it lives.</summary>
    [Saved] public int ReturnsAtTick = -1;

    /// <summary>The ability is ready from this tick on.</summary>
    [Saved] public int AbilityReadyAtTick;

    /// <summary>His hero's level, from 1, and its experience since the match's start; both outlive a death.</summary>
    [Saved] public int Level = 1;

    /// <inheritdoc cref="Level"/>
    [Saved] public int Experience;

    /// <summary>How often his hero has died, and the heroes it has killed itself since its last death.</summary>
    [Saved] public int Deaths, Spree;

    /// <summary>A computer player's hero is on its way home, or there, to heal.</summary>
    [Saved] public bool Retreating;

    [Saved] public int Coin;

    /// <summary>The keys of the goods in the bag.</summary>
    [Saved] public List<string> Bag = new();

    /// <summary>The key of the item worn in each <see cref="ItemSlot"/>; empty for none.</summary>
    [Saved] public string[] Worn = ["", "", "", ""];

    /// <summary>His ward, if one stands.</summary>
    [Saved] public EntityId Ward = EntityId.None;
}

/// <summary>
/// The heroes: each player's champ, hero, coin, bag and worn items, and what the players' orders do. The heroes act here, after
/// every settler has moved and the lane has fought (<see cref="Hero.Drive"/>). The parts: this file the players, picking,
/// appearing and orders; <c>HeroSystem.Fight.cs</c> the basic attack; <c>HeroSystem.Abilities.cs</c> the abilities and timed
/// effects; <c>HeroSystem.Recall.cs</c> the recall; <c>HeroSystem.Growth.cs</c> healing, experience and levels;
/// <c>HeroSystem.Ward.cs</c> sight and the ward; <c>HeroSystem.Computer.cs</c> a computer player's hero;
/// <c>Shop/HeroSystem.Shop.cs</c> coin, stats and the shop.
/// </summary>
[SimSystem("league.heroes", After = "league.lane")]
public sealed partial class HeroSystem : GameSystem
{
    [Saved] List<HeroPlayer> players = new();

    LeagueHeroRulesDef? numbers;

    /// <summary>
    /// The heroes' numbers that belong to no champ.
    /// </summary>
    public LeagueHeroRulesDef Numbers => numbers ??= World.Registry!.Get<LeagueHeroRulesDef>(HeroNames.Rules);

    /// <summary>
    /// The players' sides, by team; a loaded match's are the save's.
    /// </summary>
    public IReadOnlyList<HeroPlayer> Players => players;

    LaneSystem Lane => World.System<LaneSystem>();

    MapSystem Map => World.System<MapSystem>();

    public override void Start(MatchSetup setup)
    {
        for (int p = 0; p < LeagueNames.Teams; p++) players.Add(new HeroPlayer { Player = p, Coin = Numbers.StartCoin });
        On<LaneUnitDied>(UnitDied);
        On<TowerFell>(e => AddBounty(1 - e.Team, Numbers.TowerCoin, own: true));
        EndRecallsOnHits();
    }

    public override void Update()
    {
        EndBoosts();
        RunAbilities();
        foreach (var p in players)
        {
            if (!Plays(p.Player)) continue;
            Trickle(p);
            Appear(p);
            Mend(p);
            WatchWard(p);
            if (IsComputer(p.Player)) Think(p);
        }
        foreach (var p in players)
        {
            if (HeroOf(p.Player) is not { } hero) continue;
            // a hero in its recall stands still, whatever an idle hero does
            if (!StepRecall(hero)) hero.Drive();
        }
    }

    /// <summary>
    /// The player's living hero, or null.
    /// </summary>
    public Hero? HeroOf(int player) => PlayerOf(player) is { } p ? HeroById(p.Hero) : null;

    /// <summary>
    /// The living hero of the id, or null.
    /// </summary>
    public Hero? HeroById(EntityId id) => World.Settler(id) is Hero { Alive: true } h ? h : null;

    /// <summary>
    /// The player's side of the game; null for a player who is in no team.
    /// </summary>
    public HeroPlayer? PlayerOf(int player) => players.Find(p => p.Player == player);

    // one of the two teams with somebody playing it
    bool Plays(int player) => PlayerOf(player) is not null && World.System<PlayerTable>().IsActive(player);

    bool IsComputer(int player) => World.System<PlayerTable>()[player].Kind == SlotKind.Computer;

    static readonly CommandResult NoHero = CommandResult.Refused("no-hero");

    // ── the choice and the hero's coming and going ─────────────────────────────────────────────────────────────────

    public CommandResult CanPick(int player, string champ) =>
        !Plays(player) ? CommandResult.Refused("no-team")
        : PlayerOf(player)!.Champ.Length > 0 ? CommandResult.Refused("picked")
        : !World.Registry!.TryGet(LeagueNames.ChampKind, champ, out _) ? CommandResult.Refused("no-champ")
        : CommandResult.Ok;

    public void Pick(int player, string champ) => PlayerOf(player)!.Champ = champ;

    // Which champ a computer player draws: by a stream of the match's own seed, since the logic's generator starts every offline match
    // alike. The draw is made once: the champ is saved with the player.
    int DrawnChamp(int player, int count) => (int)new SimRandom(World.Setup.StreamSeed($"league.champ.{player}")).Next((uint)count);

    // a chosen champ's hero appears at once, a dead one's when its time is over; a human who chose none in time gets the first champ, a computer player one it draws
    void Appear(HeroPlayer p)
    {
        bool first = !p.Hero.IsValid;
        if (p.Champ.Length == 0)
        {
            if (!IsComputer(p.Player) && World.Tick < Numbers.PickTicks) return;
            // so one does not meet the same enemy in every match
            var champs = World.Registry!.Entries(LeagueNames.ChampKind);
            p.Champ = champs[IsComputer(p.Player) ? DrawnChamp(p.Player, champs.Count) : 0].Key;
        }
        if (!first && (p.ReturnsAtTick < 0 || World.Tick < p.ReturnsAtTick)) return;
        if (Lane.Point(LeagueNames.SpawnPoint, p.Player) is not { } spawn || Walkable(spawn) is not { } cell) return;
        var hero = (Hero)World.SpawnSettler(World.Registry!.Get("good", LeagueNames.HeroGood), p.Player, cell, leaveBuilding: false)!;
        hero.Champ = p.Champ;
        if (World.Registry.Get(LeagueNames.ChampKind, p.Champ).Definition is LeagueChampDef { Look.Length: > 0 } champ)
            World.System<SettlerSystem>().SetLook(hero, World.Registry.Get(BaseKinds.Good, champ.Look));
        p.Hero = hero.Id;
        p.ReturnsAtTick = -1;
        World.Emit(new HeroSpawned(hero.Id, p.Player, p.Champ));
        Equip(p);
        if (!first) return;
        World.Emit(new CoinChanged(p.Player, p.Coin));
        AnnounceLoadout(p);
    }

    void UnitDied(LaneUnitDied e)
    {
        if (e.Hero && PlayerOf(e.Player) is { } dead && dead.Hero == e.Unit)
        {
            dead.ReturnsAtTick = World.Tick + ReturnTicksOf(dead);
            dead.Retreating = false;
            dead.Deaths++;
            dead.Spree = 0;
            if (e.ByPlayer != e.Player && PlayerOf(e.ByPlayer) is { } victor && e.By == victor.Hero) victor.Spree++;
            World.Emit(new HeroReturns(dead.Player, dead.ReturnsAtTick));
            Lane.HeroSlain(LaneSystem.EnemyOf(dead.Player));
        }
        if (e.ByPlayer != e.Player && PlayerOf(e.ByPlayer) is { } killer)
            AddBounty(killer.Player, e.Hero ? Numbers.HeroCoin : Numbers.SoldierCoin, own: e.By == killer.Hero);
        LearnFrom(e);
    }

    // the nearest cell a unit can stand on
    MapPos? Walkable(MapPos cell)
    {
        foreach (var c in HexGrid.Spiral(cell, 8))
            if (Map.IsWalkable(c)) return c;
        return null;
    }

    // ── the orders ─────────────────────────────────────────────────────────────────────────────────────────────────

    public CommandResult CanOrder(int player) => HeroOf(player) is null ? NoHero : CommandResult.Ok;

    /// <summary>
    /// Sends the hero to the cell, or as near to it as one can stand.
    /// </summary>
    public void Move(int player, MapPos cell)
    {
        if (HeroOf(player) is not { } hero || Walkable(cell) is not { } goal) return;
        EndRecall(hero);
        hero.Give(HeroOrder.Move, goal, EntityId.None, MapPos.None);
    }

    /// <summary>
    /// Sends the hero to the cell, or as near to it as one can stand, fighting every enemy that comes into its sight on the way.
    /// </summary>
    public void AttackMove(int player, MapPos cell)
    {
        if (HeroOf(player) is not { } hero || Walkable(cell) is not { } goal) return;
        EndRecall(hero);
        hero.GiveMarch(goal);
    }

    public CommandResult CanAttack(int player, EntityId target) =>
        HeroOf(player) is not { } hero ? NoHero : TargetOf(hero, target) is null ? CommandResult.Refused("no-target") : CommandResult.Ok;

    public void Attack(int player, EntityId target)
    {
        if (HeroOf(player) is not { } hero || TargetOf(hero, target) is not { } t) return;
        EndRecall(hero);
        hero.Give(HeroOrder.Attack, t.Building is null ? t.Cell : Beside(t, hero), target, MapPos.None);
    }

    // the cell nearest to the hero from which it reaches the building
    internal MapPos Beside(in HeroTarget building, Hero hero)
    {
        var best = building.Cell;
        int least = int.MaxValue;
        foreach (var c in HexGrid.Spiral(building.Cell, hero.Range + 4))
            if (HexGrid.Distance(c, hero.Cell) is var d && d < least && Map.IsWalkable(c) && building.Distance(c) <= hero.Range)
                (best, least) = (c, d);
        return best;
    }
}
