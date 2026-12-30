using System.Text.RegularExpressions;

namespace Sadk.Formats.Resources;

/// <summary>
/// Whether one of Godot's text resources (<c>.tres</c>, <c>.tscn</c>) can run code when it is loaded. Godot instantiates a
/// script a resource embeds or names, so a theme file with a <c>GDScript</c> sub-resource runs its <c>_init</c> on load. A
/// file from a layer whose author the player was not asked about (<c>VfsLayer.Scripts</c>: a map's or a host's data-only mod)
/// is therefore refused when <see cref="Find"/> names something. The test errs on the side of refusing: a data file has no
/// use for any of it.
/// </summary>
public static partial class TextResourceScripts
{
    // a script class by name, anywhere: a type="…" of a tag, or an inline Object(GDScript, …) value
    [GeneratedRegex(@"\b(GDScript|CSharpScript|ScriptExtension)\b|\btype\s*=\s*""[A-Za-z0-9_]*Script""")]
    private static partial Regex ScriptType();

    // a script property of a resource or node, or of an inline object
    [GeneratedRegex(@"^\s*script\s*=|""script(/source)?""\s*:", RegexOptions.Multiline)]
    private static partial Regex ScriptProperty();

    [GeneratedRegex(@"^\s*\[ext_resource\b[^\]\n]*?\bpath=""([^""]*)""", RegexOptions.Multiline)]
    private static partial Regex ExtResourcePath();

    /// <summary>
    /// What in the text can run code or reach a file outside the game's file systems; null for a plain data resource. Called
    /// on the text after <see cref="TextResourcePaths.MakeAbsolute"/>, so every external path carries a scheme: only
    /// <c>vfs://</c> (read through the same loader, so tested in its turn) and <c>res://</c> (the game's own files) pass.
    /// </summary>
    public static string? Find(string text)
    {
        if (ScriptType().Match(text) is { Success: true } type) return $"it holds a script ({type.Value.Trim()})";
        if (ScriptProperty().IsMatch(text)) return "it sets a script property";
        foreach (Match m in ExtResourcePath().Matches(text))
        {
            var path = m.Groups[1].Value;
            if (!path.StartsWith("vfs://", StringComparison.Ordinal) && !path.StartsWith("res://", StringComparison.Ordinal))
                return $"it names a file outside the game's file systems ({path})";
        }
        return null;
    }
}
