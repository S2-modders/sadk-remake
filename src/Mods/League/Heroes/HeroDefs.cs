using Core.Game;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// The names of the heroes' own kinds of definitions and registries of pieces.
/// </summary>
public static class HeroNames
{
    /// <summary>
    /// The kinds: the heroes' rules (one entry, <see cref="Rules"/>), the abilities, the items' effects, the levels, what a
    /// computer player buys.
    /// </summary>
    public const string RulesKind = "leagueHeroRules", AbilityKind = "leagueAbility", EffectKind = "leagueEffect", LevelKind = "leagueLevel",
        BuildKind = "leagueBuild";

    /// <summary>
    /// The key of the one <see cref="LeagueHeroRulesDef"/>.
    /// </summary>
    public const string Rules = "league.heroRules";

    /// <summary>
    /// The registries of the named pieces: <see cref="IHeroAbility"/>, <see cref="IItemEffect"/>.
    /// </summary>
    public const string Abilities = "league.ability", Effects = "league.effect";
}

/// <summary>
/// The heroes' numbers that belong to no champ (<c>&lt;LeagueHeroRules key="league.heroRules"&gt;</c>). Times are ticks, reaches
/// are cells.
/// </summary>
public sealed class LeagueHeroRulesDef : Def
{
    int pickTicks = 300, returnTicks = 100, startCoin = 300, trickleTicks = 10, trickleCoin = 1, soldierCoin = 20, heroCoin = 200,
        towerCoin = 250, othersShare = 30, shopReach = 4, chase = 6, explore = 7, minSpeed = 20,
        wardReach = 5, wardSight = 9, wardTicks = 900, thinkTicks = 10, sight = 9,
        recallTicks = 60, healTicks = 10, regeneration = 2, homeReach = 5, homeHealing = 10,
        experienceReach = 12, soldierExperience = 10, heroExperience = 80, killExperience = 50, multiKillTicks = 300,
        retreatPercent = 30, leavePercent = 85, recallClear = 9, dangerTicks = 60, finishBlows = 3;

    /// <summary>A player who has chosen no champ by this tick gets the first.</summary>
    public int PickTicks { get => pickTicks; set => Set(ref pickTicks, value); }

    /// <summary>How long a dead hero of the first level is away; a higher level adds its own (<see cref="LeagueLevelDef.ReturnTicks"/>).</summary>
    public int ReturnTicks { get => returnTicks; set => Set(ref returnTicks, value); }

    /// <summary>The coin a player starts with.</summary>
    public int StartCoin { get => startCoin; set => Set(ref startCoin, value); }

    /// <summary>Every so many ticks <see cref="TrickleCoin"/> comes in.</summary>
    public int TrickleTicks { get => trickleTicks; set => Set(ref trickleTicks, value); }

    /// <inheritdoc cref="TrickleTicks"/>
    public int TrickleCoin { get => trickleCoin; set => Set(ref trickleCoin, value); }

    /// <summary>The bounty for a wave's soldier.</summary>
    public int SoldierCoin { get => soldierCoin; set => Set(ref soldierCoin, value); }

    /// <summary>The bounty for a hero.</summary>
    public int HeroCoin { get => heroCoin; set => Set(ref heroCoin, value); }

    /// <summary>What the enemy's fallen tower brings.</summary>
    public int TowerCoin { get => towerCoin; set => Set(ref towerCoin, value); }

    /// <summary>The percent of the bounty a player gets for a kill his hero did not make himself (his wave's, his tower's).</summary>
    public int OthersShare { get => othersShare; set => Set(ref othersShare, value); }

    /// <summary>How near its team's shop a hero has to stand to buy.</summary>
    public int ShopReach { get => shopReach; set => Set(ref shopReach, value); }

    /// <summary>How far from where it stood an idle hero follows the one who hit it.</summary>
    public int Chase { get => chase; set => Set(ref chase, value); }

    /// <summary>How far around itself a hero explores the map.</summary>
    public int Explore { get => explore; set => Set(ref explore, value); }

