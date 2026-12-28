using Core.Game.ReadModel.Queries;
using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The build mode's pointer on the world (<see cref="BuildController"/>): the cursor's cell, picked every frame as
/// <c>nGame::Cursor::Update</c> S 0078a2b0 picks it, the game cursor's highlighted icon on that cell
/// (<see cref="CursorCellMarker"/>, <c>Cursor::UpdateCellMarker</c> S 007885e0), what the ray through a screen point hits
/// (<see cref="WorldPicks"/>: the map objects in the original's list order, the ships) and the world hover tooltip's probe
/// (<c>UpdateHoverTooltipIfCellVisible</c> S 005efd60).
/// </summary>
public sealed class WorldPointer : IWorldPointer
{
    readonly Node owner;
    readonly MapRenderer renderer;
    readonly IMatchHost host;
    // the world's mod set, whose placement classes' looks (PlotLooks) give the cursor's icon
    readonly NamedImplementations? named;
    readonly WatchedAnswer<StreetCursor, StreetCursorAnswer> streetCursor = new();
    readonly WatchedAnswer<HoverQuestion, HoverAnswer> hover = new();
    readonly CurrentMatch match;
    readonly int local;
    readonly Func<MapPos, uint> flags;
    readonly MapObjectPickList picks = new();
    MapPos hovered = MapPos.None;
    (MapPos, int) loggedHover = (MapPos.None, -2);
    string loggedStreet = "";

    /// <param name="owner">the node whose viewport the mouse is read in (the build mode)</param>
    /// <param name="renderer">the match's map renderer (the camera, the picks, the drawn map)</param>
    /// <param name="host">the tick driver whose world's views are read</param>
    /// <param name="match">the game's current match (pause, cinematic screen)</param>
    /// <param name="local">the local player</param>
    /// <param name="flags">the local player's construction flags of a cell</param>
    public WorldPointer(Node owner, MapRenderer renderer, IMatchHost host, CurrentMatch match, int local, Func<MapPos, uint> flags)
    {
        this.owner = owner;
        this.renderer = renderer;
        this.host = host;
        named = host.Named;
        this.match = match;
        this.local = local;
        this.flags = flags;
        CursorMarker = new CursorCellMarker(renderer.Context.Texture(ConstructionIcons.CursorAtlas));
        StreetMarkers = new StreetCursorMarkers(renderer.Context.Texture(StreetCursorRules.Atlas));
    }

    /// <summary>
    /// The map-object layer's objects the picks walk (buildings and route buoys, in the original's list order).
    /// </summary>
    public MapObjectPickList Picks => picks;

    /// <summary>
    /// The ships' feed (their points on the ground for the ship pick); null picks no ships.
    /// </summary>
    public Characters.ShipFeed? Ships { get; set; }

    /// <summary>
    /// The cursor's cell marker (the highlighted construction icon under the mouse).
    /// </summary>
    public CursorCellMarker CursorMarker { get; }

    /// <summary>
    /// The cursor's pictures in street placement (the slope markers and the street marker on its cell).
    /// </summary>
    public StreetCursorMarkers StreetMarkers { get; }

    /// <summary>
    /// The cursor's cell (picked every frame, <see cref="Pick"/>), or <see cref="MapPos.None"/>.
    /// </summary>
    public MapPos Hovered => hovered;

    /// <summary>
    /// A cell taken for the cursor's (unattended runs, <c>core.game.hover</c>): the street preview and the cursor's cell
    /// marker follow it; none follows the mouse.
    /// </summary>
    public MapPos HoverOverride { get; set; } = MapPos.None;

    /// <summary>
    /// The cell under a screen point, or null off the map.
    /// </summary>
    public MapPos? CellUnder(Vector2 screen) =>
        renderer.Pick(screen) is { } p && renderer.CellAt(p.X, p.Z) is { } c ? new MapPos(c.X, c.Y) : null;

    /// <summary>
    /// The cell the cursor stands for now: <see cref="HoverOverride"/>, else the cell under the mouse, else
    /// <see cref="MapPos.None"/>.
    /// </summary>
    public MapPos CursorCell() => !HoverOverride.IsNone ? HoverOverride
        : renderer.Map is not null && CellUnder(owner.GetViewport().GetMousePosition()) is { } h ? h : MapPos.None;

    /// <summary>
    /// The frame's pick of the cursor's cell (<c>nGame::Cursor::Update</c> S 0078a2b0); the cell, also as <see cref="Hovered"/>.
    /// </summary>
    public MapPos Pick() => hovered = CursorCell();

