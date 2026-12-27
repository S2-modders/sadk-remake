using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.InfoMaps;

/// <summary>
/// What a new overlay is made from: the entity it belongs to and what its kind knows of it without asking the world.
/// </summary>
[ModApi(Since = "0.4.1")]
public readonly record struct OverlayStart
{
    public OverlayStart() { }

    /// <summary>
    /// The entity.
    /// </summary>
    public EntityId Id { get; init; } = EntityId.None;

    /// <summary>
    /// The cell the overlay stands over, <see cref="MapPos.None"/> when the kind places it itself (<see cref="InfoOverlayKind.Place"/>).
    /// </summary>
    public MapPos Cell { get; init; } = MapPos.None;

    /// <summary>
    /// The entity's type, when the kind reads it.
    /// </summary>
    public RegistryEntry? Type { get; init; }
}

/// <summary>
/// One info overlay on the main thread: its view and where it stands. The panel shows it while its anchor is on the screen and
/// its category's layer is on, and fades it in and out.
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class InfoOverlay
{
    internal InfoOverlay(EntityId id) => Id = id;

    /// <summary>
    /// The entity it belongs to.
    /// </summary>
    public EntityId Id { get; }

    /// <summary>
    /// What <see cref="InfoOverlayKind.Make"/> made.
    /// </summary>
    public Control View { get; internal set; } = null!;

    /// <summary>
    /// The layer it shows on: <see cref="InfoOverlayKinds.Productivity"/>, <see cref="InfoOverlayKinds.Military"/> or, without a
    /// switch, <see cref="InfoOverlayKinds.Always"/> (the default).
    /// </summary>
    public int Category { get; set; } = InfoOverlayKinds.Always;

    /// <summary>
    /// The point of the world it stands at, its view's centre there.
    /// </summary>
    public Vector3 Anchor { get; set; }

    /// <summary>
    /// How far it is lifted from the anchor on the screen, a share of the screen's height.
    /// </summary>
    public float Lift { get; set; }

    /// <summary>
    /// It has a place: true from the start for an overlay made with a cell, else the kind's to set.
    /// </summary>
    public bool Placed { get; set; }

    // the opacity, and the running fade's target (1 in, 0 out), null when idle (the overlay's owned animations)
    internal float Alpha;
    internal float? Fade;
}

/// <summary>
/// What a kind's overlays are made with on the main thread (<see cref="InfoOverlayKind.Open"/>).
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class OverlayScene
{
    internal OverlayScene() { }

    /// <summary>
    /// Builds elements of the original's templates (<c>templates.xml</c>), as the base game's overlays are.
    /// </summary>
    public UiBuilder Ui { get; internal init; } = null!;

    /// <summary>
    /// The document <c>templates.xml</c>, null when it is missing.
    /// </summary>
    public System.Xml.Linq.XDocument? Templates { get; internal init; }

    /// <summary>
    /// The local player.
    /// </summary>
    public int Local { get; internal init; }

    /// <summary>
    /// A cell's vertex on the terrain (<c>SetWorldCell</c> S 0063da50 → <c>TerrainGrid::CellToWorldPos</c> S 00687790).
    /// </summary>
    public Vector3 PointOf(MapPos cell)
    {
        var p = Geometry.CellCenter(cell);
        p.Y = Geometry.HeightAt(p.X, p.Z);
        return p;
    }

    /// <summary>
    /// The top of a settler's, an animal's or a ship's figure in this frame, null while it is not drawn.
    /// </summary>
    public Vector3? TopOf(EntityId id) => CharacterTop?.Invoke(id);

    // what the base game's kinds need besides
    internal MapGeometry Geometry { get; init; } = null!;
    internal Func<EntityId, Vector3?>? CharacterTop { get; init; }
    internal IconConfig Icons { get; init; } = null!;
    internal IReadOnlyList<Color> PlayerColours { get; init; } = InfoMapRules.ImagePlayerColours;
    // the looks of the world's placement classes (the lift by a type's classes), the base game's without a world
    internal Func<PlotLookSet> Looks { get; init; } = static () => PlotLooks.OfHost(null);
}

/// <summary>
/// The overlays of one kind as its events change them (<see cref="InfoOverlayKind.Apply"/>).
/// </summary>
[ModApi(Since = "0.4.1")]
public interface IInfoOverlays
{
    /// <summary>
    /// Makes an entity's overlay; nothing when it has one of this kind.
    /// </summary>
    void Add(in OverlayStart start);

    /// <summary>
    /// Takes an entity's overlay of this kind away; nothing when it has none.
    /// </summary>
    void Remove(EntityId id);
}

