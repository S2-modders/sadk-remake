using System.Xml.Linq;
using Core.Game.Map;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.InfoMaps;

// The base game's overlay kinds (InfoOverlayKinds.Register). Each keeps the answer's scratch, used only by the thread that
// answers, apart from what its views are made and filled with on the main thread.

/// <summary>
/// The building overlays (<c>CreateBuildingOverlay</c> S 0061f980, from the building-created callback S 005ead80): the local human
/// player's buildings only, category 1 for the military types (<see cref="InfoMapRules.BuildingCategory"/>), else 0; at the
/// building's cell on the terrain (<c>SetWorldCellWithSizeOffset</c> S 0063e770), lifted by its size
/// (<see cref="InfoMapRules.Lift"/>). The content is <c>UpdateFromBuilding</c> S 006403c0 (<see cref="InfoMapRules.Building"/>).
/// </summary>
sealed class BuildingOverlays : InfoOverlayKind
{
    // the main thread's: the template, the missing goods' pictures by name, and the good without one
    BuildingOverlayLayout layout = null!;
    readonly Dictionary<string, UiPicture> goodPictures = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Texture2D?> goodIcons = new(StringComparer.OrdinalIgnoreCase);
    UiPicture? emptyGood;
    Texture2D? emptyGoodTexture;
    // a building's missing goods' pictures, kept for the next building
    readonly List<Texture2D?> pictures = new();

    // the answering thread's
    readonly HashSet<RegistryEntry> inStock = new();
    readonly List<RegistryEntry> missing = new();
    readonly Dictionary<RegistryEntry, Dictionary<RegistryEntry, int>> soldierGoods = new();
    static readonly Dictionary<RegistryEntry, int> NoSoldierGoods = new();

    public override void Open(OverlayScene scene)
    {
        base.Open(scene);
        layout = new BuildingOverlayLayout(scene.Ui.Templates, scene.Templates);
        // looked up without regard to case (the remake's; the original's FindChild S 006e7980 compares the bytes)
        foreach (var (name, picture) in scene.Icons.SmallRedGoods) goodPictures.TryAdd(name, picture);
        // a good without a small red icon shows IconConfig's empty good (S 0063fd10; iconconfig.xml <Goods><EmptyGood>)
        emptyGood = scene.Icons.Goods.Of(Selection.GoodIcons.EmptyGood);
    }

    public override void Apply(SimEvent e, IInfoOverlays overlays)
    {
        if (e is BuildingAdded a && a.Owner == Scene!.Local) overlays.Add(new OverlayStart { Id = a.Id, Cell = a.Cell, Type = a.Type });
    }

    // the original fills it once at creation (UpdateFromBuilding), here its content comes with the first answer after it shows (it
    // fades in from nothing)
    public override Control? Make(InfoOverlay overlay, in OverlayStart start)
    {
        if (start.Type?.Definition is not BuildingDef def) return null;
        overlay.Category = InfoMapRules.BuildingCategory(def);
        overlay.Lift = InfoMapRules.Lift(def.Size, layout.Lift.Small, layout.Lift.Medium, layout.Lift.Large, Scene!.Looks());
        return new BuildingOverlayView(Scene.Ui, layout);
    }

    // the building's state from its content, the missing goods' pictures (UpdateMissingGoodIcons S 0063fd10)
    public override void Fill(InfoOverlay overlay, OverlayContent content)
    {
        if (!content.Buildings.TryGetValue(overlay.Id, out var shown)) return;
        var state = InfoMapRules.Building(shown.Input);
        pictures.Clear();
        for (int i = 0; i < shown.GoodsCount; i++)
        {
            var good = content.Goods[shown.GoodsStart + i];
            pictures.Add(GoodIcon(good.Definition is GoodDef gd ? gd.Name : good.Key) ?? (emptyGoodTexture ??= Scene!.Ui.Picture(emptyGood)));
        }
        ((BuildingOverlayView)overlay.View).Apply(state, pictures);
    }

    // by the good's name as asked, so that a name with spaces is not replaced again in every frame
    Texture2D? GoodIcon(string name)
    {
        if (goodIcons.TryGetValue(name, out var t)) return t;
        var key = name.Replace(' ', '_');
        t = goodPictures.TryGetValue(key, out var p) ? Scene!.Ui.Picture(p) : null;
        goodIcons[name] = t;
        return t;
    }

