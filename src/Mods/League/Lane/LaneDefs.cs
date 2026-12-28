using Sadk.Engine.Data;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;

namespace League;

/// <summary>
/// The names of the lane war's own definitions (<c>defs/lane.xml</c>).
/// </summary>
public static class LaneNames
{
    /// <summary>
    /// The kinds: a soldier of a wave (<c>&lt;LeagueSoldier&gt;</c>) and the lane's numbers (<c>&lt;LeagueLane&gt;</c>).
    /// </summary>
    public const string SoldierKind = "leagueSoldier", LaneKind = "leagueLane";

    /// <summary>
    /// The key of the one <see cref="LeagueLaneDef"/>.
    /// </summary>
    public const string Lane = "league.lane";

    /// <summary>
    /// The projectile end of a tower's shot (<see cref="TowerShot"/>).
    /// </summary>
    public const string TowerShot = "league.towerShot";

    /// <summary>
    /// The projectile end of a lane unit's shot (<see cref="League.UnitShot"/>).
    /// </summary>
    public const string UnitShot = "league.unitShot";
}

/// <summary>
/// A soldier of a wave (<c>&lt;LeagueSoldier&gt;</c>): its stats (<see cref="StatDef.Speed"/> in percent of a settler's), how it
/// fights and how many of it a wave has.
/// </summary>
public sealed class LeagueSoldierDef : StatDef
{
    int order, perWave = 1, sight = 8, attackTicks = 12, hitTicks, soldierKind, level;

    /// <summary>Its place among the soldiers of a wave (the lowest first; equal ones by their keys).</summary>
    public int Order { get => order; set => Set(ref order, value); }

    /// <summary>How many of it a wave has.</summary>
    public int PerWave { get => perWave; set => Set(ref perWave, value); }

    /// <summary>How far it sees an enemy, in cells.</summary>
    public int Sight { get => sight; set => Set(ref sight, value); }

    /// <summary>The ticks of one blow or shot: it lands at their end, then the next one begins.</summary>
    public int AttackTicks { get => attackTicks; set => Set(ref attackTicks, value); }

    /// <summary>
    /// The ticks from the start of a blow or shot until it lands or leaves the bow. The same for both tribes: by their own soldiers'
    /// clips the Egyptians would strike a tick before the Scots and shoot five, and win more matches. The screen plays each clip at the
    /// speed that brings its hit to that tick. 0: the first hit time of the soldier it is drawn as.
    /// </summary>
    public int HitTicks { get => hitTicks; set => Set(ref hitTicks, value); }

    /// <summary>The kind of its tribe's soldier it is drawn as (the military table's: 0 sword, 1 bow).</summary>
    public int SoldierKind { get => soldierKind; set => Set(ref soldierKind, value); }

    /// <summary>The level of the soldier it is drawn as, from 0; a tribe without it gives its highest below.</summary>
    public int Level { get => level; set => Set(ref level, value); }

    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        if (Life < 1) ctx.Error($"Life is {Life}: a soldier needs 1 or more");
        if (Range < 1) ctx.Error($"Range is {Range}: 1 is at close quarters");
        if (Sight < Range) ctx.Error($"Sight is {Sight}: a soldier sees at least as far as its Range {Range}");
        if (AttackTicks < 1) ctx.Error($"AttackTicks is {AttackTicks}: it must be 1 or more");
        if (HitTicks < 0 || HitTicks > AttackTicks) ctx.Error($"HitTicks is {HitTicks}: it must be 0 to AttackTicks, {AttackTicks}");
        if (PerWave < 0) ctx.Error($"PerWave is {PerWave}: it must be 0 or more");
    }
}

/// <summary>
/// The lane's numbers (<c>&lt;LeagueLane&gt;</c>, one entry): the waves' times and the towers and headquarters.
/// </summary>
public sealed class LeagueLaneDef : Def
{
    int firstWave = 10, waveEvery = 30, towerLife = 1500, towerDamage = 40, towerRange = 8, towerAttackTicks = 15, towerLeastDamage = 100, headquartersLife = 2500, waveGrowth, growingWaves, blowSpread, timeLimit,
        crumbleAfter, crumble, crumbleLeast, heroSoldiers, towerSoldiers, abilityShare = 100;

    /// <summary>When the first wave leaves, in seconds of game time after the match's start.</summary>
    public int FirstWave { get => firstWave; set => Set(ref firstWave, value); }

    /// <summary>The seconds of game time between two waves.</summary>
    public int WaveEvery { get => waveEvery; set => Set(ref waveEvery, value); }

    /// <summary>
    /// How much stronger each wave's soldiers are than the first wave's, in percent of their life and damage per wave: the
    /// lane's clock. Late waves outlast a tower's shots, so a match that stands still ends all the same.
    /// </summary>
    public int WaveGrowth { get => waveGrowth; set => Set(ref waveGrowth, value); }

    /// <summary>
    /// The number of the last wave that is stronger than the one before it; every later one is as strong as this one. The heroes'
    /// levels end too: waves that grew on for ever would leave a hero nothing to decide late in a match. 0: they grow without end.
    /// </summary>
    public int GrowingWaves { get => growingWaves; set => Set(ref growingWaves, value); }

    /// <summary>
    /// How many more soldiers at close quarters (the first kind of a wave) a team's next wave has for each time the enemy's hero
    /// has died since the last one: a slain hero is a push, not only coin.
    /// </summary>
    public int HeroSoldiers { get => heroSoldiers; set => Set(ref heroSoldiers, value); }

    /// <summary>
    /// How many more soldiers at close quarters every wave of a team has once the enemy's tower fell: who won the lane can end the
    /// match.
    /// </summary>
    public int TowerSoldiers { get => towerSoldiers; set => Set(ref towerSoldiers, value); }

