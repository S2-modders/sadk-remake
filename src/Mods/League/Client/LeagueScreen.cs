using Core.Game.Rendering;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Selection;
using Godot;
using League.Client.Feel;
using League.Client.Figures;
using League.Client.Orders;
using League.Client.Panels;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Presentation.Ui;
using Sadk.Session;

namespace League.Client;

/// <summary>
/// The screen of a match on the lane, a match part of the mod: what it knows of the lane (<see cref="State"/> from the events,
/// <see cref="Lane"/> and <see cref="Sides"/> from standing questions), the hero's orders, the life bars and the panels. A loaded match
/// began without it: what the events told until then it has from <see cref="LaneStanding"/>, asked before the first tick. On a map
/// without a lane, which that says too, it stays away.
/// </summary>
public sealed class LeagueScreen : IDisposable
{
    // what this mode has no use for, by the elements of menuingame.xml: nobody builds and nothing is produced, so the selection's picture,
    // the info maps' buttons, the goods bar, the sacrifices and the quests go, and in a match without others to talk to the chat. The
    // minimap, the messages, the menu, the speed, the options and the end of the game stay
    static readonly string[] Unused =
        ["selectionPicBG", "selectionPicture", "selectionBorder", "btInfoMap1", "btInfoMap2", "btInfoMap3", "goodInfoPanel", "sacrificePanel", "btQuests", "questInfo", "btComponents"];

    readonly List<IDisposable> installed = new();
    readonly StandingQuery<LaneFacts> lane;
    readonly StandingQuery<HeroState?>[] sides = new StandingQuery<HeroState?>[LeagueNames.Teams];
    readonly LaneStanding standing;
    readonly Announcer announcer;
    readonly HeroFollow camera;
    ScreenNode? node;
    HeroPanel? heroPanel;
    PickPanel? pickPanel;
    ShopPanel? shopPanel;
    HeroTags? tags;
    LifeBars? bars;
    WornItems? worn;
    AbilityMarks? marks;
    Fx.LaneFx? fx;

    internal LeagueScreen(MatchContext match, LaneStanding standing)
    {
        Match = match;
        camera = new HeroFollow(match);
        this.standing = standing;
        Lane = standing.Lane;
        State.Take(standing);
        Sides = standing.Sides.ToArray();
        announcer = Announcer.For(match);
        announcer.Know(standing);
        installed.Add(match.Events.OnRecord("league.screen", Take, LeagueClient.Id));
        lane = match.Watch(new LaneQuery());
        installed.Add(lane);
        for (int p = 0; p < sides.Length; p++) installed.Add(sides[p] = match.Watch(new HeroQuery(p)));
        match.Renderer.AddChild(node = new ScreenNode(this));
    }

    public MatchContext Match { get; }

    /// <summary>
    /// The units on the lane.
    /// </summary>
    public ScreenState State { get; } = new();

    /// <summary>
    /// The lane's buildings and shops as the shown frame has them.
    /// </summary>
    public LaneFacts Lane { get; private set; }

    /// <summary>
    /// Both players' sides of the game, by team, as the shown frame has them.
    /// </summary>
    public HeroState?[] Sides { get; }

    /// <summary>
    /// The local player's side; null for a watcher.
    /// </summary>
    public HeroState? Own => Match.Local is >= 0 and < LeagueNames.Teams ? Sides[Match.Local] : null;

    /// <summary>
    /// The cells an ability of the team's hero reaches around now: its own area, as much wider as his items make it
    /// (<see cref="HeroSystem.AbilityOf"/>).
    /// </summary>
    internal int RadiusOf(LeagueAbilityDef ability, int team) => ability.Radius + (team is >= 0 and < LeagueNames.Teams && Sides[team] is { } s ? s.Stats.Width : 0);

    /// <summary>
    /// The hero's orders; null until the screen is open.
    /// </summary>
    public HeroOrders? Orders { get; private set; }

    /// <summary>
    /// The hits, the rings and the numbers; null until the screen is open.
    /// </summary>
    public LaneFeel? Feel { get; private set; }

    /// <summary>
    /// Whether the screen is open: the map has a lane.
    /// </summary>
    public bool Open => Orders is not null;

    /// <summary>
    /// The cell of the local player's living hero.
    /// </summary>
    public MapPos? OwnHeroCell => Own is { Hero.IsValid: true } o ? o.Cell : null;

    /// <summary>
    /// How far a team's hero's hat stands above his head.
    /// </summary>
    internal float HatOf(int team) => worn?.HatOf(team) ?? 0f;

    /// <summary>
    /// The shop opened or closed.
    /// </summary>
    public void ToggleShop() => shopPanel?.Toggle();