    /// <summary>
    /// What the ray through a screen point hits (<see cref="WorldPicks"/>): the building and the route buoy of the map-object
    /// pick, and the ship.
    /// </summary>
    public WorldHits HitsAt(Vector2 screen)
    {
        var camera = renderer.Camera;
        return Hits(camera.ProjectRayOrigin(screen), camera.ProjectRayNormal(screen));
    }

    /// <summary>
    /// The building the ray through a screen point hits (<c>PickVisibleEntityAtMouse</c> S 00787cc0, <see cref="WorldPicks.Building"/>),
    /// or none.
    /// </summary>
    public EntityId BuildingAt(Vector2 screen)
    {
        var camera = renderer.Camera;
        var origin = camera.ProjectRayOrigin(screen);
        var dir = camera.ProjectRayNormal(screen);
        var hit = WorldPicks.MapObject(picks, renderer, origin, dir);
        return WorldPicks.Building(hit, picks, host.World.Map);
    }

    WorldHits Hits(Vector3 origin, Vector3 dir)
    {
        // every frame (the hover tooltip's probe): the pick without delegates, each selectable kind asked for its own
        var ray = new SelectableRay
        {
            View = view ??= new SelectableView(renderer.Services, c => renderer.Map?.Geometry.CellCenter(c) ?? Vector3.Zero),
            Origin = origin, Direction = dir,
            MapObject = WorldPicks.MapObject(picks, renderer, origin, dir), List = picks, Map = host.World.Map, Ships = Ships,
        };
        EntityId building = EntityId.None, ship = EntityId.None, route = EntityId.None;
        others.Clear();
        foreach (var (name, kind) in SelectableKinds.Now.InOrder)
        {
            var id = kind.Ray(in ray);
            if (!id.IsValid) continue;
            if (name == SelectableKinds.Building) building = id;
            else if (name == SelectableKinds.Ship) ship = id;
            else if (name == SelectableKinds.ShipRoute) route = id;
            else others.Add(SelectionTarget.Of(name, id));
        }
        // the same objects as the frame before are the same value: the hover's question stands
        if (!otherHits.Same(others)) otherHits = new SelectableHits(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(others));
        return new WorldHits(building, ship, route) { Others = otherHits };
    }

    // what the kinds' ray tests read, and the hits of the kinds beyond the base game's
    SelectableView? view;
    readonly List<SelectionTarget> others = new();
    SelectableHits otherHits;

    /// <summary>
    /// Where a cell's point lies on the screen, or null when it is not in front of the camera.
    /// </summary>
    public Vector2? ScreenOf(MapPos c)
    {
        if (renderer.Map is not { } map || owner.GetViewport().GetCamera3D() is not { } camera) return null;
        var p = map.Geometry.CellCenter(c);
        p.Y = map.Geometry.HeightAt(p.X, p.Z);
        return camera.IsPositionBehind(p) ? null : camera.UnprojectPosition(p);
    }

    /// <summary>
    /// The world hover tooltip's probe (<see cref="WorldTooltip"/>): <c>UpdateHoverTooltipIfCellVisible</c> S 005efd60: no
    /// cinematic, the cursor cell in the map and explored by the local player (as the map's exploration source shows it,
    /// <see cref="FogOfWar.IExplorationSource"/>); then the settler and the building the mouse ray
    /// hits and the cell's flag, building and sign (<see cref="HoverTipRules"/>).
    /// </summary>
    public HoverTip? Probe()
    {
        var w = host.World;
        // nMenu::Game::Update S 005efea0 returns before the tooltip while the game is paused: the tip stays as it was
        // [TODO] S 005efd60 / S 005efea0: the cursor's visibility, the local player's active flag, the system state 3, a focus
        // dialog updated this frame and menu screen slot 1 are not tested
        if (match.Paused || match.CinematicOpen || hovered.IsNone || w.Map is not { } map || !map.InMap(hovered) || !Explored(hovered))
        {
            hover.Dispose();
            return null;
        }
        var camera = renderer.Camera;
        var mouse = owner.GetViewport().GetMousePosition();
        var origin = camera.ProjectRayOrigin(mouse);
        var dir = camera.ProjectRayNormal(mouse);
        var settler = renderer.Services.Get<Characters.ICharacterPlaces>() is { } characters ? HoverPicks.Character(characters, origin, dir) : EntityId.None;
        var hits = Hits(origin, dir);
        // a standing question of what the mouse is over, made anew only when that changes
        var q = hover.Question;
        if (q is null || q.Local != local || q.Cell != hovered || q.Settler != settler || q.Hits != hits) q = new HoverQuestion(local, hovered, settler, hits);
        return hover.TryAnswer(host, w, q, out var answer) ? answer.Pick(buildingDrawn ??= BuildingDrawn) : null;
    }