    [ReadsWorld]
    public override void Seed(IWorldView world, int local, List<OverlayStart> into)
    {
        foreach (var id in Overlaid.All(world, EntityKind.Building))
            if (world.TryGet<IBuildingView>(id, out var b) && b.Owner == local && b.Type is { } type)
                into.Add(new OverlayStart { Id = id, Cell = b.Cell, Type = type });
    }

    [ReadsWorld]
    public override void Answer(in OverlayAsk ask)
    {
        for (int i = 0; i < ask.Ids.Count; i++)
        {
            var id = ask.Ids[i];
            if (ask.World.TryGet<IBuildingView>(id, out var b) && b.Type?.Definition is BuildingDef def)
                ask.Content.Buildings[id] = Building(ask.World, id, b, def, ask.Content.Goods);
        }
    }

    // UpdateFromBuilding S 006403c0: the building's state from the views, its missing goods appended to the answer's
    [ReadsWorld]
    BuildingOverlayContent Building(IWorldView w, EntityId id, IBuildingView b, BuildingDef def, List<RegistryEntry> goods)
    {
        var input = Input(w, id, b, def);
        int start = goods.Count;
        if (InfoMapRules.Building(input).MissingGoods)
        {
            // UpdateMissingGoodIcons S 0063fd10: the requested goods with no delivery on its way that are not in the stock,
            // once each, in the goods' order, at most ten
            inStock.Clear();
            foreach (var (good, amount) in b.InputStock)
                if (amount > 0) inStock.Add(good);
            missing.Clear();
            var requests = b.Requests;
            for (int i = 0; i < requests.Count; i++)                // by index: a list's enumerator through its interface is garbage
            {
                var r = requests[i];
                if (!r.OnTheWay && !inStock.Contains(r.Good) && !missing.Contains(r.Good)) missing.Add(r.Good);
            }
            missing.Sort(static (x, y) => x.Id.CompareTo(y.Id));
            for (int i = 0; i < missing.Count && i < BuildingOverlayView.GoodIconCount; i++) goods.Add(missing[i]);
        }
        return new BuildingOverlayContent(input, start, goods.Count - start);
    }

    [ReadsWorld]
    BuildingOverlayInput Input(IWorldView w, EntityId id, IBuildingView b, BuildingDef def)
    {
        int swords = 0, bows = 0;
        bool attacked = false;
        if (def.Military.Casern || def.Military.TerritoryBuilding)
        {
            // the garrison's soldiers by kind, plus the soldiers the store holds as goods: per kind every level's soldier good
            // of the building's tribe (MilitaryConfig::GetSoldierId over SoldierLevelRange) counted in Depot+0x28
            if (w.TryGet<IMilitaryBuildingView>(id, out var m))
            {
                var garrison = m.Garrison;
                for (int i = 0; i < garrison.Count; i++)
                    if (w.TryGet<ISoldierView>(garrison[i], out var sv)) { if (sv.SoldierKind == 0) swords++; else if (sv.SoldierKind == 1) bows++; }
                attacked = m.UnderAttackBy.IsValid;
            }
            var kinds = SoldierGoods(w, b.Tribe);
            foreach (var (good, amount) in b.OutputStock)
                if (kinds.TryGetValue(good, out int kind)) { if (kind == 0) swords += amount; else if (kind == 1) bows += amount; }
        }
        float? productivity = w.View<IStatisticsView>() is { } stats && stats.TryGetProductivity(id, out var pr) ? pr : null;
        // the effective construction (Building::GetEffectiveConstruction S 0055bf90): the upgrade's while one runs
        bool upgrading = b.Upgrading;
        // a barracks' coin icon: its soldier training's promotion (SoldierTraining+0x10 SoldierUpgrade, +4 enabled) is off
        bool coinsOff = def.Military.Casern && w.TryGet<ISoldierTrainingView>(id, out var training) && !training.UpgradeEnabled;
        return new BuildingOverlayInput
        {
            Name = def.Name,
            RemainingA = upgrading ? b.UpgradeRemainingA : b.RemainingA, RemainingB = upgrading ? b.UpgradeRemainingB : b.RemainingB,
            Paused = b.Paused, BuilderMissing = !b.Builder.IsValid,
            Catapult = def.Military.Catapult, WorkerLimit = def.Production.WorkerLimit, HasProductivity = def.Production.Productivity,
            Casern = def.Military.Casern, Depot = def.Depot, TerritoryBuilding = def.Military.TerritoryBuilding,
            Plants = def.Production.PlantingDeposit?.Entry is not null, Produces = def.Production.Product.Good?.Entry is not null,
            Workers = b.WorkerCount, ProductionEnabled = b.ProductionEnabled, CoinUpgradeOff = coinsOff,
            Swordsmen = swords, Bowmen = bows, UnderAttack = attacked, HitpointRatio = b.HitpointRatio, Productivity = productivity,
        };
    }

