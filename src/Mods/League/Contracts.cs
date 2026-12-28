using Core.Game;
using Sadk.Engine;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// The names the mod's parts and the map share. A change here is a change for every lane of the work (README.md).
/// </summary>
public static class LeagueNames
{
    /// <summary>
    /// The kinds of the mod's definitions; an XML element is the kind's name with a capital (<c>&lt;LeagueChamp&gt;</c>).
    /// </summary>
    public const string ChampKind = "leagueChamp", GoodKind = "leagueGood", ItemKind = "leagueItem";

    /// <summary>
    /// The settler classes: a wave's soldier, a hero, the ward.
    /// </summary>
    public const string MinionClass = "league.minion", HeroClass = "league.hero", WardClass = "league.ward";

    /// <summary>
    /// The settler goods of those classes (<c>defs/league.xml</c>).
    /// </summary>
    public const string MinionGood = "league.minion", HeroGood = "league.hero", WardGood = "league.ward";

    /// <summary>
    /// The map's named points, each followed by the team's number (0 or 1): the headquarters, the tower, where a wave and a
    /// hero appear, the shop.
    /// </summary>
    public const string BasePoint = "base", TowerPoint = "tower", SpawnPoint = "spawn", ShopPoint = "shop";

    /// <summary>
    /// The lane's way points, numbered from 0 at team 0's tower to the last at team 1's (<c>lane0</c>, <c>lane1</c>, …).
    /// Team 0 walks them upwards, team 1 downwards.
    /// </summary>
    public const string LanePoint = "lane";

    /// <summary>
    /// The two teams are the players 0 and 1: 0 the Scots on the ice, 1 the Egyptians in the sand.
    /// </summary>
    public const int Teams = 2;

    /// <summary>
    /// The name of a team's point.
    /// </summary>
    public static string Point(string kind, int team) => kind + team;
}

/// <summary>
/// A hero's body slots: one item each, shown on the hero.
/// </summary>
public enum ItemSlot { Head, Face, Hand, Ring }

/// <summary>
/// The stats a champ starts with and a good or an item adds. An item's own values come on top of the goods it was built
/// from (<see cref="LeagueItemDef.First"/>, <see cref="LeagueItemDef.Second"/>): nothing is lost when an item is built.
/// </summary>
public abstract class StatDef : Def
{
    int life, armour, damage, range, speed, haste, power, bounty;

    /// <summary>Life points.</summary>
    public int Life { get => life; set => Set(ref life, value); }

    /// <summary>Armour: a hit of d does d · 100 / (100 + armour), at least 1.</summary>
    public int Armour { get => armour; set => Set(ref armour, value); }

    /// <summary>The damage of a basic attack.</summary>
    public int Damage { get => damage; set => Set(ref damage, value); }

    /// <summary>The reach of a basic attack in cells (1: at close quarters).</summary>
    public int Range { get => range; set => Set(ref range, value); }

    /// <summary>The walking speed in percent of a settler's (a champ: its own; a good or item: added).</summary>
    public int Speed { get => speed; set => Set(ref speed, value); }

    /// <summary>The ability's cooldown shortened, in percent.</summary>
    public int Haste { get => haste; set => Set(ref haste, value); }

    /// <summary>The ability's strength raised, in percent.</summary>
    public int Power { get => power; set => Set(ref power, value); }

    /// <summary>More coin per kill, in percent.</summary>
    public int Bounty { get => bounty; set => Set(ref bounty, value); }
}

/// <summary>
/// A champ (<c>&lt;LeagueChamp&gt;</c>): its figure, its own stats and its one ability.
/// </summary>
public sealed class LeagueChampDef : StatDef
{
    string figure = "", look = "", ability = "";
    int attackTicks = 20, cooldown = 300;
    Sadk.Engine.Content.ProjectileType projectile = Sadk.Engine.Content.ProjectileType.Arrow;

