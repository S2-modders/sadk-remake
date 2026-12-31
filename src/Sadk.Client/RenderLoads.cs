using Godot;
using Sadk.Engine.Assets;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering;

/// <summary>
/// Models and shaders through the asset cache: null and one line to <c>report</c>, begun with the owner's name, for what is
/// missing or does not load.
/// </summary>
internal static class RenderLoads
{
    /// <summary>
    /// A model by an original reference.
    /// </summary>
    public static ModelAsset? Model(this RenderContext rc, string reference, Action<string> report, string? owner = null)
    {
        string who = owner is null ? "" : owner + ": ";
        if (rc.Find(reference, AssetKinds.Model) is not { } entry) { report($"{who}model {reference} not found"); return null; }
        try
        {
            if (rc.Assets.Load<object>(entry.Path, AssetKinds.Model) is ModelAsset m) return m;
            report($"{who}{entry.Path} is not a model");
        }
        catch (AssetLoadException x) { report($"{who}{entry.Path}: {x.Message}"); }
        return null;
    }

    /// <summary>
    /// A shader by its path.
    /// </summary>
    public static Shader? Shader(this RenderContext rc, string path, Action<string> report, string? owner = null)
    {
        try { return rc.Assets.Load<Shader>(path, AssetKinds.Shader); }
        catch (AssetLoadException x) { report($"{(owner is null ? "" : owner + ": ")}{path}: {x.Message}"); return null; }
    }
}

/// <summary>
/// A layer's problems, each once, for the debug panel and the game's log.
/// </summary>
internal sealed class ProblemLog
{
    readonly HashSet<string> known = new(StringComparer.Ordinal);

    /// <summary>
    /// The problems in the order they came.
    /// </summary>
    public List<string> Lines { get; } = new();

    /// <summary>
    /// Adds a line for the debug panel alone: a fact of the shipped data, which nobody can mend. False: it is known already.
    /// </summary>
    public bool Note(string line)
    {
        if (!known.Add(line)) return false;
        Lines.Add(line);
        return true;
    }

    /// <summary>
    /// Adds a line, and to the game's log.
    /// </summary>
    public void Report(string line, RenderContext? rc)
    {
        if (Note(line)) rc?.LogProblems(line);
    }

    /// <summary>
    /// Forgets them (another map is shown).
    /// </summary>
    public void Clear()
    {
        known.Clear();
        Lines.Clear();
    }
}
