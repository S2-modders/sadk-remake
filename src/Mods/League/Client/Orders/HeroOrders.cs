using Core.Game.Rendering;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Hud;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Settings;

namespace League.Client.Orders;

/// <summary>
/// The hero's orders from the mouse and the keys, submitted as the mod's commands. A left click is an attack-move: the hero goes
/// to the cell and fights what it meets on the way, or attacks the enemy under the pointer. A right click sends the hero to the
/// cell without a fight, or at the enemy under the pointer; while the right button is held the hero keeps following the pointer.
/// The right button does not turn the camera in this mode (<see cref="NoLookCamera"/>). The keys (rebindable, on the keys tab) use
/// the ability and put down the ward at the pointer, open the shop, bring the camera back to the hero and keep it there
/// (<see cref="HeroFollow"/>).
/// <para>
/// What the pointer is over comes from what is drawn (<see cref="IWorldPointer"/>): the ground, an enemy as the living unit nearest to
/// the pointer on the screen, a building by its model. The simulation checks every order again.
/// </para>
/// </summary>
public sealed partial class HeroOrders : Node
{
    public const string Ability = "league.key.ability", Shop = "league.key.shop", Ward = "league.key.ward", Centre = "league.key.centre",
        Recall = "league.key.recall", Follow = "league.key.follow", Pause = "league.key.pause";

    /// <summary>
    /// The keys with their defaults. The base game has three of them: for its info map and its build menu, which this mode has no use
    /// for, and P for the pause, which is on the Pause key here. On the lane they are the mod's.
    /// </summary>
    public static IReadOnlyList<(string Action, Key Key)> Keys => [(Ability, Key.Q), (Shop, Key.P), (Ward, Key.F), (Centre, Key.Space), (Recall, Key.B),
        (Follow, Key.Y), (Pause, Key.Pause)];

    /// <summary>
    /// How near to a unit the pointer counts as over it, in pixels.
    /// </summary>
    public const float UnitReach = 34f;

    /// <summary>
    /// The seconds between two move orders while the right button is held.
    /// </summary>
    public const double FollowEvery = 0.2;

    readonly LeagueScreen screen = null!;
    readonly MatchContext c = null!;
    readonly ClickMarker marker = null!;
    readonly HeroFollow camera = null!;
    readonly IMatchHud? hud;
    readonly IWorldPointer? world;
    // the buttons and keys this mode has
    readonly List<IDisposable> taken = new();
    // where the pointer was last seen
    Vector2 pointer;
    // the right button is held since an order of it: the hero follows the pointer, to the cell it was last sent to
    bool following;
    double sinceFollow;
    MapPos? followed;
    // the left button is held since an order of it
    bool attacking;

    public HeroOrders() { }

    internal HeroOrders(LeagueScreen screen, HeroFollow camera)
    {
        this.screen = screen;
        this.camera = camera;
        c = screen.Match;
        Name = "LeagueOrders";
        ProcessMode = ProcessModeEnum.Always;
        AddChild(marker = new ClickMarker(c));
        (hud, world) = (c.Services.Get<IMatchHud>(), c.Services.Get<IWorldPointer>());
        if (c.Services.Get<IMatchControls>() is not { } controls) return;
        taken.Add(controls.WithoutBuilding());
        taken.Add(controls.OnMouse(Button));
        foreach (string action in Actions) taken.Add(controls.OnKey(action, () => Do(action)));
    }

    /// <summary>
    /// The buttons and keys are the base game's again.
    /// </summary>
    public void Release()
    {
        foreach (var t in taken) t.Dispose();
        taken.Clear();
    }

    /// <summary>
    /// What the player aims while he holds a button or key down.
    /// </summary>
    public enum Aims { Nothing, Attack, Ability }

    /// <summary>
    /// What he aims now: the left button held, the attack; the ability's key held, the ability. The order itself was given with the
    /// press; its reach is shown meanwhile.
    /// </summary>
    public Aims Aiming => !CanOrder ? Aims.Nothing : Input.IsActionPressed(InputActions.Name(Ability)) ? Aims.Ability : attacking ? Aims.Attack : Aims.Nothing;

    static readonly string[] Actions = [Ability, Shop, Ward, Centre, Recall, Follow, Pause];

