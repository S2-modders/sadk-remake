using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.InfoMaps;

/// <summary>
/// What a building's overlay shows (<c>UpdateFromBuilding</c> S 006403c0): the values its state is worked out from
/// (<see cref="InfoMapRules.Building"/>) and its missing goods, a run of <see cref="OverlayContent.Goods"/>.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct BuildingOverlayContent(BuildingOverlayInput Input, int GoodsStart, int GoodsCount);

/// <summary>
/// What a soldier's overlay shows (<c>OverlaySoldier::UpdateHealthAndColor</c> S 0063dd30): the life points over the soldier
/// good's health (null without a health) and the owner's colour index.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct SoldierOverlayContent(float? Health, int Colour);

/// <summary>
/// What a fight's overlay shows (<c>OverlayFight::UpdateWorldPosition</c> S 0063e310, <c>UpdateDisplay</c> S 0063e190).
/// </summary>
/// <param name="Shown">the fight has a cell and a target (an overlay without them is hidden at once)</param>
/// <param name="Cell">the fight's cell</param>
/// <param name="TargetSize">the size of the target building's type, −1 when the target is no building in the world</param>
/// <param name="TargetName">the target building's type's name</param>
/// <param name="Clock">the clock's number (<see cref="InfoMapRules.FightClock"/>)</param>
[ModApi(Since = "0.3")]
public readonly record struct FightOverlayContent(bool Shown, MapPos Cell, int TargetSize, string? TargetName, int? Clock);

/// <summary>
/// The content of the info overlays that are asked for (<see cref="OverlayQuestion"/>), by entity: plain values, filled again
/// with every answer. An entity that was asked for and is not in its table is gone from the world.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class OverlayContent
{
    /// <summary>The buildings' content.</summary>
    public readonly Dictionary<EntityId, BuildingOverlayContent> Buildings = new();

    /// <summary>The soldiers' content.</summary>
    public readonly Dictionary<EntityId, SoldierOverlayContent> Soldiers = new();

    /// <summary>The fights' content.</summary>
    public readonly Dictionary<EntityId, FightOverlayContent> Fights = new();

    /// <summary>The buildings' missing goods, one run per building (<see cref="BuildingOverlayContent.GoodsStart"/>).</summary>
    public readonly List<RegistryEntry> Goods = new();

    /// <summary>The overlays this content was read for (<see cref="OverlayQuestion.Wanted"/> at that time).</summary>
    public OverlayWanted For = OverlayWanted.None;

    // the tables of the kinds beyond the base game's
    readonly Dictionary<string, System.Collections.IDictionary> others = new(StringComparer.Ordinal);

    /// <summary>
    /// The content of a kind of a mod's by the kind's name (<see cref="InfoOverlayKinds.Registry"/>), empty before every answer:
    /// the kind fills it (<see cref="InfoOverlayKind.Answer"/>) and reads it (<see cref="InfoOverlayKind.Fill"/>) with the same
    /// <typeparamref name="T"/>, a plain value or an object that nobody writes after the answer.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public Dictionary<EntityId, T> Of<T>(string kind)
    {
        if (others.TryGetValue(kind, out var had) && had is Dictionary<EntityId, T> table) return table;
        table = new Dictionary<EntityId, T>();
        others[kind] = table;
        return table;
    }

    internal void Clear()
    {
        Buildings.Clear();
        Soldiers.Clear();
        Fights.Clear();
        Goods.Clear();
        foreach (var t in others.Values) t.Clear();
    }
}