    /// <summary>Its portrait in the panels: the name of a <c>game/npc/&lt;name&gt;.xml</c> (Garibald, olympus, moped, …).</summary>
    public string Figure { get => figure; set => Set(ref figure, value); }

    /// <summary>The key of the settler good its hero is drawn as (<c>league.figure.garibald</c>): what he holds is the good's
    /// <c>GfxGood</c>, his model its entry in <c>visuals/settlers.xml</c>. Empty: a settler without a figure.</summary>
    public string Look { get => look; set => Set(ref look, value); }

    /// <summary>The ability's name: a piece the heroes' lane registers (<c>league.ability.rally</c>, …).</summary>
    public string Ability { get => ability; set => Set(ref ability, value); }

    /// <summary>The ticks between two basic attacks.</summary>
    public int AttackTicks { get => attackTicks; set => Set(ref attackTicks, value); }

    /// <summary>What a basic attack from afar shoots: an arrow, a crossbow's bolt or a sling's stone.</summary>
    public Sadk.Engine.Content.ProjectileType Projectile { get => projectile; set => Set(ref projectile, value); }

    /// <summary>The ability's cooldown in ticks.</summary>
    public int Cooldown { get => cooldown; set => Set(ref cooldown, value); }
}

/// <summary>
/// A good of the shop (<c>&lt;LeagueGood&gt;</c>): one of the game's goods as a component, with a small stat of its own. It lies
/// in the hero's bag of <see cref="Bag"/> places until an item is built from it.
/// </summary>
public sealed class LeagueGoodDef : StatDef
{
    /// <summary>The places in a hero's bag.</summary>
    public const int Bag = 4;

    string good = "";
    int price;
    bool consumable;
    int heal;

    /// <summary>The key of the game's good it is (plank, iron, coal, …), for its picture and name.</summary>
    public string Good { get => good; set => Set(ref good, value); }

    /// <summary>The price in coin.</summary>
    public int Price { get => price; set => Set(ref price, value); }

    /// <summary>Used up when bought (a pretzel, a beer): it heals <see cref="Heal"/> and takes no place in the bag.</summary>
    public bool Consumable { get => consumable; set => Set(ref consumable, value); }

    /// <summary>The life a consumable gives back.</summary>
    public int Heal { get => heal; set => Set(ref heal, value); }
}

/// <summary>
/// An item of the shop (<c>&lt;LeagueItem&gt;</c>): built from two goods of the bag and coin, worn in one body slot. Its stats
/// are its two goods' plus its own values here; its effect is a piece the heroes' lane registers.
/// </summary>
public sealed class LeagueItemDef : StatDef
{
    ItemSlot slot;
    string first = "", second = "", effect = "", mesh = "";
    int price;

    /// <summary>The body slot it is worn in.</summary>
    public ItemSlot Slot { get => slot; set => Set(ref slot, value); }

    /// <summary>The keys of the two <see cref="LeagueGoodDef"/> it is built from.</summary>
    public string First { get => first; set => Set(ref first, value); }

    /// <inheritdoc cref="First"/>
    public string Second { get => second; set => Set(ref second, value); }

    /// <summary>The coin it costs on top of its two goods.</summary>
    public int Price { get => price; set => Set(ref price, value); }

    /// <summary>The name of its special effect (<c>league.effect.slow</c>, …); empty for none.</summary>
    public string Effect { get => effect; set => Set(ref effect, value); }

    /// <summary>The lobby's vanity item it is drawn as (an <c>Item</c> name of <c>lobby/config/avatar_items.xml</c> without
    /// its tribe and sex: Crown, SunGlasses, Sword, …).</summary>
    public string Mesh { get => mesh; set => Set(ref mesh, value); }
}

// ── what happens, for the screen and the map's script ─────────────────────────────────────────────────────────────

/// <summary>A hero entered the lane (at the match's start or after its death).</summary>
public sealed record HeroSpawned(EntityId Hero, int Player, string Champ) : SimEvent;