    /// <summary>
    /// What a key does, also for the panel's buttons.
    /// </summary>
    public void Do(string action)
    {
        switch (action)
        {
            case Ability when world?.CellAt(pointer) is { } cell:
                c.Submit(new UseAbility(cell.X, cell.Y, EnemyUnder(pointer).Value is > 0 and var target ? target : 0));
                break;
            case Ward when world?.CellAt(pointer) is { } cell:
                c.Submit(new PlaceWard(cell.X, cell.Y));
                break;
            case Shop:
                screen.ToggleShop();
                break;
            case Recall:
                c.Submit(new RecallHero());
                break;
            // a dead hero is nowhere to jump to, and the view would jump by itself when it is back
            case Centre when screen.OwnHeroCell is not null:
                camera.Centre();
                break;
            case Follow:
                camera.Toggle();
                break;
            case Pause:
                c.Intents.Emit(CurrentMatch.PauseAction);
                break;
        }
    }

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventMouse mouse) return;
        if (Input.MouseMode != Input.MouseModeEnum.Captured) pointer = mouse.Position;
        // a button let go anywhere, over the interface too
        if (e is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left }) attacking = false;
        if (e is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Right }) following = false;
    }

    // a window that loses the focus is not told of the release
    public override void _Notification(int what)
    {
        if (what == NotificationWMWindowFocusOut) attacking = following = false;
    }

    // the right button held: the hero is sent after the pointer, a new order only for a new cell
    public override void _Process(double delta)
    {
        if (!following) return;
        if (!CanOrder)
        {
            following = false;
            return;
        }
        sinceFollow += delta;
        if (sinceFollow < FollowEvery) return;
        sinceFollow = 0;
        if (world?.CellAt(pointer) is { } cell && cell != followed) SendAfter(cell);
    }

    // one move order after the pointer: at most every FollowEvery seconds, and only for a new cell
    void SendAfter(MapPos cell)
    {
        followed = cell;
        c.Submit(new MoveHero(cell.X, cell.Y));
        marker.Show(Ground(cell), ClickMarker.Kind.Move);
    }

    bool CanOrder => hud is { Shown: true } && !c.Clock.Hang.IsHanging;

    // a button over the world: the left one is the mode's alone, or the base game would select what is there; the right one still closes the
    // base game's box
    bool Button(InputEventMouseButton b)
    {
        if (!b.Pressed) return false;
        attacking = b.ButtonIndex == MouseButton.Left;
        if (b.ButtonIndex == MouseButton.Left) Order(b.Position, fighting: true);
        else if (b.ButtonIndex == MouseButton.Right)
        {
            Order(b.Position, fighting: false);
            following = true;
            sinceFollow = 0;
            followed = world?.CellAt(b.Position);
        }
        return attacking;
    }

    /// <summary>
    /// The order of a click at a point of the screen: at the enemy there, else to the cell, <paramref name="fighting"/> what
    /// comes into sight on the way (the left button's attack-move) or not (the right button's).
    /// </summary>
    public void Order(Vector2 at, bool fighting = false)
    {
        if (EnemyUnder(at) is { IsValid: true } enemy)
        {
            c.Submit(new AttackWithHero(enemy.Value));
            if (c.Renderer.Services.Get<ICharacterPlaces>() is { } places && screen.Feel?.PlaceOf(enemy, places) is var (place, radius))
                marker.Show(place, ClickMarker.Kind.Attack, radius);
        }
        else if (world?.CellAt(at) is { } cell)
        {
            if (fighting) c.Submit(new AttackMoveHero(cell.X, cell.Y));
            else c.Submit(new MoveHero(cell.X, cell.Y));
            marker.Show(Ground(cell), fighting ? ClickMarker.Kind.AttackMove : ClickMarker.Kind.Move);
        }
    }

    Vector3 Ground(MapPos cell)
    {
        var p = c.Geometry.CellCenter(cell);
        p.Y = c.Geometry.HeightAt(p.X, p.Z);
        return p;
    }

    /// <summary>
    /// The enemy's unit, else his tower or headquarters, at a point of the screen; none when there is neither.
    /// </summary>
    public EntityId EnemyUnder(Vector2 at)
    {
        if (world is null) return EntityId.None;
        var unit = world.SettlerNear(at, UnitReach, id => screen.State.Unit(id) is { } u && u.Team != c.Local);
        if (unit.IsValid || c.Renderer.Services.Get<IBuildingPlaces>() is not { } buildings) return unit;
        var building = world.HitAt(at).Building;
        return building.IsValid && screen.Lane.Buildings.Any(b => b.Id == building && b.Team != c.Local) && Seen.Bounds(buildings, building) is not null ? building : EntityId.None;
    }
}