/// <summary>
/// The overlays whose content is asked for: the buildings and soldiers whose overlays show, and every fight (a fight's
/// overlay stands where the world says its fight is). The arrays are never written after the object is made.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record OverlayWanted(EntityId[] Buildings, EntityId[] Soldiers, EntityId[] Fights)
{
    // before None, which starts with it
    static readonly IReadOnlyDictionary<string, EntityId[]> nothing = new Dictionary<string, EntityId[]>();

    /// <summary>Nothing asked for.</summary>
    public static readonly OverlayWanted None = new(Array.Empty<EntityId>(), Array.Empty<EntityId>(), Array.Empty<EntityId>());

    /// <summary>
    /// The entities asked for of each kind beyond the base game's, by the kind's name (<see cref="InfoOverlayKinds.Registry"/>).
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public IReadOnlyDictionary<string, EntityId[]> Others { get; init; } = nothing;

    /// <summary>
    /// The entities asked for of a kind.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public IReadOnlyList<EntityId> Of(string kind) => kind switch
    {
        InfoOverlayKinds.Building => Buildings,
        InfoOverlayKinds.Soldier => Soldiers,
        InfoOverlayKinds.Fight => Fights,
        _ => Others.TryGetValue(kind, out var ids) ? ids : [],
    };
}

/// <summary>
/// The entities that have an info overlay in a world as it stands (<see cref="OverlaySeedQuery"/>).
/// </summary>
/// <param name="Buildings">the local player's buildings: id, type and anchor cell</param>
/// <param name="Fights">the fights</param>
/// <param name="Soldiers">the soldiers that are in a fight</param>
[ModApi(Since = "0.3")]
public sealed record OverlaySeed(IReadOnlyList<(EntityId Id, RegistryEntry Type, MapPos Cell)> Buildings, IReadOnlyList<EntityId> Fights,
                                 IReadOnlyList<EntityId> Soldiers);

/// <summary>
/// The entities that have one of the base game's overlays in a world that already has entities (a loaded save); every kind's are
/// <see cref="InfoOverlayKind.Seed"/>.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record OverlaySeedQuery(int Local) : IWorldQuery<OverlaySeed>
{
    /// <inheritdoc/>
    public OverlaySeed Answer(IWorldView live)
    {
        // the base game's kinds' own starts (InfoOverlayKind.Seed)
        List<OverlayStart> Starts(InfoOverlayKind kind)
        {
            var starts = new List<OverlayStart>();
            kind.Seed(live, Local, starts);
            return starts;
        }
        return new OverlaySeed(Starts(new BuildingOverlays()).ConvertAll(static s => (s.Id, s.Type!, s.Cell)),
            Starts(new FightOverlays()).ConvertAll(static s => s.Id), Starts(new SoldierOverlays()).ConvertAll(static s => s.Id));
    }
}

/// <summary>
/// The info overlays' question, watched for as long as the overlay panel stands (sim-boundary.md §4.4): the content of the
/// overlays that show, read on the thread that holds the world between two ticks. The panel names the overlays it wants
/// (<see cref="Wanted"/>, swapped whole when the shown ones change), so the answer is sized by what is on the screen, and one
/// question stands for the whole match. Each kind answers its part (<see cref="InfoOverlayKind.Answer"/>). Two such questions
/// are never equal.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class OverlayQuestion : IWorldRefill<OverlayContent>, IEquatable<OverlayQuestion>
{
    readonly int local;
    readonly (string Name, InfoOverlayKind Kind)[] kinds;
    volatile OverlayWanted wanted = OverlayWanted.None;

    /// <param name="local">the local player (whose fights' clocks count for him)</param>
    public OverlayQuestion(int local) : this(local, InfoOverlayKinds.Make()) { }

    internal OverlayQuestion(int local, (string Name, InfoOverlayKind Kind)[] kinds) => (this.local, this.kinds) = (local, kinds);

    /// <summary>
    /// The overlays asked for; the panel sets a new object when they change.
    /// </summary>
    public OverlayWanted Wanted
    {
        get => wanted;
        set => wanted = value;
    }

    /// <inheritdoc/>
    public bool Equals(OverlayQuestion? other) => ReferenceEquals(this, other);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => ReferenceEquals(this, obj);

    /// <inheritdoc/>
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    /// <inheritdoc/>
    public OverlayContent Answer(IWorldView live, OverlayContent? into)
    {
        var content = into ?? new OverlayContent();
        var asked = wanted;
        content.For = asked;
        content.Clear();
        foreach (var (name, kind) in kinds)
            if (asked.Of(name) is { Count: > 0 } ids)
                kind.Answer(new OverlayAsk { World = live, Local = local, Ids = ids, Content = content });
        return content;
    }
}
