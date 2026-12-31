using Sadk.Engine.Lua;

namespace Sadk.Engine.Content.Properties;

/// <summary>
/// The singleton blocks (properties-data.md §2.10): <c>cfg_*</c> (<c>GameConfig</c>), <c>mi_*</c> (<c>MilitaryConfig</c>), <c>sh_*</c>
/// (<c>ShipConfig</c>) and <c>si_addSignDoodadId</c> (the sign table). They take no record id; <c>mi_*</c> and several <c>sh_*</c> take a
/// tribe first.
/// </summary>
public partial class PropertiesLibrary
{
    GameConfigDef Cfg => Db.GameConfig;

    /// <summary>
    /// S 0054c220.
    /// </summary>
    [LuaFunction("cfg_setSettlerSkeletonDoodad", Class = BindingClass.Data)]
    public void CfgSetSettlerSkeletonDoodad(LuaArgs a) =>
        Cfg.SettlerSkeletonDoodad = OptRefArg<DoodadDef>(BaseKinds.Doodad, a, 0);

    /// <summary>
    /// S 0054c250.
    /// </summary>
    [LuaFunction("cfg_setSettlerDyingTime", Class = BindingClass.Data)]
    public void CfgSetSettlerDyingTime(LuaArgs a) => Cfg.SettlerDyingTime = a.Float(0);

    /// <summary>
    /// S 0054c280.
    /// </summary>
    [LuaFunction("cfg_setCatapultRotationTimeFactor", Class = BindingClass.Data)]
    public void CfgSetCatapultRotationTimeFactor(LuaArgs a) => Cfg.CatapultRotationTimeFactor = a.Float(0);

    /// <summary>
    /// S 0054c2d0.
    /// </summary>
    [LuaFunction("cfg_setCatapultFlightTimeFactor", Class = BindingClass.Data)]
    public void CfgSetCatapultFlightTimeFactor(LuaArgs a) => Cfg.CatapultFlightTimeFactor = a.Float(0);

    /// <summary>
    /// S 0054c2b0.
    /// </summary>
    [LuaFunction("cfg_setBowFlightTimeFactor", Class = BindingClass.Data)]
    public void CfgSetBowFlightTimeFactor(LuaArgs a) => Cfg.BowFlightTimeFactor = a.Float(0);

    /// <summary>
    /// S 0054c300.
    /// </summary>
    [LuaFunction("cfg_setFishingDistance", Class = BindingClass.Data)]
    public void CfgSetFishingDistance(LuaArgs a) => Cfg.FishingDistance = a.Int(0);

    /// <summary>
    /// S 0054c330: rounded to single precision (<c>config.lua</c> 0.058 is not exact, §8).
    /// </summary>
    [LuaFunction("cfg_setSettlerSpeed", Class = BindingClass.Data)]
    public void CfgSetSettlerSpeed(LuaArgs a) => Cfg.SettlerSpeed = a.Float(0);

    /// <summary>
    /// S 0054c360.
    /// </summary>
    [LuaFunction("cfg_setSpawnPointUpdateTime", Class = BindingClass.Data)]
    public void CfgSetSpawnPointUpdateTime(LuaArgs a) => Cfg.SpawnPointUpdateTime = a.Int(0);

    /// <summary>
    /// S 0054c380; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("cfg_setGameSpeed", Class = BindingClass.Data)]
    public void CfgSetGameSpeed(LuaArgs a) => Cfg.GameSpeed = a.Float(0);

    /// <summary>
    /// S 0054c3b0 (called from <c>patterns.lua</c>).
    /// </summary>
    [LuaFunction("cfg_setBorderPattern", Class = BindingClass.Data)]
    public void CfgSetBorderPattern(LuaArgs a) => Cfg.BorderPattern = OptRefArg<PatternDef>(BaseKinds.Pattern, a, 0);

    /// <summary>
    /// S 0054c410.
    /// </summary>
    [LuaFunction("cfg_setPickupTime", Class = BindingClass.Data)]
    public void CfgSetPickupTime(LuaArgs a) => Cfg.PickupTime = a.Float(0);

