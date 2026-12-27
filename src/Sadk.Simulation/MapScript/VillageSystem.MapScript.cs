using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The village's operations of the map scripts (lua-runtime.md §3.7: menu.createBuilding S 005d9a30,
/// menu.createBuildingWithSettler S 005d9ac0), kept beside the bindings; both hosts, the Lua tables and the C# scripts, call them.
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    /// <summary>
    /// <c>NVillage::Construction::Complete</c> S 0055ef00 on the building's effective construction, as <c>menu.createBuilding</c>
    /// and <c>menu.createBuildingWithSettler</c> call it right after <see cref="PlaceBuilding"/>: the ware requests cleared, both
    /// remaining values 0, the "completed" event when work was left.
    /// </summary>
    public void CompleteFromScript(Building b) => CompleteConstruction(b);

    /// <summary>
    /// <c>NVillage::TerritoryUpdater::Activate</c> S 00565350, called unconditionally by <c>menu.createBuildingWithSettler</c>: the
    /// territory source of a type with a territory range, the sight, the updater active. No test of an earlier activation, as
    /// in the original.
    /// </summary>
    public void ActivateTerritoryFromScript(Building b) => ActivateTerritory(b, World.System<MapSystem>());

    /// <summary>
    /// <c>NVillage::Workers::SpawnWorker</c> S 0055b6a0: the type's worker (<c>bp_setWorker</c>, property +0x90) created for the
    /// owner at the entrance (<c>Building+0xf8</c>) without leaving a building, linked (<c>VillageLink_LinkWorker</c>), then
    /// <c>Worker::SetInitialStateInBuilding</c> S 0065c710: state <c>Work</c> (0x1d) for a building whose working mode is
    /// <c>Idling</c> (8; <see cref="Work.IWorkBehaviour.StartsInWork"/>), <c>Rest</c> (0x23) for any other. Null when the type has no worker good.
    /// </summary>
    public Settler? SpawnWorker(Building b)
    {
        if (b.Definition.Production.Worker?.Entry is not { } good || SettlerSys is not { } settlers) return null;
        if (settlers.CreateSettler(b.Owner, b.Entrance, good, false) is not { } worker) return null;
        LinkWorker(b, worker.Id);
        worker.State = WorkOf(b).StartsInWork ? SettlerStates.Work : SettlerStates.Rest;
        return worker;
    }

    /// <summary>
    /// A building placed without a placement test and completed at once, without a worker and a garrison (<c>menu.createBuilding</c>
    /// S 005d9a30: <c>NVillage::System::PlaceBuilding</c>, <c>Construction::Complete</c>); null where the placement fails.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public Building? PlaceFinished(Player owner, RegistryEntry type, MapPos cell)
    {
        if (PlaceBuilding(owner, type, cell) is not { } b) return null;
        CompleteFromScript(b);
        return b;
    }

    // the territory radius a manned territory building of a script claims before it is placed, and the soldiers it gets
    // (menu.createBuildingWithSettler S 005d9ac0)
    const int MannedTerritoryRadius = 4, MannedSoldiers = 3;

    /// <summary>
    /// A finished building with the people in it (<c>menu.createBuildingWithSettler</c> S 005d9ac0): for a type with
    /// <c>territoryBuilding</c> (+0xf5) first a territory source of radius 4 at the cell without notification
    /// (<c>MapModifier::AddTerritorySource(cell, 4, player, 0)</c>); then placed, and only when that gave a building: completed; for a
    /// type without <c>territoryBuilding</c> its worker spawned inside (<see cref="SpawnWorker"/>), else three soldiers created on
    /// the cell and linked to the garrison (<c>NSettlers::System::CreateSoldier</c> S 00656310, <c>VillageLink_LinkSoldier</c>); then the
    /// territory updater activated (<c>TerritoryUpdater::Activate</c> S 00565350). [known] The soldiers stay in state 1 (ready,
    /// nothing started): S 005d9ac0 sets no state, <c>Soldier::ctor</c> S 00658420 calls <c>Settler::ctor</c> S 00656c20 with
    /// leaveBuilding 0 (state 1) and <c>VillageLink_LinkSoldier</c> S 0053c4c0 only links; only the military's own
    /// <c>Soldiers::SpawnSoldier</c> S 00566440 calls <c>SetStateInBuilding</c> S 00658770 (0x0c).
    /// </summary>
    /// <param name="owner">the owner</param>
    /// <param name="type">the building type</param>
    /// <param name="cell">its cell</param>
    /// <param name="soldier">the garrison's soldier good, asked only when the building has one</param>
    [ModApi(Since = "0.4.1")]
    public Building? PlaceManned(Player owner, RegistryEntry type, MapPos cell, Func<RegistryEntry> soldier)
    {
        bool territory = type.Definition is BuildingDef { Military.TerritoryBuilding: true };
        if (territory) World.System<MapSystem>().AddTerritorySource(cell, MannedTerritoryRadius, owner.Index, false);
        if (PlaceFinished(owner, type, cell) is not { } b) return null;
        if (!territory) SpawnWorker(b);
        else if (SettlerSys is { } settlers && World.TryGetSystem<MilitarySystem>(out var military))
            for (int i = 0; i < MannedSoldiers; i++)
                if (settlers.CreateSettler(owner.Index, cell, soldier(), false) is Soldier made) military.Garrisons.LinkSoldier(b, made);
        ActivateTerritoryFromScript(b);
        return b;
    }

    /// <summary>
    /// Units of a good out of the player's stores (<c>logic.pl_removeResource</c> S 005b05d0): the depot list (+0x20) in order,
    /// finished buildings of the player only, <c>min(remaining, count)</c> from each until nothing remains or the list ends. The
    /// units taken.
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public int TakeFromDepots(int player, RegistryEntry good, int amount)
    {
        int remaining = amount;
        foreach (var b in DepotBuildings.ToArray())
        {
            if (remaining < 1) break;
            if (!b.Finished || b.Owner != player) continue;
            int n = Math.Min(remaining, b.OutputStock.GetCount(good));
            b.OutputStock.RemoveEntry(good, n);
            remaining -= n;
        }
        return amount - Math.Max(0, remaining);
    }

    /// <summary>
    /// Whether the player has a building with a running territory on the continent (<c>GameQuery_IsMilitaryBuildingOnContinent</c>
    /// S 00534000: the <c>territoryBuilding</c> list, the updater's byte <c>+0xc4 +8</c>).
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public bool HoldsTerritoryOn(int player, int continent) => AnyOn(TerritoryBuildings, player, continent, b => b.TerritoryActive);

    /// <summary>
    /// Whether the player has a finished sacrifice building on the continent (<c>logic.vi_isSacrificeBuildingAtContinent</c> S 005b0970).
    /// </summary>
    [ModApi(Since = "0.4.1")]
    public bool HasSacrificeBuildingOn(int player, int continent) => AnyOn(SacrificeBuildings, player, continent, b => b.Finished);

    bool AnyOn(IReadOnlyList<Building> buildings, int player, int continent, Func<Building, bool> counts)
    {
        var map = World.System<MapSystem>();
        return buildings.Any(b => b.Owner == player && counts(b) && map.InMap(b.Cell) && map.ContinentAt(b.Cell) == continent);
    }
}
