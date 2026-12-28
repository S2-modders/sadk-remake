using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Godot;
using League.Client.Figures;
using League.Client.Orders;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Presentation.Settings;

namespace League.Client;

/// <summary>
/// The client part's entry point: the orders' keys, the heroes' figures and the screen of a match on the lane
/// (<see cref="LeagueScreen"/>).
/// </summary>
public sealed class LeagueClient : IClientMod
{
    /// <summary>
    /// The mod's id: the owner of what a match registers.
    /// </summary>
    public const string Id = "league";

    LeagueScreen? screen;

    public void OnLoad(ModContext ctx)
    {
        foreach (var (action, key) in HeroOrders.Keys)
            if (InputActions.Declare(action, new InputEvent[] { new InputEventKey { PhysicalKeycode = key } })) ctx.Own(new Removal(action));
        ctx.Register(MatchParts.Registry, "league.screen", Install);
        ctx.Register(Core.Game.Rendering.Minimap.MinimapContributors.Registry, "league.minimap", () => new LaneMinimap(), 650);
        ctx.Wrap(Core.Game.Rendering.Minimap.MinimapContributors.Registry, Core.Game.Rendering.Minimap.MinimapContributors.Territory,
            below => () => new LaneTerritory(below()));
    }

    public void OnUnload(ModContext ctx) { }

    IDisposable Install(MatchContext c)
    {
        // answered on the spot: the match is still being set up, and no tick runs before it is
        var standing = LaneStanding.None;
        c.Ask(new LaneStandingQuery(), answer => standing = answer);
        var motion = c.Events.OnRecord("league.motion", Motion(c, standing).Apply, Id, after: BaseFeeds.Settlers);
        // the right button is the hero's in this match, not the camera's
        var camera = c.Registries.Wrap(Core.Game.Rendering.Camera.CameraModes.Registry, Core.Game.Rendering.Camera.CameraModes.Standard,
            below => (Core.Game.Rendering.Camera.CameraModeKind)new NoLookCamera(below), Id);
        var opened = screen = new LeagueScreen(c, standing);
        return new Installed(() =>
        {
            opened.Dispose();
            camera.Dispose();
            motion.Dispose();
            if (screen == opened) screen = null;
        });
    }

    // the units' own motion after the feed's, with the units a loaded match already has
    static LaneMotion Motion(MatchContext c, LaneStanding standing)
    {
        var services = c.Renderer.Services;
        var motion = new LaneMotion(services.Get<ICharacterPlaces>, services.Get<ICharacterStage>, c.Geometry, new BlowTimes(c.Registry, SettlerLooks.Of(c.Render)).Of)
        {
            BuildingAt = id => services.Get<Core.Game.Rendering.Buildings.IBuildingPlaces>()?.WorldBounds(id.Value)?.GetCenter(),
        };
        motion.Know(standing.Units);
        return motion;
    }

    // ── the screen by intents: a layout's button, a script of an unattended run ───────────────────────────────────────

    [Handler("league.screen.pick")]
    void Pick(ChampParams p) => screen?.Pick(p.Champ);

    [Handler("league.screen.buy")]
    void Buy(WareParams p) => screen?.Buy(p.Ware);

    [Handler("league.screen.shop")]
    void Shop() => screen?.ToggleShop();

    [Handler("league.screen.centre")]
    void Centre() => screen?.Orders?.Do(HeroOrders.Centre);

    [Handler("league.screen.follow")]
    void Follow() => screen?.Orders?.Do(HeroOrders.Follow);

    [Handler("league.screen.move")]
    void Move(CellParams p) => screen?.Match.Submit(new MoveHero(p.X, p.Y));

    sealed class Installed(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    sealed class Removal(string action) : IDisposable
    {
        public void Dispose() => InputActions.Remove(action);
    }
}

/// <summary>
/// The champ of <c>league.screen.pick</c>.
/// </summary>
public sealed record ChampParams(string Champ);

/// <summary>
/// The good or item of <c>league.screen.buy</c>.
/// </summary>
public sealed record WareParams(string Ware);

/// <summary>
/// The cell of <c>league.screen.move</c>.
/// </summary>
public sealed record CellParams(int X, int Y);