    /// <summary>
    /// How far a wave soldier's blow or shot varies around its damage, in percent to either side, drawn by the world's dice.
    /// Without it two equal waves cancel each other out to the last soldier, wave after wave, and a match between equals
    /// stands still for ever; with it a skirmish has a winner, whose soldiers go on to the tower.
    /// </summary>
    public int BlowSpread { get => blowSpread; set => Set(ref blowSpread, value); }

    /// <summary>
    /// The seconds of game time after which a match that nobody has won is decided by a verdict; 0 for no limit. The lane
    /// between equals is a stable balance (who gains ground comes nearer to the enemy's reinforcements and loses it again),
    /// so a match can stand still for ever. The verdict: the team whose tower and headquarters have more life left wins;
    /// with equal life the team whose living units have more life; with that equal too, the world's dice.
    /// </summary>
    public int TimeLimit { get => timeLimit; set => Set(ref timeLimit, value); }

    /// <summary>A tower's life.</summary>
    public int TowerLife { get => towerLife; set => Set(ref towerLife, value); }

    /// <summary>The damage of a tower's shot, before the target's armour.</summary>
    public int TowerDamage { get => towerDamage; set => Set(ref towerDamage, value); }

    /// <summary>
    /// How strong the shots of a tower without life left would be, in percent of <see cref="TowerDamage"/>: a tower shoots the weaker
    /// the less of it stands (<see cref="LaneSystem.TowerDamageOf"/>), so each blow at it makes the next push easier. 100: always the
    /// same.
    /// </summary>
    public int TowerLeastDamage { get => towerLeastDamage; set => Set(ref towerLeastDamage, value); }

    /// <summary>A tower's range in cells from its anchor.</summary>
    public int TowerRange { get => towerRange; set => Set(ref towerRange, value); }

    /// <summary>The ticks between two shots of a tower.</summary>
    public int TowerAttackTicks { get => towerAttackTicks; set => Set(ref towerAttackTicks, value); }

    /// <summary>
    /// The seconds of game time after which the buildings crumble: with every wave that leaves from then on a team's tower, or its
    /// headquarters once the tower fell, loses <see cref="Crumble"/> percent of its full life by itself, down to
    /// <see cref="CrumbleLeast"/> percent, so its last stones are always the enemy's work. Between equals the lane swings to and fro,
    /// and a building at its full life outlasts every swing; late in a match one good push brings it down. 0: they never crumble.
    /// </summary>
    public int CrumbleAfter { get => crumbleAfter; set => Set(ref crumbleAfter, value); }

    /// <inheritdoc cref="CrumbleAfter"/>
    public int Crumble { get => crumble; set => Set(ref crumble, value); }

    /// <inheritdoc cref="CrumbleAfter"/>
    public int CrumbleLeast { get => crumbleLeast; set => Set(ref crumbleLeast, value); }

    /// <summary>
    /// The most one use of an ability takes off a tower or headquarters, in percent of the building's FULL life: however
    /// strong a hero's ability has grown with its levels and items, a building never falls to one cast from full life.
    /// </summary>
    public int AbilityShare { get => abilityShare; set => Set(ref abilityShare, value); }

    /// <summary>A headquarters' life.</summary>
    public int HeadquartersLife { get => headquartersLife; set => Set(ref headquartersLife, value); }

    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        if (FirstWave < 0) ctx.Error($"FirstWave is {FirstWave}: it must be 0 or more");
        if (BlowSpread is < 0 or > 100) ctx.Error($"BlowSpread is {BlowSpread}: it must be 0 to 100");
        if (TimeLimit < 0) ctx.Error($"TimeLimit is {TimeLimit}: it must be 0 or more");
        if (WaveGrowth < 0) ctx.Error($"WaveGrowth is {WaveGrowth}: it must be 0 or more");
        if (GrowingWaves < 0) ctx.Error($"GrowingWaves is {GrowingWaves}: it must be 0 or more");
        if (TowerLeastDamage is < 0 or > 100) ctx.Error($"TowerLeastDamage is {TowerLeastDamage}: it must be 0 to 100");
        if (HeroSoldiers < 0 || TowerSoldiers < 0) ctx.Error("HeroSoldiers and TowerSoldiers must be 0 or more");
        if (CrumbleAfter < 0) ctx.Error($"CrumbleAfter is {CrumbleAfter}: it must be 0 or more");
        if (AbilityShare is < 1 or > 100) ctx.Error($"AbilityShare is {AbilityShare}: it must be 1 to 100");
        if (Crumble is < 0 or > 100 || CrumbleLeast is < 0 or > 100) ctx.Error($"Crumble is {Crumble} and CrumbleLeast {CrumbleLeast}: they must be 0 to 100");
        if (WaveEvery < 1) ctx.Error($"WaveEvery is {WaveEvery}: it must be 1 or more");
        if (TowerLife < 1 || HeadquartersLife < 1) ctx.Error("TowerLife and HeadquartersLife must be 1 or more");
        if (TowerAttackTicks < 1) ctx.Error($"TowerAttackTicks is {TowerAttackTicks}: it must be 1 or more");
    }
}

/// <summary>
/// The lane war's entry point: its two kinds of definitions.
/// </summary>
public sealed class LaneMod : IMod, IDataStage
{
    public void OnLoad(ModContext ctx) => ctx.AddDataStage(this);

    public void Definitions(DataStageContext ctx)
    {
        ctx.Registry.DefineKind<LeagueSoldierDef>(LaneNames.SoldierKind, ctx.ModId);
        ctx.Registry.DefineKind<LeagueLaneDef>(LaneNames.LaneKind, ctx.ModId);
    }
}