    /// <summary>
    /// S 0054c440.
    /// </summary>
    [LuaFunction("cfg_setDropTime", Class = BindingClass.Data)]
    public void CfgSetDropTime(LuaArgs a) => Cfg.DropTime = a.Float(0);

    /// <summary>
    /// S 0054c470.
    /// </summary>
    [LuaFunction("cfg_setBulldozeTime", Class = BindingClass.Data)]
    public void CfgSetBulldozeTime(LuaArgs a) => Cfg.BulldozeTime = a.Float(0);

    /// <summary>
    /// S 0054c4a0.
    /// </summary>
    [LuaFunction("cfg_setFlagPackageLimit", Class = BindingClass.Data)]
    public void CfgSetFlagPackageLimit(LuaArgs a) => Cfg.FlagPackageLimit = a.Int(0);

    /// <summary>
    /// S 0054c3e0.
    /// </summary>
    [LuaFunction("cfg_setConstructTime", Class = BindingClass.Data)]
    public void CfgSetConstructTime(LuaArgs a) => Cfg.ConstructTime = a.Float(0);

    /// <summary>
    /// S 0054c200.
    /// </summary>
    [LuaFunction("cfg_setMaxWaterStreetWaterDepth", Class = BindingClass.Data)]
    public void CfgSetMaxWaterStreetWaterDepth(LuaArgs a) => Cfg.MaxWaterStreetWaterDepth = a.Int(0);

    /// <summary>
    /// S 0054c1c0.
    /// </summary>
    [LuaFunction("cfg_setChestDoodadId", Class = BindingClass.Data)]
    public void CfgSetChestDoodadId(LuaArgs a) => Cfg.ChestDoodad = OptRefArg<DoodadDef>(BaseKinds.Doodad, a, 0);

    /// <summary>
    /// S 0054c1a0.
    /// </summary>
    [LuaFunction("cfg_setOpenChestDoodadId", Class = BindingClass.Data)]
    public void CfgSetOpenChestDoodadId(LuaArgs a) =>
        Cfg.OpenChestDoodad = OptRefArg<DoodadDef>(BaseKinds.Doodad, a, 0);

    /// <summary>
    /// S 0054c1e0; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("cfg_setChestOwningTime", Class = BindingClass.Data)]
    public void CfgSetChestOwningTime(LuaArgs a) => Cfg.ChestOwningTime = a.Int(0);

    /// <summary>
    /// S 0054c180: must run before the first <c>sf_addCost</c> (§3.2; <c>config.lua</c> loads before <c>sacrifices.lua</c>).
    /// </summary>
    [LuaFunction("cfg_setSacrificeGoodId", Class = BindingClass.Data)]
    public void CfgSetSacrificeGoodId(LuaArgs a) => Cfg.SacrificeGood = OptRefArg<GoodDef>(BaseKinds.Good, a, 0);

    // ---- military ----

    /// <summary>
    /// S 0054cb60 → <c>MilitaryConfig::SetSoldierId</c> S 00554290 (§3.3): <c>(tribe, kind, level, good)</c>. The good's health
    /// is read now, so the good must exist (unchecked getter in the original). [deviation: crash] S 00554290: the original
    /// checks neither kind nor level (kind 0..1 and level 0..4 index member maps); outside them it is a Lua error here.
    /// </summary>
    [LuaFunction("mi_setSoldierId", Class = BindingClass.Data)]
    public void MiSetSoldierId(LuaArgs a)
    {
        var m = Db.Military;
        int kind = Index(a, 1, m.SoldierKinds.Count, "soldier kind");
        int level = Index(a, 2, m.SoldierKinds[kind].Levels.Count, "soldier level");
        var good = Db.Record<GoodDef>(BaseKinds.Good, a.Int(3));
        m.SetSoldier(RefArg<TribeDef>(BaseKinds.Tribe, a, 0), kind, level, RefArg<GoodDef>(BaseKinds.Good, a, 3), good.Soldier.Health);
    }