/// <summary>
/// A kind's part of the overlays' question (<see cref="InfoOverlayKind.Answer"/>), on the thread that holds the world.
/// </summary>
[ModApi(Since = "0.4.1")]
public readonly record struct OverlayAsk
{
    /// <summary>
    /// The live world (valid while the question is answered).
    /// </summary>
    public required IWorldView World { get; init; }

    /// <summary>
    /// The local player.
    /// </summary>
    public int Local { get; init; }

    /// <summary>
    /// The entities whose overlays of the kind show now.
    /// </summary>
    public required IReadOnlyList<EntityId> Ids { get; init; }

    /// <summary>
    /// Where the answer goes: a mod's kind fills <see cref="OverlayContent.Of{T}"/> by its name. Plain values, no reference into
    /// the world.
    /// </summary>
    public required OverlayContent Content { get; init; }
}

/// <summary>
/// A kind of info overlay over the world (<c>nMenu::OverlayPanel</c>), a factory of <see cref="InfoOverlayKinds.Registry"/>: one
/// object per match. The base game's three are the original's, a building's, a soldier's in a fight and a fight's; a mod adds its
/// own by name.
/// <para>
/// On the main thread the panel tells the kind the world's events (<see cref="Apply"/>), lets it make a view per entity
/// (<see cref="Make"/>), asks every frame where the overlay stands (<see cref="Place"/>) and hands an overlay that shows its
/// content (<see cref="Fill"/>). On the thread that holds the world the kind says which entities have an overlay when the match
/// starts (<see cref="Seed"/>) and answers its part of the panel's one question for the overlays that show (<see cref="Answer"/>).
/// What the two sides keep in fields is not shared: they meet in the content alone.
/// </para>
/// <code><![CDATA[
/// public sealed class Stock : InfoOverlayKind
/// {
///     public override void Apply(SimEvent e, IInfoOverlays overlays)
///     {
///         if (e is BuildingAdded { Type.Definition: BuildingDef { Depot: true } } b) overlays.Add(new OverlayStart { Id = b.Id, Cell = b.Cell });
///     }
///     public override Control Make(InfoOverlay overlay, in OverlayStart start) => new Label();
///     public override void Answer(in OverlayAsk ask)
///     {
///         var stock = ask.Content.Of<int>("mymod.stock");
///         foreach (var id in ask.Ids)
///             if (ask.World.TryGet<IBuildingView>(id, out var b)) stock[id] = b.OutputStock.Sum(g => g.Value);
///     }
///     public override void Fill(InfoOverlay overlay, OverlayContent content)
///     {
///         if (content.Of<int>("mymod.stock").TryGetValue(overlay.Id, out int goods)) ((Label)overlay.View).Text = $"{goods}";
///     }
/// }
/// ctx.Register<Func<InfoOverlayKind>>(InfoOverlayKinds.Registry, "mymod.stock", () => new Stock(), after: InfoOverlayKinds.Soldier);
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4.1")]
public abstract class InfoOverlayKind
{
    /// <summary>
    /// What the overlays are made with; null before <see cref="Open"/> (a question asked without a panel, a test).
    /// </summary>
    protected OverlayScene? Scene { get; private set; }

    /// <summary>
    /// The panel stands: called once, before any overlay is made. An override calls the base.
    /// </summary>
    public virtual void Open(OverlayScene scene) => Scene = scene;

    /// <summary>
    /// One event of a tick, in the record's order: the kind makes and takes away its overlays. An entity that leaves the world
    /// takes its overlays with it without this.
    /// </summary>
    public abstract void Apply(SimEvent e, IInfoOverlays overlays);

    /// <summary>
    /// The view of a new overlay, hidden until it shows; its category, anchor and lift are set here where they never change (the
    /// anchor is the start's cell already when it names one). Null makes no overlay.
    /// </summary>
    public abstract Control? Make(InfoOverlay overlay, in OverlayStart start);

    /// <summary>
    /// Where the overlay stands in this frame, for one whose place changes; false hides it at once. The default: whether it has a
    /// place.
    /// </summary>
    /// <param name="overlay">the overlay, whose anchor and lift this sets</param>
    /// <param name="content">the last answer, null before the first</param>
    public virtual bool Place(InfoOverlay overlay, OverlayContent? content) => overlay.Placed;

    /// <summary>
    /// The content is asked for hidden overlays too: a kind whose place the world says.
    /// </summary>
    public virtual bool AsksHidden => false;

    /// <summary>
    /// The content of an overlay that shows, every frame from the last answer; the view applies only what changed.
    /// </summary>
    public abstract void Fill(InfoOverlay overlay, OverlayContent content);

    /// <summary>
    /// The entities that have an overlay in a world as it stands (the match's start, a loaded save), added to
    /// <paramref name="into"/>. The default: none, the events alone make them.
    /// </summary>
    [ReadsWorld]
    public virtual void Seed(IWorldView world, int local, List<OverlayStart> into) { }