    /// <summary>
    /// A champ chosen for the local player.
    /// </summary>
    public void Pick(string champ) => Match.Submit(new PickChamp(champ));

    /// <summary>
    /// A ware bought for the local player.
    /// </summary>
    public void Buy(string ware) => Match.Submit(new Buy(ware));

    void Take(TickRecord record)
    {
        // open before the first events are heard: what the standing does not say, they do
        if (!Open && Lane.HasLane) Start();
        foreach (var e in record.Events.Span)
        {
            Feel?.Hear(e);
            State.Apply(e);
            if (e is EntityRemoved gone) bars?.Forget(gone.Id);
            announcer.Hear(e, record.Tick);
            if (e is AbilityUsed used) marks?.Show(used);
            else if (e is LoadoutChanged l && l.Player is >= 0 and < LeagueNames.Teams) worn?.Wear(l.Player, State.Champs[l.Player], l.Worn);
            if (e is CommandResolved { Result.Accepted: false } refused && refused.Sender == Match.Local && refused.Command.StartsWith("league.", StringComparison.Ordinal))
            {
                heroPanel?.Refuse(refused.Result.Reason ?? "");
                if (refused.Result.Reason == "too-far") Feel?.TooFar();
            }
        }
        announcer.Pass(record.Tick);
        fx?.Take(record);
    }

    /// <summary>
    /// Once a frame, after its records.
    /// </summary>
    [HotPath]
    internal void Update()
    {
        if (Match.Host.TryAnswer(lane, out var facts)) Lane = facts;
        if (!Open)
        {
            if (!Lane.HasLane) return;
            Start();
        }
        for (int p = 0; p < sides.Length; p++)
            if (Match.Host.TryAnswer(sides[p], out var state)) Sides[p] = state;
        int tick = Match.Clock.Tick;
        camera.Step(Own?.Hero ?? EntityId.None, OwnHeroCell);
        worn?.Place(State);
        marks?.Step((float)Match.Renderer.Clock.GameDelta);
        Feel?.Update((float)Match.Renderer.Clock.GameDelta, Match.Renderer.Clock.RealDelta);
        bars?.Draw(tick, (float)Match.Renderer.Clock.GameDelta);
        tags?.Place();
        heroPanel?.Show(Own, tick);
        pickPanel?.Show(Own, tick);
        shopPanel?.Show(Own);
    }

    void Start()
    {
        var c = Match;
        node!.AddChild(Orders = new HeroOrders(this, camera));
        installed.Add(Feel = new LaneFeel(this, node));
        installed.Add(fx = new Fx.LaneFx(this, standing));
        node.AddChild(bars = new LifeBars(this));
        node.AddChild(worn = new WornItems(c));
        node.AddChild(marks = new AbilityMarks(this));
        for (int p = 0; p < LeagueNames.Teams; p++) worn.Wear(p, State.Champs[p], State.Worn[p]);
        bars.Know(standing);
        marks.Know(standing);
        Feel.Know(standing);
        // the view is on the hero from its first appearance on, in a loaded match at once
        camera.Centre();
        if (c.Services.Get<IMatchHud>() is not { } hud) return;
        installed.Add(hud.Hide(c.Setup.Network ? Unused : [.. Unused, "chat"]));
        // the first source that answers gives the tip: this one answers that there is none ("Wachturm" over whatever a hero is sent to)
        installed.Add(c.Registries.Register<HoverTipSource>(HoverTips.Registry, "league.hover", static (in HoverTipQuery _) => HoverTip.None, LeagueClient.Id, 0));
        hud.AddOverWorld(tags = new HeroTags(this));
        if (c.Local is not (>= 0 and < LeagueNames.Teams) || LeagueLayout.Of(c, hud) is not { } layout) return;
        heroPanel = new HeroPanel(this, layout);
        shopPanel = new ShopPanel(this, layout);
        pickPanel = new PickPanel(this, layout);
    }

    public void Dispose()
    {
        for (int i = installed.Count - 1; i >= 0; i--) installed[i].Dispose();
        installed.Clear();
        Orders?.Release();
        if (node is not null && GodotObject.IsInstanceValid(node)) node.QueueFree();
        node = null;
    }
}

/// <summary>
/// The screen's node under the renderer: its frame, and the parent of what it draws in the world.
/// </summary>
sealed partial class ScreenNode : Node3D
{
    readonly LeagueScreen screen = null!;

    public ScreenNode() { }

    public ScreenNode(LeagueScreen screen)
    {
        this.screen = screen;
        Name = "League";
        ProcessMode = ProcessModeEnum.Always;
        // after the camera moved and the figures were placed (the nodes without a priority of their own): the bars, names and rings
        // stand on this frame's picture
        ProcessPriority = 1;
    }

    public override void _Process(double delta) => screen.Update();
}