    /// <summary>The slowest a hero walks, in percent, however much it is slowed.</summary>
    public int MinSpeed { get => minSpeed; set => Set(ref minSpeed, value); }

    /// <summary>How far from the hero its ward can be put down.</summary>
    public int WardReach { get => wardReach; set => Set(ref wardReach, value); }

    /// <summary>How far around itself a ward lifts the fog.</summary>
    public int WardSight { get => wardSight; set => Set(ref wardSight, value); }

    /// <summary>How long a ward stays.</summary>
    public int WardTicks { get => wardTicks; set => Set(ref wardTicks, value); }

    /// <summary>A computer player's hero gets its next order every so many ticks.</summary>
    public int ThinkTicks { get => thinkTicks; set => Set(ref thinkTicks, value); }

    /// <summary>How far a computer player's hero looks for something to attack.</summary>
    public int Sight { get => sight; set => Set(ref sight, value); }

    /// <summary>How long a hero stands still for its recall before it is home.</summary>
    public int RecallTicks { get => recallTicks; set => Set(ref recallTicks, value); }

    /// <summary>Every so many ticks a hero regains life, and what its items do again and again happens.</summary>
    public int HealTicks { get => healTicks; set => Set(ref healTicks, value); }

    /// <summary>The life every hero regains each time, wherever it is; items add to it (<see cref="HeroStats.Regeneration"/>).</summary>
    public int Regeneration { get => regeneration; set => Set(ref regeneration, value); }

    /// <summary>How near its team's spawn point a hero is at home.</summary>
    public int HomeReach { get => homeReach; set => Set(ref homeReach, value); }

    /// <summary>The percent of its full life a hero at home regains each time, on top of its regeneration.</summary>
    public int HomeHealing { get => homeHealing; set => Set(ref homeHealing, value); }

    /// <summary>How near a dying enemy unit has to be for a hero to learn from it.</summary>
    public int ExperienceReach { get => experienceReach; set => Set(ref experienceReach, value); }

    /// <summary>The experience of a wave's soldier.</summary>
    public int SoldierExperience { get => soldierExperience; set => Set(ref soldierExperience, value); }

    /// <summary>The experience of a hero.</summary>
    public int HeroExperience { get => heroExperience; set => Set(ref heroExperience, value); }

    /// <summary>The percent more it is when the hero itself struck the last blow.</summary>
    public int KillExperience { get => killExperience; set => Set(ref killExperience, value); }

    /// <summary>How long after a killed hero's return its killer's next kill of a hero still counts on as a double kill, a triple
    /// kill, …: long enough for the way from the spawn point to the lane's middle. Only the announcer asks.</summary>
    [Presentation]
    public int MultiKillTicks { get => multiKillTicks; set => Set(ref multiKillTicks, value); }

    /// <summary>A computer player's hero goes home with this percent of its life or less.</summary>
    public int RetreatPercent { get => retreatPercent; set => Set(ref retreatPercent, value); }

    /// <summary>… and leaves its base again with this percent of its life.</summary>
    public int LeavePercent { get => leavePercent; set => Set(ref leavePercent, value); }

    /// <summary>A computer player's hero starts a recall with no enemy within this distance.</summary>
    public int RecallClear { get => recallClear; set => Set(ref recallClear, value); }

    /// <summary>A computer player's hero steps back when the enemies around would kill it within so many ticks
    /// (<see cref="HeroSystem.SoonDead"/>).</summary>
    public int DangerTicks { get => dangerTicks; set => Set(ref dangerTicks, value); }

    /// <summary>A computer player's hero goes for the enemy's tower or headquarters, whoever stands in the way, when so many of its
    /// blows bring it down.</summary>
    public int FinishBlows { get => finishBlows; set => Set(ref finishBlows, value); }
}

/// <summary>
/// A hero's level (<c>&lt;LeagueLevel&gt;</c>) from the second on: what it takes to reach it and what a hero of that level has more
/// than one of the first. The values are the level's whole gain, not the step from the level before. The first level is the champ
/// as it is and needs no entry.
/// </summary>
public sealed class LeagueLevelDef : Def
{
    int level, experience, life, damage, armour, power, returnTicks;

