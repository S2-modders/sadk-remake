using Core.Game;
using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace StageMod;

/// <summary>
/// The simulation half: an actor for each of the mod's goods beside every player's first storehouse, walking to and fro on the fine grid
/// (<see cref="SteeredSettler"/>), and the command that sends one somewhere.
/// </summary>
public sealed class Entry : IMod
{
    public void OnLoad(ModContext ctx) { }
}

/// <summary>
/// The class of every actor.
/// </summary>
[SlotImplementation("stagemod.actor")]
public sealed class ActorClass : ISettlerClass
{
    public Settler Create(in SettlerInit init) => new Actor(init);

    public bool LeavesBuilding => false;
}

/// <summary>
/// Walks between its two places until it is sent elsewhere; there it plays its work clip once.
/// </summary>
public sealed class Actor(SettlerInit init) : SteeredSettler(init)
{
    static readonly ModState Walking = new("stagemod.walking"), Striking = new("stagemod.striking");

    [Saved] public MapPos HomeCell = MapPos.None, There = MapPos.None, Goal = MapPos.None;
    [Saved] public bool Sent, Out;
    [Saved] public int Rest;

    protected override void UpdateState(int state)
    {
        if (IsActing) return;
        if (state == Striking) State = SettlerStates.Ready;
        if (Rest > System.World.Tick) return;
        var goal = Sent ? Goal : Out ? There : HomeCell;
        if (goal.IsNone) return;
        if (Cell != goal || IsWalking)
        {
            if (!SteerTo(goal, Walking)) Rest = System.World.Tick + 20;
            return;
        }
        // sent somewhere it stays there
        if (Sent)
        {
            Halt(SettlerStates.Ready);
            return;
        }
        Out = !Out;
        Act(ActionKinds.Work, 15, Striking);
    }

    /// <summary>
    /// Sends it to a cell, where it stays; <see cref="MapPos.None"/>: between its two places again.
    /// </summary>
    public void Send(MapPos cell) => (Goal, Sent) = (cell, !cell.IsNone);
}

/// <summary>
/// Sends an actor of the sender's to a cell, or with (-1, -1) back to walking to and fro.
/// </summary>
[GameCommand("stagemod.send")]
public sealed record SendActor(long Actor, int X, int Y) : IGameCommand
{
    public CommandResult Validate(CommandContext c) =>
        c.World.Settler(new EntityId(Actor)) is Actor a && a.Owner == c.Sender && (new MapPos(X, Y).IsNone || c.World.System<MapSystem>().IsWalkable(new MapPos(X, Y)))
            ? CommandResult.Ok : CommandResult.Refused("blocked");

    public void Execute(CommandContext c) => ((Actor)c.World.Settler(new EntityId(Actor))!).Send(new MapPos(X, Y));
}

/// <summary>
/// Puts the actors on the stage in the match's first tick.
/// </summary>
[SimSystem("stagemod.stage", After = "core.game.settlers")]
public sealed class Stage : SimSystem
{
    [Saved] bool set;

    public override void Update()
    {
        if (set) return;
        set = true;
        var map = World.System<MapSystem>();
        foreach (var house in World.System<VillageSystem>().DepotBuildings.GroupBy(b => b.Owner).Select(g => g.First()).ToList())
        {
            var open = HexGrid.Spiral(house.Cell, 14).Where(c => HexGrid.Distance(c, house.Cell) >= 5 && map.IsWalkable(c)
                && HexGrid.Neighbours(c).All(map.IsWalkable)).ToList();
            int place = 0;
            foreach (string good in new[] { "miner", "queen", "deer", "guard" })
            {
                if (place + 12 >= open.Count) break;
                var actor = (Actor)World.SpawnSettler(World.Registry!.Get(BaseKinds.Good, "stagemod." + good), house.Owner, open[place], leaveBuilding: false)!;
                (actor.HomeCell, actor.There) = (open[place], open[place + 12]);
                place += 7;
                if (good != "guard") continue;
                var soldier = World.Registry!.Entries(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Soldier });
                World.System<SettlerSystem>().SetLook(actor, soldier);
            }
        }
    }
}