    // the soldier goods of a tribe and their kinds (the military config's tables, mi_setSoldierId)
    Dictionary<RegistryEntry, int> SoldierGoods(IWorldView w, RegistryEntry? tribe)
    {
        if (tribe is null) return NoSoldierGoods;
        if (soldierGoods.TryGetValue(tribe, out var map)) return map;
        map = new Dictionary<RegistryEntry, int>();
        if (w.Config<MilitaryConfigDef>(BaseKinds.MilitaryConfigKey) is { } config && tribe.Definition is TribeDef t)
            for (int kind = 0; kind < config.SoldierKinds.Count; kind++)
                foreach (var level in config.SoldierKinds[kind].Levels)
                    if (level.Soldier.TryGetValue(t, out var good) && good.Entry is { } g) map.TryAdd(g, kind);
        return soldierGoods[tribe] = map;
    }
}

/// <summary>
/// The fight overlays (<c>CreateFightOverlay</c> S 0061f830, made and destroyed by <c>OnFightAdded</c> S 005eade0, slots 13 and
/// 14): every fight's, category 4 and so always on. The anchor is the fight's target cell (<c>+0x48</c>) on the terrain
/// (<c>SetWorldCell</c> S 0063da50), lifted by the target type's size with the template's own offsets
/// (<c>OverlayFight::UpdateWorldPosition</c> S 0063e310); without a cell or a target the overlay is hidden at once.
/// </summary>
sealed class FightOverlays : InfoOverlayKind
{
    UiElement template = null!;
    (float Small, float Medium, float Large) lift;

    public override void Open(OverlayScene scene)
    {
        base.Open(scene);
        template = scene.Ui.Templates.Element(scene.Templates?.Root?.Element(InfoOverlayPanel.FightTemplate) ?? new XElement(InfoOverlayPanel.FightTemplate));
        // the constructor's lift (S 0063e110: large 0.09, medium 0.06, small 0.04), then the template's (LoadFromXml S 0063e450)
        var d = InfoMapRules.DefaultLift;
        lift = (template.Float("offsetSmall", d.Small), template.Float("offsetMedium", d.Medium), template.Float("offsetLarge", d.Large));
    }

    public override void Apply(SimEvent e, IInfoOverlays overlays)
    {
        if (e is EntityAdded a && a.Kind == EntityKind.Fight) overlays.Add(new OverlayStart { Id = a.Id });
    }

    // its place and display come with the first answer
    public override Control Make(InfoOverlay overlay, in OverlayStart start)
    {
        overlay.Category = InfoOverlayKinds.Always;
        return new FightOverlayView(Scene!.Ui, template);
    }

    // every fight's place is asked for
    public override bool AsksHidden => true;

    // UpdateWorldPosition S 0063e310: no cell or no target hides it at once; a fight the answer does not know yet keeps its place
    public override bool Place(InfoOverlay overlay, OverlayContent? content)
    {
        if (content is null || !content.Fights.TryGetValue(overlay.Id, out var f)) return overlay.Placed;
        overlay.Placed = f.Shown;
        if (f.Shown)
        {
            overlay.Anchor = Scene!.PointOf(f.Cell);
            overlay.Lift = f.TargetSize >= 0 ? InfoMapRules.Lift(f.TargetSize, lift.Small, lift.Medium, lift.Large, Scene.Looks()) : 0f;
        }
        return f.Shown;
    }

    // OverlayFight::UpdateDisplay S 0063e190: the target's name, the swords, the clock
    public override void Fill(InfoOverlay overlay, OverlayContent content)
    {
        if (content.Fights.TryGetValue(overlay.Id, out var fight)) ((FightOverlayView)overlay.View).Apply(fight.TargetName, fight.Clock);
    }

    [ReadsWorld]
    public override void Seed(IWorldView world, int local, List<OverlayStart> into)
    {
        foreach (var id in Overlaid.All(world, EntityKind.Fight)) into.Add(new OverlayStart { Id = id });
    }