    /// <summary>The level's number.</summary>
    public int Level { get => level; set => Set(ref level, value); }

    /// <summary>The experience, counted from the match's start, that reaches it.</summary>
    public int Experience { get => experience; set => Set(ref experience, value); }

    /// <summary>The champ's own life raised by this percent.</summary>
    public int Life { get => life; set => Set(ref life, value); }

    /// <summary>The champ's own damage raised by this percent.</summary>
    public int Damage { get => damage; set => Set(ref damage, value); }

    /// <summary>More armour.</summary>
    public int Armour { get => armour; set => Set(ref armour, value); }

    /// <summary>The ability's strength raised, in percent.</summary>
    public int Power { get => power; set => Set(ref power, value); }

    /// <summary>How much longer a dead hero of the level is away.</summary>
    public int ReturnTicks { get => returnTicks; set => Set(ref returnTicks, value); }
}

/// <summary>
/// What a computer player buys for its hero, in this order (<c>&lt;LeagueBuild&gt;</c>): items by their keys, whose goods it buys
/// first. A champ's build is the first that names it, else, for a champ nobody made one for, the first that names none and whose
/// minimums its own stats reach.
/// </summary>
public sealed class LeagueBuildDef : Def
{
    int minLife, minRange;
    string champ = "", items = "", filling = "";

    /// <summary>The key of the champ it is for; empty for any that reaches the minimums.</summary>
    public string Champ { get => champ; set => Set(ref champ, value); }

    /// <summary>The champ's own life has to be at least this.</summary>
    public int MinLife { get => minLife; set => Set(ref minLife, value); }

    /// <summary>The champ's own reach has to be at least this (2: a champ that shoots).</summary>
    public int MinRange { get => minRange; set => Set(ref minRange, value); }

    /// <summary>The items' keys in the order they are bought, separated by spaces.</summary>
    public string Items { get => items; set => Set(ref items, value); }

    /// <summary>The key of the good it fills the bag with once it wears them all; empty for none.</summary>
    public string Filling { get => filling; set => Set(ref filling, value); }

    /// <summary>
    /// <see cref="Items"/> one by one.
    /// </summary>
    public string[] ItemKeys() => Items.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>
/// An ability's numbers (<c>&lt;LeagueAbility&gt;</c>, its key is what a champ's <see cref="LeagueChampDef.Ability"/> names) and the
/// piece that runs it (<see cref="IHeroAbility"/>). Which numbers an ability reads is the piece's: two champs may share a piece
/// with different numbers.
/// </summary>
public sealed partial class LeagueAbilityDef : Def
{
    string piece = "";
    int range, radius, ticks, damage, armour, speed, root;

    /// <summary>The piece that runs it (<c>league.ability.rally</c>).</summary>
    [SlotOf(HeroNames.Abilities, What = "ability")]
    public string Piece { get => piece; set => Set(ref piece, value); }

    /// <summary>How far from the hero its cell may be; 0: it works around the hero, whatever the cell.</summary>
    public int Range { get => range; set => Set(ref range, value); }

    /// <summary>How far around its cell (or the hero) it reaches.</summary>
    public int Radius { get => radius; set => Set(ref radius, value); }

    /// <summary>How long it runs: an effect's length, a strike's delay.</summary>
    public int Ticks { get => ticks; set => Set(ref ticks, value); }

    /// <summary>Its damage.</summary>
    public int Damage { get => damage; set => Set(ref damage, value); }

    /// <summary>The armour it gives.</summary>
    public int Armour { get => armour; set => Set(ref armour, value); }

    /// <summary>The speed it gives, in percent of the present one's.</summary>
    public int Speed { get => speed; set => Set(ref speed, value); }

    /// <summary>For how many ticks it roots.</summary>
    public int Root { get => root; set => Set(ref root, value); }

