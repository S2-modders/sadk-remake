using Core.Game.Rendering.Characters;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace League.Client.Figures;

/// <summary>
/// When a blow is seen to hit: after how many ticks of its clip, which is the game's own number for the soldier who strikes so
/// (<c>gp_addHitTime</c>).
/// </summary>
/// <param name="registry">the match's goods</param>
/// <param name="looks">as which weapon a figure holds its tool</param>
public sealed class BlowTimes(Registry? registry, SettlerLooks looks)
{
    // for a look no soldier strikes as
    const int Unknown = 4;

    /// <summary>
    /// For a unit in the look: a soldier's own time, a figure's that of the first soldier with the weapon it strikes with.
    /// </summary>
    public int Of(RegistryEntry? look)
    {
        if (look?.Definition is not GoodDef good) return Unknown;
        if (First(good) is { } own) return own;
        string weapon = looks.Of(look.Key) is { Strike.Length: > 0 } held ? held.Strike : Held(good);
        foreach (var e in registry?.Entries(BaseKinds.Good) ?? [])
            if (e.Definition is GoodDef { SettlerType: SettlerType.Soldier } soldier && string.Equals(Held(soldier), weapon, StringComparison.OrdinalIgnoreCase)
                && First(soldier) is { } time) return time;
        return Unknown;

        static int? First(GoodDef g) => g.Soldier.HitTimes is { Count: > 0 } hits ? Math.Max(1, hits[0]) : null;
        static string Held(GoodDef g) => (g.GfxGood?.Entry?.Definition as GoodDef)?.Name ?? "";
    }
}
