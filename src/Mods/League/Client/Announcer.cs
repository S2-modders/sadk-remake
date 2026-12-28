using Core.Game.Rendering;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Audio;

namespace League.Client;

/// <summary>
/// The announcer: the one place that turns the match's events into voice lines. Each line is the name of a sound record
/// (<c>league.announcer.firstBlood</c>, …; <c>patches/league.xml</c>, the files in <c>assets/game/sound/league/announcer/</c>).
/// At most one line is said for an event, the most special one that fits, so two lines never talk over each other.
/// </summary>
public sealed class Announcer
{
    const string Prefix = "league.announcer.";

    /// <summary>
    /// The lines.
    /// </summary>
    public const string Welcome = Prefix + "welcome", ThirtySeconds = Prefix + "thirtySeconds", SoldiersSpawned = Prefix + "soldiersSpawned",
        FirstBlood = Prefix + "firstBlood", YouSlew = Prefix + "youSlew", EnemySlain = Prefix + "enemySlain", AllySlain = Prefix + "allySlain",
        YouSlain = Prefix + "youSlain", YourTowerDestroyed = Prefix + "yourTowerDestroyed", TowerDestroyed = Prefix + "towerDestroyed",
        Victory = Prefix + "victory", Defeat = Prefix + "defeat", DoubleKill = Prefix + "doubleKill", TripleKill = Prefix + "tripleKill",
        QuadraKill = Prefix + "quadraKill", PentaKill = Prefix + "pentaKill", KillingSpree = Prefix + "killingSpree",
        EnemyKillingSpree = Prefix + "enemyKillingSpree", YouShutDown = Prefix + "youShutDown", ShutDownEnemy = Prefix + "shutDownEnemy",
        PracticeMore = Prefix + "practiceMore";

    /// <summary>
    /// No voice line: the sound of the local player's hero coming back after its death, the settlers' cheer (the base game's
    /// sound record of that key).
    /// </summary>
    public const string Returned = "sound_jippi";

    /// <summary>
    /// The ticks before the first wave at which <see cref="ThirtySeconds"/> is said (a tick is a tenth of a second).
    /// </summary>
    public const int ThirtySecondsTicks = 300;

    /// <summary>
    /// How long after the return of the hero it killed a hero's next kill of a hero counts on as a double, triple, quadra and penta
    /// kill (<see cref="LeagueHeroRulesDef.MultiKillTicks"/>): one against one the next victim is always the same hero, which has to
    /// come back first.
    /// </summary>
    public int MultiKillTicks { get; init; } = new LeagueHeroRulesDef().MultiKillTicks;

    /// <summary>
    /// The kills of heroes without a death of its own that make a hero's killing spree; a hero on one is shut down by its death.
    /// </summary>
    public const int SpreeKills = 3;

    /// <summary>
    /// The local player's deaths in a row, without a kill of a hero between them, from which on <see cref="PracticeMore"/> is said.
    /// </summary>
    public const int DeathsInARow = 3;

    static readonly string[] MultiKills = [DoubleKill, TripleKill, QuadraKill, PentaKill];

    readonly int local, firstWaveTick;
    readonly Action<string> say;
    readonly EntityId[] hero = new EntityId[LeagueNames.Teams];
    readonly int[] spree = new int[LeagueNames.Teams], multi = new int[LeagueNames.Teams];
    // by the killing team: the tick of its hero's last kill of a hero and the last tick at which another one counts on
    readonly int[] lastKill = new int[LeagueNames.Teams], countsUntil = new int[LeagueNames.Teams];
    bool blood, welcomed, counted, spawned, fallen;
    int deaths;

    /// <param name="local">the local player</param>
    /// <param name="firstWaveTick">the tick the first wave leaves at</param>
    /// <param name="say">plays a line by its name</param>
    public Announcer(int local, int firstWaveTick, Action<string> say)
    {
        this.local = local;
        this.firstWaveTick = firstWaveTick;
        this.say = say;
    }

    /// <summary>
    /// The announcer of a match: a line plays as an interface sound when the set has the sound record of its name.
    /// </summary>
    public static Announcer For(MatchContext c)
    {
        // the match's audio; the run's when the match offers none
        var audio = c.Services.Get<AudioService>() ?? AudioService.Current;
        int first = c.Registry is { } r && r.TryGet(LaneNames.LaneKind, LaneNames.Lane, out var e) && e.Definition is LeagueLaneDef lane ? lane.FirstWave * 10 : 0;
        int multiKill = (c.Registry is { } rules && rules.TryGet<LeagueHeroRulesDef>(HeroNames.Rules, out var numbers) ? numbers : new LeagueHeroRulesDef()).MultiKillTicks;
        return new Announcer(c.Local, first, line =>
        {
            // by its key or its name; a record's id is a hash, of either sign: -1 alone means none
            if (audio?.IdOfSound(line) is { } id and not -1) audio.PlayUi(id);
        }) { MultiKillTicks = multiKill };
    }