    /// <summary>
    /// The same numbers with a wider area, for a hero whose items widen it (<see cref="HeroSystem.AbilityOf"/>): no entry of the
    /// registry.
    /// </summary>
    internal LeagueAbilityDef Widened(int cells)
    {
        var wide = (LeagueAbilityDef)MemberwiseClone();
        wide.radius += cells;
        return wide;
    }
}

/// <summary>
/// An item's special effect (<c>&lt;LeagueEffect&gt;</c>, its key is what a <see cref="LeagueItemDef.Effect"/> names): its numbers
/// and the piece that works it (<see cref="IItemEffect"/>).
/// </summary>
public sealed class LeagueEffectDef : Def
{
    string piece = "";
    int amount, ticks, radius;
    bool self;

    /// <summary>The piece that works it (<c>league.effect.slow</c>).</summary>
    [SlotOf(HeroNames.Effects, What = "effect")]
    public string Piece { get => piece; set => Set(ref piece, value); }

    /// <summary>How strong it is; in what, the piece says (percent, life, cells).</summary>
    public int Amount { get => amount; set => Set(ref amount, value); }

    /// <summary>How long it lasts, for one that lasts.</summary>
    public int Ticks { get => ticks; set => Set(ref ticks, value); }

    /// <summary>How far around the wearer it reaches, for one that reaches others.</summary>
    public int Radius { get => radius; set => Set(ref radius, value); }

    /// <summary>Whether one that reaches others works on the wearer too.</summary>
    public bool Self { get => self; set => Set(ref self, value); }
}

/// <summary>
/// The heroes' part of the mod's entry: their kinds of definitions and the check of what the definitions name.
/// </summary>
public sealed class LeagueHeroes : IMod, IDataStage, ILoadCheck
{
    public void OnLoad(ModContext ctx)
    {
        ctx.AddDataStage(this);
        ctx.AddLoadCheck(this);
    }

    public void Definitions(DataStageContext ctx)
    {
        ctx.Registry.DefineKind<LeagueHeroRulesDef>(HeroNames.RulesKind, ctx.ModId);
        ctx.Registry.DefineKind<LeagueAbilityDef>(HeroNames.AbilityKind, ctx.ModId);
        ctx.Registry.DefineKind<LeagueEffectDef>(HeroNames.EffectKind, ctx.ModId);
        ctx.Registry.DefineKind<LeagueLevelDef>(HeroNames.LevelKind, ctx.ModId);
        ctx.Registry.DefineKind<LeagueBuildDef>(HeroNames.BuildKind, ctx.ModId);
    }

    /// <summary>
    /// The names the definitions hold as text: a champ's ability, an item's goods and effect, a good's good, a build's items.
    /// </summary>
    public void Check(LoadCheckContext ctx)
    {
        void Need(RegistryEntry of, string kind, string key, bool optional = false)
        {
            if (optional && key.Length == 0 || ctx.Registry.TryGet(kind, key, out _)) return;
            ctx.Problems.Error(of.Owner, $"{of.Kind.Name} '{of.Key}': no {kind} '{key}'");
        }
        foreach (var e in ctx.Registry.Entries(LeagueNames.ChampKind))
        {
            Need(e, HeroNames.AbilityKind, e.As<LeagueChampDef>().Ability);
            Need(e, BaseKinds.Good, e.As<LeagueChampDef>().Look, optional: true);
        }
        foreach (var e in ctx.Registry.Entries(LeagueNames.GoodKind)) Need(e, BaseKinds.Good, e.As<LeagueGoodDef>().Good);
        foreach (var e in ctx.Registry.Entries(LeagueNames.ItemKind))
        {
            var item = e.As<LeagueItemDef>();
            Need(e, LeagueNames.GoodKind, item.First);
            Need(e, LeagueNames.GoodKind, item.Second);
            Need(e, HeroNames.EffectKind, item.Effect, optional: true);
        }
        foreach (var e in ctx.Registry.Entries(HeroNames.BuildKind))
        {
            Need(e, LeagueNames.ChampKind, e.As<LeagueBuildDef>().Champ, optional: true);
            foreach (string item in e.As<LeagueBuildDef>().ItemKeys()) Need(e, LeagueNames.ItemKind, item);
            Need(e, LeagueNames.GoodKind, e.As<LeagueBuildDef>().Filling, optional: true);
        }
    }
}