/// <summary>A lane unit (a wave's soldier, a hero, the ward) lost or gained life.</summary>
public sealed record LaneUnitLifeChanged(EntityId Unit, int Life, int MaxLife, EntityId By) : SimEvent;

/// <summary>A lane unit died; <paramref name="By"/> is the unit or building that killed it, if any.</summary>
public sealed record LaneUnitDied(EntityId Unit, int Player, bool Hero, EntityId By, int ByPlayer, MapPos Cell) : SimEvent;

/// <summary>A hero's recall began (it is home at <paramref name="HomeAtTick"/>) or, with <paramref name="HomeAtTick"/> 0, ended
/// before that: by a hit, by another order, or because the hero is home.</summary>
public sealed record HeroRecalls(EntityId Hero, int Player, int HomeAtTick) : SimEvent;

/// <summary>A hero reached a level.</summary>
public sealed record HeroLevelled(EntityId Hero, int Player, int Level) : SimEvent;

/// <summary>A dead hero comes back at the tick.</summary>
public sealed record HeroReturns(int Player, int AtTick) : SimEvent;

/// <summary>A hero used its ability, at a cell or on a unit.</summary>
public sealed record AbilityUsed(EntityId Hero, int Player, string Ability, MapPos Cell, EntityId Target, int ReadyAtTick) : SimEvent;

/// <summary>A player's coin changed.</summary>
public sealed record CoinChanged(int Player, int Coin) : SimEvent;

/// <summary>A player's bag or worn items changed: the keys of the goods in the bag and of the item in each slot (empty: none).</summary>
public sealed record LoadoutChanged(int Player, string[] Bag, string[] Worn) : SimEvent;

/// <summary>A hero's stats changed (a purchase, a level, an effect).</summary>
public sealed record HeroStatsChanged(EntityId Hero, int Player, int Level, int MaxLife, int Armour, int Damage, int Range, int Speed) : SimEvent;

/// <summary>A wave left a team's base.</summary>
public sealed record WaveLeft(int Team, int Number, int Soldiers) : SimEvent;

/// <summary>A team's tower or headquarters lost life.</summary>
public sealed record LaneBuildingHit(EntityId Building, int Team, bool Headquarters, int Life, int MaxLife, EntityId By) : SimEvent;

/// <summary>A team's tower fell.</summary>
public sealed record TowerFell(int Team) : SimEvent;

/// <summary>The match is decided: the team whose enemy's headquarters fell.</summary>
public sealed record LeagueDecided(int Winner) : SimEvent;

/// <summary>A ward was put down or went away.</summary>
public sealed record WardChanged(EntityId Ward, int Player, MapPos Cell, bool Placed) : SimEvent;

// ── what a player orders ──────────────────────────────────────────────────────────────────────────────────────────

/// <summary>Chooses the sender's champ (a <see cref="LeagueChampDef"/>'s key) before its hero first appears.</summary>
[GameCommand("league.pick")]
public sealed record PickChamp(string Champ) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => ctx.World.System<HeroSystem>().CanPick(ctx.Sender, Champ);
    public void Execute(CommandContext ctx) => ctx.World.System<HeroSystem>().Pick(ctx.Sender, Champ);
}

/// <summary>Sends the sender's hero to a cell.</summary>
[GameCommand("league.move")]
public sealed record MoveHero(int X, int Y) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => ctx.World.System<HeroSystem>().CanOrder(ctx.Sender);
    public void Execute(CommandContext ctx) => ctx.World.System<HeroSystem>().Move(ctx.Sender, new MapPos(X, Y));
}

/// <summary>Sends the sender's hero to a cell, fighting every enemy that comes into its sight on the way.</summary>
[GameCommand("league.attackmove")]
public sealed record AttackMoveHero(int X, int Y) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => ctx.World.System<HeroSystem>().CanOrder(ctx.Sender);
    public void Execute(CommandContext ctx) => ctx.World.System<HeroSystem>().AttackMove(ctx.Sender, new MapPos(X, Y));
}

