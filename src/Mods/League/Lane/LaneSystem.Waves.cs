using Core.Game;
using Core.Game.Military;
using Core.Game.Settlers;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace League;

public sealed partial class LaneSystem
{
    IReadOnlyList<RegistryEntry>? soldierKinds;

    /// <summary>
    /// The soldiers of a wave in the order they stand in it (<see cref="LeagueSoldierDef.Order"/>, then their keys).
    /// </summary>
    public IReadOnlyList<RegistryEntry> SoldierKinds => soldierKinds ??= World.Registry!.Entries(LaneNames.SoldierKind)
        .OrderBy(e => ((LeagueSoldierDef)e.Definition).Order).ThenBy(e => e.Key, StringComparer.Ordinal).ToList();

    void SendWaves()
    {
        if (NextWaveTick < 0) NextWaveTick = World.Tick + Ticks(Numbers.FirstWave);
        if (World.Tick < NextWaveTick) return;
        NextWaveTick += Ticks(Numbers.WaveEvery);
        Wave++;
        // the teams take turns in being first, as the settlers' tick runs in the order they were made
        for (int i = 0; i < LeagueNames.Teams; i++) SendWave((Wave + i) % LeagueNames.Teams);
        CrumbleBuildings();
    }

    /// <summary>
    /// How strong the soldiers that leave now are, in percent of the first wave's: each wave is stronger by the same share
    /// (<see cref="LeagueLaneDef.WaveGrowth"/>) until the last one that grows (<see cref="LeagueLaneDef.GrowingWaves"/>).
    /// </summary>
    public int WaveGrown => 100 + Numbers.WaveGrowth * Math.Max(0, (Numbers.GrowingWaves > 0 ? Math.Min(Wave, Numbers.GrowingWaves) : Wave) - 1);

    /// <summary>
    /// The enemy's hero died: more soldiers join the team's next wave (<see cref="LeagueLaneDef.HeroSoldiers"/>).
    /// </summary>
    public void HeroSlain(int team) => Sides[team].Joining += Numbers.HeroSoldiers;

    /// <summary>
    /// A team's wave appears at its spawn point and walks off; nothing for a team without the point. More than its kinds' soldiers
    /// come for a slain hero and for the enemy's fallen tower, all of the first kind.
    /// </summary>
    public void SendWave(int team)
    {
        if (Point(LeagueNames.SpawnPoint, team) is not { } spawn) return;
        int place = 0, more = Sides[team].Joining + (Sides[EnemyOf(team)].TowerFell ? Numbers.TowerSoldiers : 0);
        Sides[team].Joining = 0;
        foreach (var kind in SoldierKinds)
        {
            int soldiers = ((LeagueSoldierDef)kind.Definition).PerWave + more;
            more = 0;
            for (int i = 0; i < soldiers; i++)
                if (SpawnSoldier(team, kind, PlaceAt(spawn, place), place) is not null) place++;
        }
        World.Emit(new WaveLeft(team, Wave, place));
    }

    /// <summary>
    /// A soldier of a wave for a team on a cell: its kind's stats at the team's strength, drawn as its tribe's soldier or in another
    /// <paramref name="look"/> (a settler good).
    /// </summary>
    public WaveSoldier? SpawnSoldier(int team, RegistryEntry kind, MapPos cell, int place = 0, RegistryEntry? look = null)
    {
        var good = World.Registry!.Get(Sadk.Engine.Content.BaseKinds.Good, LeagueNames.MinionGood);
        if (World.SpawnSettler(good, team, cell, leaveBuilding: false) is not WaveSoldier s) return null;
        var def = (LeagueSoldierDef)kind.Definition;
        // the team's handicap, and the growth of the waves with their number (the first wave is wave 1)
        int strength = Sides[team].WaveStrength * WaveGrown / 100;
        s.Definition = kind;
        s.MaxLife = s.Life = Math.Max(1, def.Life * strength / 100);
        s.Damage = def.Damage * strength / 100;
        s.Armour = def.Armour;
        s.Range = def.Range;
        s.Sight = def.Sight;
        s.AttackTicks = def.AttackTicks;
        s.SpeedPercent = def.Speed;
        s.Wave = Wave;
        s.Place = place;
        if ((look ?? LookOf(team, def)) is { } worn) World.System<SettlerSystem>().SetLook(s, worn);
        return s;
    }

    // the soldier of the team's tribe of the definition's kind, at its level or the highest below it
    RegistryEntry? LookOf(int team, LeagueSoldierDef def)
    {
        if (World.System<PlayerTable>()[team].Tribe is not { } tribe) return null;
        var table = World.System<MilitarySystem>().Config;
        for (int level = def.Level; level >= 0; level--)
            if (SoldierTable.GetSoldier(table, tribe, def.SoldierKind, level)?.Entry is { } soldier) return soldier;
        return null;
    }
}
