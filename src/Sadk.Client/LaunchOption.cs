using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// The launch options after Godot's separator (<c>-- --name</c>, <c>-- --name=value</c>).
/// </summary>
internal static class LaunchOption
{
    /// <summary>
    /// Whether the option stands alone on the command line.
    /// </summary>
    public static bool Has(string name) => OS.GetCmdlineUserArgs().Contains(name);

    /// <summary>
    /// The value after the option's equals sign, empty for one without a value; null without the option.
    /// </summary>
    public static string? Value(string name)
    {
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            if (a == name) return "";
            if (a.StartsWith(name, StringComparison.Ordinal) && a.Length > name.Length && a[name.Length] == '=') return a[(name.Length + 1)..];
        }
        return null;
    }
}