    /// <summary>
    /// The content of the overlays asked for; not called when none is. An entity that is gone is left out.
    /// </summary>
    [ReadsWorld]
    public abstract void Answer(in OverlayAsk ask);
}

/// <summary>
/// An overlay kind over another, every answer the one below's: a mod changes a kind of the base game by overriding what it
/// changes (<c>ctx.Wrap(InfoOverlayKinds.Registry, InfoOverlayKinds.Building, below => () => new Mine(below()))</c>).
/// </summary>
[ModApi(Since = "0.4.1")]
public abstract class InfoOverlayKindLayer(InfoOverlayKind below) : InfoOverlayKind
{
    /// <summary>
    /// The kind below.
    /// </summary>
    protected InfoOverlayKind Below { get; } = below;

    /// <inheritdoc/>
    public override void Open(OverlayScene scene)
    {
        base.Open(scene);
        Below.Open(scene);
    }

    /// <inheritdoc/>
    public override void Apply(SimEvent e, IInfoOverlays overlays) => Below.Apply(e, overlays);

    /// <inheritdoc/>
    public override Control? Make(InfoOverlay overlay, in OverlayStart start) => Below.Make(overlay, in start);

    /// <inheritdoc/>
    public override bool Place(InfoOverlay overlay, OverlayContent? content) => Below.Place(overlay, content);

    /// <inheritdoc/>
    public override bool AsksHidden => Below.AsksHidden;

    /// <inheritdoc/>
    public override void Fill(InfoOverlay overlay, OverlayContent content) => Below.Fill(overlay, content);

    /// <inheritdoc/>
    [ReadsWorld]
    public override void Seed(IWorldView world, int local, List<OverlayStart> into) => Below.Seed(world, local, into);

    /// <inheritdoc/>
    [ReadsWorld]
    public override void Answer(in OverlayAsk ask) => Below.Answer(in ask);
}

/// <summary>
/// The kinds of info overlays by name (docs/remake/mods.md §14.5): core.game registers the original's three
/// (<see cref="Register"/>, orders 100 to 300). The order is that of the overlays a match starts with, and so which lies over
/// which.
/// </summary>
[ModApi(Since = "0.4.1")]
public static class InfoOverlayKinds
{
    /// <summary>
    /// The kinds' factories by name, one object made per match.
    /// </summary>
    public static readonly RegistryKey<Func<InfoOverlayKind>> Registry = new("core.game.infoOverlayKinds");

    /// <summary>
    /// The names of the base game's kinds.
    /// </summary>
    public const string Building = "core.game.overlay.building", Fight = "core.game.overlay.fight", Soldier = "core.game.overlay.soldier";

    /// <summary>
    /// The layers an overlay shows on (<see cref="InfoOverlay.Category"/>): the one <c>btInfoMap2</c> switches, the one
    /// <c>btInfoMap3</c> switches, and one that is always on.
    /// </summary>
    public const int Productivity = InfoMapRules.Productivity, Military = InfoMapRules.Military, Always = InfoMapRules.Fights;

    /// <summary>
    /// Registers the base game's kinds for <paramref name="to"/> (core.game's client entry point; a test or a tool without a client
    /// mod set for an owner of its choice).
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register<Func<InfoOverlayKind>>(Registry, Building, static () => new BuildingOverlays(), 100);
        to.Register<Func<InfoOverlayKind>>(Registry, Fight, static () => new FightOverlays(), 200);
        to.Register<Func<InfoOverlayKind>>(Registry, Soldier, static () => new SoldierOverlays(), 300);
    }

    // the current scope's kinds, one new object of each; the base game's where none are registered (a test, a tool)
    internal static (string Name, InfoOverlayKind Kind)[] Make()
    {
        var entries = RegistrySet.Current.Get(Registry).Entries;
        return entries.Count == 0 ? MakeBase() : entries.Select(e => (e.Name, e.Value())).ToArray();
    }

    internal static (string Name, InfoOverlayKind Kind)[] MakeBase() =>
        [(Building, new BuildingOverlays()), (Fight, new FightOverlays()), (Soldier, new SoldierOverlays())];
}

/// <summary>
/// Every kind's overlays of a world as it stands, in the kinds' order, asked once when the panel is made: the ticks' records
/// bring every later one.
/// </summary>
sealed class OverlayStartsQuery((string Name, InfoOverlayKind Kind)[] kinds, int local) : IWorldQuery<List<(int Kind, OverlayStart Start)>>
{
    public List<(int Kind, OverlayStart Start)> Answer(IWorldView live)
    {
        var all = new List<(int, OverlayStart)>();
        if (live.Map is null) return all;
        var starts = new List<OverlayStart>();
        for (int k = 0; k < kinds.Length; k++)
        {
            starts.Clear();
            kinds[k].Kind.Seed(live, local, starts);
            foreach (var s in starts) all.Add((k, s));
        }
        return all;
    }
}
