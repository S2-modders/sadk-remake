// The map "League of Settlers": nobody builds, each side sees its own half of the lane and the meadow, and both are told the
// rules. Everything else, the end of the match too, is the mod's (league).
public sealed class LeagueMap : MapScript
{
    protected override void OnStarted()
    {
        var types = World.Registry!.Entries(BaseKinds.Building);
        foreach (int player in Players)
        {
            foreach (var type in types) ForbidBuilding(player, type.Key);
            if (player < 2) Uncover(player);
        }
        TellAll("LEAGUE_RULES_GOAL", Place("lane3"));
        TellAll("LEAGUE_RULES_WAVES", Place("lane3"));
        TellAll("LEAGUE_RULES_TIME", Place("lane3"));
        for (int team = 0; team < 2; team++)
        {
            Tell(team, "LEAGUE_RULES_SHOP", Place("shop" + team));
            Tell(team, "LEAGUE_RULES_RING", Place("tower" + team));
        }
    }

    // The team's half of the lane with what lies around it, and the meadow in the middle; the enemy's half stays in the fog, where
    // a hero or a ward uncovers it.
    void Uncover(int team)
    {
        var lane = Places("lane");
        int middle = lane.Count / 2;
        Explore(team, Place("base" + team), 24);
        Explore(team, Place("tower" + team), 24);
        for (int i = 0; i < middle; i++) Explore(team, lane[team == 0 ? i : lane.Count - 1 - i], 20);
        Explore(team, lane[middle], 14);
    }
}