    [ReadsWorld]
    public override void Answer(in OverlayAsk ask)
    {
        var live = ask.World;
        for (int i = 0; i < ask.Ids.Count; i++)
        {
            var id = ask.Ids[i];
            if (!live.TryGet<IFightView>(id, out var f)) continue;
            IBuildingView? target = f.Target.IsValid && live.TryGet<IBuildingView>(f.Target, out var t) ? t : null;
            int destroy = target is not null && live.TryGet<IMilitaryBuildingView>(f.Target, out var m) ? m.DestroyCountdown : -1;
            var targetDef = target?.Type?.Definition as BuildingDef;
            ask.Content.Fights[id] = new FightOverlayContent(f.Cell != MapPos.None && f.Target.IsValid, f.Cell, targetDef?.Size ?? -1, targetDef?.Name,
                InfoMapRules.FightClock(f.AttackerPlayer == ask.Local, f.Ending, f.EndCountdown, target is not null, target?.Owner == ask.Local, destroy));
        }
    }
}

/// <summary>
/// The soldier overlays (<c>CreateSoldierOverlay</c> S 0061f770): every player's soldiers while they are in a fight, made on
/// "entered fight" (callback slot 10, <c>Game::OnSoldierEnteredFight</c> S 005eae00; <see cref="SoldierFightLinkChanged"/>),
/// destroyed on "left fight" (slot 11); category 1. Each frame the anchor is the top of the soldier's character
/// (<c>UpdatePositionFromSettler</c> S 0064ba40). The health and colour are refreshed every frame while it shows.
/// </summary>
sealed class SoldierOverlays : InfoOverlayKind
{
    UiElement template = null!;

    public override void Open(OverlayScene scene)
    {
        base.Open(scene);
        template = scene.Ui.Templates.Element(scene.Templates?.Root?.Element(InfoOverlayPanel.SoldierTemplate) ?? new XElement(InfoOverlayPanel.SoldierTemplate));
    }

    public override void Apply(SimEvent e, IInfoOverlays overlays)
    {
        if (e is not SoldierFightLinkChanged l) return;
        if (l.Entered) overlays.Add(new OverlayStart { Id = l.Soldier });
        else overlays.Remove(l.Soldier);
    }

    public override Control Make(InfoOverlay overlay, in OverlayStart start)
    {
        overlay.Category = InfoOverlayKinds.Military;
        return new SoldierOverlayView(Scene!.Ui, template);
    }

    // UpdatePositionFromSettler S 0064ba40: without a character the overlay is hidden at once; else its top, and the character's
    // visible byte is the overlay's test (the remake's characters are always shown)
    public override bool Place(InfoOverlay overlay, OverlayContent? content)
    {
        if (Scene!.TopOf(overlay.Id) is not { } top) return false;
        overlay.Anchor = top;
        return true;
    }

    // OverlaySoldier::UpdateHealthAndColor S 0063dd30: the original indexes its colour table without a check; an index outside it
    // keeps the dot's colour [the remake's own guard]
    public override void Fill(InfoOverlay overlay, OverlayContent content)
    {
        if (!content.Soldiers.TryGetValue(overlay.Id, out var s)) return;
        var colours = Scene!.PlayerColours;
        ((SoldierOverlayView)overlay.View).Apply(s.Health, s.Colour >= 0 && s.Colour < colours.Count ? colours[s.Colour] : null);
    }

    [ReadsWorld]
    public override void Seed(IWorldView world, int local, List<OverlayStart> into)
    {
        foreach (var id in Overlaid.All(world, EntityKind.Settler))
            if (world.TryGet<ISoldierView>(id, out var s) && s.InFight) into.Add(new OverlayStart { Id = id });
    }

    [ReadsWorld]
    public override void Answer(in OverlayAsk ask)
    {
        var players = ask.World.View<IPlayersView>();
        for (int i = 0; i < ask.Ids.Count; i++)
        {
            var id = ask.Ids[i];
            if (!ask.World.TryGet<ISoldierView>(id, out var s)) continue;
            int health = (s.Type?.Definition as GoodDef)?.Soldier?.Health ?? 0;
            ask.Content.Soldiers[id] = new SoldierOverlayContent(InfoMapRules.HealthRatio(s.LifePoints, health), players?.PlayerOf(s.Owner).ColorIndex ?? s.Owner);
        }
    }
}

static class Overlaid
{
    // every entity of a kind on the map, for a match's start
    [ReadsWorld]
    public static List<EntityId> All(IWorldView world, EntityKind kind)
    {
        var ids = new List<EntityId>();
        if (world.Map is { } map) world.Query(kind, new GridRect(0, 0, map.Width - 1, map.Height - 1), ids);
        return ids;
    }
}