    /// <summary>
    /// S 0054cbf0.
    /// </summary>
    [LuaFunction("mi_setRegenerationRate", Class = BindingClass.Data)]
    public void MiSetRegenerationRate(LuaArgs a) => Db.Military.RegenerationRate = a.Int(0);

    /// <summary>
    /// S 0054cc20.
    /// </summary>
    [LuaFunction("mi_setWaitForTacticTime", Class = BindingClass.Data)]
    public void MiSetWaitForTacticTime(LuaArgs a) => Db.Military.WaitForTacticTime = a.Int(0);

    /// <summary>
    /// S 0054cbc0.
    /// </summary>
    [LuaFunction("mi_setActionsInFightDelayTime", Class = BindingClass.Data)]
    public void MiSetActionsInFightDelayTime(LuaArgs a) => Db.Military.ActionsInFightDelayTime = a.Int(0);

    /// <summary>
    /// S 0054cc50.
    /// </summary>
    [LuaFunction("mi_setHealthExchangeDistance", Class = BindingClass.Data)]
    public void MiSetHealthExchangeDistance(LuaArgs a) => Db.Military.HealthExchangeDistance = a.Int(0);

    // ---- ships ----

    /// <summary>
    /// S 0054caa0: <c>(tribe, v)</c>.
    /// </summary>
    [LuaFunction("sh_setSpeed", Class = BindingClass.Data)]
    public void ShSetSpeed(LuaArgs a) => Db.Ship.Speed[RefArg<TribeDef>(BaseKinds.Tribe, a, 0)] = a.Float(1);

    /// <summary>
    /// S 0054cae0.
    /// </summary>
    [LuaFunction("sh_setSize", Class = BindingClass.Data)]
    public void ShSetSize(LuaArgs a) => Db.Ship.Size = a.Int(0);

    /// <summary>
    /// S 0054cb10.
    /// </summary>
    [LuaFunction("sh_setConstructTime", Class = BindingClass.Data)]
    public void ShSetConstructTime(LuaArgs a) => Db.Ship.ConstructTime = a.Float(0);

    /// <summary>
    /// S 0054ca70.
    /// </summary>
    [LuaFunction("sh_setStockLimit", Class = BindingClass.Data)]
    public void ShSetStockLimit(LuaArgs a) => Db.Ship.StockLimit = a.Int(0);

    /// <summary>
    /// S 0054ca30: <c>(tribe, building)</c>.
    /// </summary>
    [LuaFunction("sh_setExpeditionBuilding", Class = BindingClass.Data)]
    public void ShSetExpeditionBuilding(LuaArgs a) =>
        Db.Ship.ExpeditionBuilding[RefArg<TribeDef>(BaseKinds.Tribe, a, 0)] = RefArg<BuildingDef>(BaseKinds.Building, a, 1);

    /// <summary>
    /// S 0054ca10.
    /// </summary>
    [LuaFunction("sh_setWaitTime", Class = BindingClass.Data)]
    public void ShSetWaitTime(LuaArgs a) => Db.Ship.WaitTime = a.Int(0);

    /// <summary>
    /// S 0054cb40.
    /// </summary>
    [LuaFunction("sh_setSinkingTime", Class = BindingClass.Data)]
    public void ShSetSinkingTime(LuaArgs a) => Db.Ship.SinkingTime = a.Int(0);

    // ---- signs ----

    /// <summary>
    /// S 0054cc80 → <c>SignDoodadTable::Add</c> S 005574f0: <c>(good, threshold, doodad)</c>, sorted insert by threshold; good
    /// -1 is the "nothing found" sign's key.
    /// </summary>
    [LuaFunction("si_addSignDoodadId", Class = BindingClass.Data)]
    public void SiAddSignDoodadId(LuaArgs a) =>
        Db.Signs.Add(OptRefArg<GoodDef>(BaseKinds.Good, a, 0), a.Int(1), OptRefArg<DoodadDef>(BaseKinds.Doodad, a, 2));
}