    // whether the building layer draws a building, as the hover answer's pick asks it: one delegate for every frame (a lambda
    // over a local would make its closure where Probe begins)
    Func<EntityId, bool>? buildingDrawn;

    // the local player's exploration as the map's exploration source shows it (every cell without one)
    bool Explored(MapPos cell) => renderer.Services.Get<FogOfWar.IExplorationSource>()?.IsExplored(cell.X, cell.Y) ?? true;

    bool BuildingDrawn(EntityId id) => renderer.Services.Get<Buildings.IBuildingPlaces>()?.Node(id.Value) is not null;

    /// <summary>
    /// The cursor's pictures after the frame's pick (<c>Cursor::Update</c> S 0078a2b0): in street placement the slope markers
    /// and the street marker on the cell (<see cref="StreetCursorMarkers"/>, S 00788f90 and S 007885e0 in placement mode); in
    /// normal mode <c>Cursor::UpdateCellMarker</c> S 007885e0, the hovered cell's highlighted icon, unless its flags are 0 or a
    /// building is under the mouse (<c>PickVisibleEntityAtMouse</c> S 00787cc0, <see cref="BuildingAt"/>; not tested for a cell
    /// taken for the cursor's, <see cref="HoverOverride"/>, which has no mouse).
    /// </summary>
    /// <param name="street">the street placement while one exists; its <see cref="StreetBuildMode.Placing"/> is the cursor's
    /// placement mode</param>
    public void UpdateCursorMarker(StreetBuildMode? street)
    {
        int icon = -1;
        var ground = Vector3.Zero;
        var camera = owner.GetViewport().GetCamera3D();
        bool placing = street is { Placing: true };
        var w = host.World;
        StreetCursorAnswer? answer = null;
        if (street is { Placing: true } s && !hovered.IsNone && w.Map is { } m && m.InMap(hovered))
        {
            // a standing question of the street's terms and the cursor (sim-boundary.md §4.4), made anew only when they change
            var q = streetCursor.Question;
            if (q is null || !q.Matches(s.Player, s.Anchor, hovered, s.PlacementKind, s.CursorPath))
                q = new StreetCursor(s.Player, s.Anchor, hovered, s.PlacementKind, s.CursorPath.ToArray());
            answer = streetCursor.Answer(host, w, q);
        }
        else streetCursor.Dispose();
        StreetMarkers.Show(camera, renderer.Map?.Geometry, w.Map, placing ? street : null, hovered, answer);
        if (!hovered.IsNone && !placing && renderer.Map is { } map)
        {
            uint f = flags(hovered);
            icon = f == 0 || HoverOverride.IsNone && BuildingAt(owner.GetViewport().GetMousePosition()).IsValid ? -1 : ConstructionIcons.IconIndex(f, PlotLooks.For(named));
            ground = map.Geometry.CellCenter(hovered);
            ground.Y = map.Geometry.HeightAt(ground.X, ground.Z);
        }
        CursorMarker.Show(camera, ground, icon);
        // unattended runs say what the cursor shows on the cell they hover
        if (HoverOverride.IsNone) return;
        if ((hovered, CursorMarker.Icon) != loggedHover)
        {
            loggedHover = (hovered, CursorMarker.Icon);
            GD.Print($"core.game.build: cursor on ({hovered.X}, {hovered.Y}), flags 0x{flags(hovered):x2}: icon {CursorMarker.Icon} at {CursorMarker.Position} size {CursorMarker.Size}");
        }
        string streetText = string.Join(", ", StreetMarkers.Markers.Select(m => $"({m.Cell.X}, {m.Cell.Y}) {m.Region.Position.X},{m.Region.Position.Y}"));
        if (streetText != loggedStreet)
        {
            loggedStreet = streetText;
            if (streetText.Length > 0) GD.Print($"core.game.build: street cursor on ({hovered.X}, {hovered.Y}): {streetText}");
        }
    }