    /// <summary>
    /// What a match had before its screen came (a loaded one): the heroes, whose blood has flown already and whose spree goes on.
    /// </summary>
    public void Know(LaneStanding standing)
    {
        for (int p = 0; p < standing.Sides.Length && p < hero.Length; p++)
        {
            if (standing.Sides[p] is not { } side) continue;
            hero[p] = side.Hero;
            spree[p] = side.Spree;
            blood |= side.Deaths > 0;
            if (p != local) continue;
            fallen = side.ReturnsAtTick >= 0;
        }
        spawned |= standing.Tick >= firstWaveTick;
    }

    bool IsTeam(int player) => player is >= 0 and < LeagueNames.Teams;

    /// <summary>
    /// The time passing, once per tick record after its events: the lines that no event of the match starts.
    /// </summary>
    public void Pass(int tick)
    {
        // a match entered late (a loaded save) is neither welcomed nor counted down
        if (!welcomed)
        {
            welcomed = true;
            if (tick < 20) { say(Welcome); return; }
            counted = true;
        }
        if (!counted && !spawned && tick >= firstWaveTick - ThirtySecondsTicks && tick >= 50)
        {
            counted = true;
            if (tick <= firstWaveTick - ThirtySecondsTicks + 20) say(ThirtySeconds);
        }
    }

    /// <summary>
    /// One event of the match with its tick.
    /// </summary>
    public void Hear(SimEvent e, int tick)
    {
        switch (e)
        {
            case HeroSpawned s when IsTeam(s.Player):
                hero[s.Player] = s.Hero;
                if (s.Player == local && fallen)
                {
                    fallen = false;
                    say(Returned);
                }
                break;
            // both teams' waves leave in the same tick: the first wave is called once
            case WaveLeft { Number: 1 } when !spawned:
                spawned = true;
                say(SoldiersSpawned);
                break;
            case LaneUnitDied { Hero: true } d when IsTeam(d.Player):
                HeroDied(d, tick);
                break;
            // it comes after the death it follows, in the same tick
            case HeroReturns r when IsTeam(r.Player):
                for (int killer = 0; killer < multi.Length; killer++)
                    if (killer != r.Player && multi[killer] > 0 && lastKill[killer] == tick) countsUntil[killer] = r.AtTick + MultiKillTicks;
                break;
            case TowerFell t:
                say(t.Team == local ? YourTowerDestroyed : TowerDestroyed);
                break;
            case LeagueDecided d:
                say(d.Winner == local ? Victory : Defeat);
                break;
        }
    }

    // a hero's death: the counts, then the one line for it, the most special first
    void HeroDied(LaneUnitDied d, int tick)
    {
        int victim = d.Player, killer = d.ByPlayer;
        // a kill is a hero's when the hero itself struck the last blow; a wave's soldier's or a tower's is its team's
        bool byHero = IsTeam(killer) && killer != victim && d.By.IsValid && d.By == hero[killer];
        bool shutDown = spree[victim] >= SpreeKills;
        spree[victim] = 0;
        multi[victim] = 0;
        if (victim == local)
        {
            deaths++;
            fallen = true;
        }
        if (byHero)
        {
            spree[killer]++;
            multi[killer] = multi[killer] > 0 && tick <= countsUntil[killer] ? multi[killer] + 1 : 1;
            lastKill[killer] = tick;
            countsUntil[killer] = tick + MultiKillTicks;
            if (killer == local) deaths = 0;
        }
        bool first = !blood;
        blood = true;
        if (first) say(FirstBlood);
        else if (shutDown && victim == local) say(YouShutDown);
        else if (shutDown && byHero && killer == local) say(ShutDownEnemy);
        else if (byHero && multi[killer] >= 2) say(MultiKills[Math.Min(multi[killer], MultiKills.Length + 1) - 2]);
        else if (byHero && spree[killer] == SpreeKills) say(killer == local ? KillingSpree : EnemyKillingSpree);
        else if (victim == local) say(deaths >= DeathsInARow ? PracticeMore : YouSlain);
        // a team is one player in this version: a second hero of the local player's team would be the ally
        else if (SameTeam(victim, local)) say(AllySlain);
        else say(byHero && killer == local ? YouSlew : EnemySlain);
    }

    static bool SameTeam(int a, int b) => a == b;
}
