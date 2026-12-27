namespace Sadk.Formats.Settings;

public sealed partial class GameSettings
{
    /// <summary>
    /// The colour map of the buildings when <c>buildings.xml</c>'s root has no <c>colorMap</c>: the exe's literal at
    /// S 007f9070, which <c>Scene_LoadBuildingsXml</c> takes at S 006822a1 [known]. The file itself is read by core.game's
    /// building layer (<c>BuildingDescriptors</c>), not with these settings.
    /// </summary>
    public const string DefaultBuildingColorMap = @"[data]\buildings\colors.tga";
}