    // ── what a mod asks (IWorldPointer) ─────────────────────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public MapPos? CellAt(Vector2 screen) => renderer.Map is null ? null : CellUnder(screen);

    /// <inheritdoc/>
    public Vector3? GroundAt(Vector2 screen) => renderer.Map is null ? null : renderer.Pick(screen);

    /// <inheritdoc/>
    public WorldHit HitAt(Vector2 screen)
    {
        if (renderer.Map is null) return WorldHit.None;
        var ground = renderer.Pick(screen);
        var hits = HitsAt(screen);
        var camera = renderer.Camera;
        var settler = renderer.Services.Get<Characters.ICharacterPlaces>() is { } characters
            ? HoverPicks.Nearest(characters, camera.ProjectRayOrigin(screen), camera.ProjectRayNormal(screen)) : EntityId.None;
        return new WorldHit(ground is { } p && renderer.CellAt(p.X, p.Z) is { } c ? new MapPos(c.X, c.Y) : null, settler, hits.Building, hits.Ship)
        {
            Ground = ground,
        };
    }

    /// <inheritdoc/>
    public EntityId SettlerNear(Vector2 screen, float pixels, Func<EntityId, bool>? which = null)
    {
        if (renderer.Map is null || renderer.Services.Get<Characters.ICharacterPlaces>() is not { } characters) return EntityId.None;
        var camera = renderer.Camera;
        var best = EntityId.None;
        float nearest = pixels * pixels;
        foreach (var r in characters.Records)
        {
            if (!r.Drawn || r.Visual?.Class?.Pick != Characters.CharacterPick.Sphere) continue;
            var id = new EntityId(r.Id);
            if (which is not null && !which(id)) continue;
            // about its middle: half way up the figure
            var middle = characters.TryHead(r.Id, out var head) ? (r.Transform.Origin + head) / 2 : r.Transform.Origin;
            if (camera.IsPositionBehind(middle)) continue;
            float d = camera.UnprojectPosition(middle).DistanceSquaredTo(screen);
            if (d < nearest) (best, nearest) = (id, d);
        }
        return best;
    }
}

/// <summary>
/// What is drawn at a point of the screen (offered in <see cref="MatchContext.Services"/> by the part <see cref="BaseMatchParts.Build"/>):
/// the pointer as the base game's selection has it, and the picks of a mod that gives orders of its own by a click. The points are
/// screen positions as an input event carries them (<c>InputEventMouse.Position</c>). It answers from the frame that is drawn; the
/// simulation checks a command that comes of it again.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.5")]
public interface IWorldPointer
{
    /// <summary>
    /// The cell under the mouse pointer in this frame, <see cref="MapPos.None"/> off the map.
    /// </summary>
    MapPos Hovered { get; }

    /// <summary>
    /// The cell a point of the screen lies over, or null off the map.
    /// </summary>
    MapPos? CellAt(Vector2 screen);

    /// <summary>
    /// The point of the ground there, in the world, or null off the map.
    /// </summary>
    Vector3? GroundAt(Vector2 screen);

    /// <summary>
    /// What is drawn there: the cell and the ground, the settler, the building and the ship in front.
    /// </summary>
    WorldHit HitAt(Vector2 screen);

    /// <summary>
    /// The drawn settler nearest to a point, no farther than so many pixels, among those <paramref name="which"/> takes (null: all). For
    /// an order at a figure in a crowd, where the pointer needs not lie on it exactly; none when there is none.
    /// </summary>
    EntityId SettlerNear(Vector2 screen, float pixels, Func<EntityId, bool>? which = null);
}

/// <summary>
/// What is drawn at a point of the screen (<see cref="IWorldPointer.HitAt"/>).
/// </summary>
/// <param name="Cell">the cell, null off the map</param>
/// <param name="Settler">the settler nearest to the eye whose figure the point lies on, or none</param>
/// <param name="Building">the building, by its model, its flag or its site, or none</param>
/// <param name="Ship">the ship, or none</param>
[Sadk.Engine.ModApi(Since = "0.5")]
public readonly record struct WorldHit(MapPos? Cell, EntityId Settler, EntityId Building, EntityId Ship)
{
    /// <summary>
    /// The point of the ground, null off the map.
    /// </summary>
    public Vector3? Ground { get; init; }

    /// <summary>
    /// Nothing there.
    /// </summary>
    public static WorldHit None => new(null, EntityId.None, EntityId.None, EntityId.None);
}