/// <summary>Orders the sender's hero to attack a unit or a building of the enemy's with its basic attack.</summary>
[GameCommand("league.attack")]
public sealed record AttackWithHero(long Target) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => ctx.World.System<HeroSystem>().CanAttack(ctx.Sender, new EntityId(Target));
    public void Execute(CommandContext ctx) => ctx.World.System<HeroSystem>().Attack(ctx.Sender, new EntityId(Target));
}

/// <summary>Uses the sender's hero's ability at a cell and, for an ability that takes one, on a target (0: none).</summary>
[GameCommand("league.ability")]
public sealed record UseAbility(int X, int Y, long Target = 0) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => ctx.World.System<HeroSystem>().CanUseAbility(ctx.Sender, new MapPos(X, Y), new EntityId(Target));
    public void Execute(CommandContext ctx) => ctx.World.System<HeroSystem>().UseAbility(ctx.Sender, new MapPos(X, Y), new EntityId(Target));
}

/// <summary>Starts the sender's hero's recall: it stands still for a while and is then at its team's spawn point; a hit or
/// another order ends it.</summary>
[GameCommand("league.recall")]
public sealed record RecallHero : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => ctx.World.System<HeroSystem>().CanRecall(ctx.Sender);
    public void Execute(CommandContext ctx) => ctx.World.System<HeroSystem>().Recall(ctx.Sender);
}

/// <summary>Buys a good or an item (its key) for the sender; the hero has to stand at its team's shop.</summary>
[GameCommand("league.buy")]
public sealed record Buy(string Key) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => ctx.World.System<HeroSystem>().CanBuy(ctx.Sender, Key);
    public void Execute(CommandContext ctx) => ctx.World.System<HeroSystem>().Buy(ctx.Sender, Key);
}

/// <summary>Puts the sender's ward down on a cell; an earlier one goes home.</summary>
[GameCommand("league.ward")]
public sealed record PlaceWard(int X, int Y) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => ctx.World.System<HeroSystem>().CanPlaceWard(ctx.Sender, new MapPos(X, Y));
    public void Execute(CommandContext ctx) => ctx.World.System<HeroSystem>().PlaceWard(ctx.Sender, new MapPos(X, Y));
}

/// <summary>
/// The mod's entry point: its three kinds of definitions.
/// </summary>
public sealed class LeagueMod : IMod, IDataStage
{
    public void OnLoad(ModContext ctx) => ctx.AddDataStage(this);

    public void Definitions(DataStageContext ctx)
    {
        ctx.Registry.DefineKind<LeagueChampDef>(LeagueNames.ChampKind, ctx.ModId);
        ctx.Registry.DefineKind<LeagueGoodDef>(LeagueNames.GoodKind, ctx.ModId);
        ctx.Registry.DefineKind<LeagueItemDef>(LeagueNames.ItemKind, ctx.ModId);
    }
}

// ── lane A, round two: how the units move and strike, for the screen ──────────────────────────────────────────────

/// <summary>A wave's soldier or a hero sets out in a straight line over the fine grid, from where the step under way ends to the next
/// corner of its way: the screen draws it on that line and turns it at once.</summary>
public sealed record UnitHeads(EntityId Unit, FinePos From, FinePos To) : SimEvent;

/// <summary>A lane unit raises its weapon at a target: the blow lands, or the shot leaves, at <paramref name="LandsAtTick"/>, and the
/// unit is ready again at <paramref name="EndsAtTick"/>.</summary>
public sealed record BlowBegins(EntityId Unit, EntityId Target, int LandsAtTick, int EndsAtTick) : SimEvent;

/// <summary>A lane unit broke off its blow before it landed: another order, or the target is gone.</summary>
public sealed record BlowDropped(EntityId Unit) : SimEvent;

// ── the heroes' growth ────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>A hero learned from an enemy's death near it: its experience since the match's start.</summary>
public sealed record ExperienceGained(EntityId Hero, int Player, int Experience) : SimEvent;
