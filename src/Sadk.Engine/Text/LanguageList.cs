using System.Globalization;

namespace Sadk.Engine.Text;

/// <summary>
/// How a list of the texts' languages shows each of them (the options panel's combo box, the engine's options screen): by its own
/// name and code, and as partial when it lacks something of the installation's language, which then shows or sounds instead
/// (docs/remake/assets.md §8).
/// </summary>
public static class LanguageList
{
    /// <summary>
    /// The language's name in its own table (<c>!engine.language.name</c>), else its code.
    /// </summary>
    public static string NameOf(TextService text, string code) =>
        text.GameTable(code).TryGetValue("!engine.language.name", out var name) && name.Length > 0 ? name : code;

    /// <summary>
    /// The list's entry: <c>Deutsch (de)</c>, a partial language's <c>English (en), partial</c> in the player's language
    /// (<c>!engine.language.partial</c>).
    /// </summary>
    public static string Entry(TextService text, string code)
    {
        var name = NameOf(text, code);
        var entry = name == code ? code : $"{name} ({code})";
        return text.Coverage(code).Partial ? Format(text, "!engine.language.partial", entry) : entry;
    }

    /// <summary>
    /// What a partial language lacks, in the player's language: how many texts, and the voices; empty for a complete one.
    /// </summary>
    public static string Lacks(TextService text, string code)
    {
        var coverage = text.Coverage(code);
        var other = NameOf(text, text.BaseLanguage);
        var parts = new List<string>();
        if (coverage.Missing > 0) parts.Add(Format(text, "!engine.language.partial.texts", coverage.Missing, coverage.Texts, other));
        if (!coverage.Voices) parts.Add(Format(text, "!engine.language.partial.voices", other));
        return string.Join("\n", parts);
    }

    /// <summary>
    /// Who translated the original's texts into the language (<c>!engine.language.credit</c> in its own table); empty without one.
    /// </summary>
    public static string Credit(TextService text, string code) => text.GameTable(code).GetValueOrDefault("!engine.language.credit") ?? "";

    /// <summary>
    /// The language's tip: what it lacks, then its translator; empty when there is nothing to say.
    /// </summary>
    public static string Tip(TextService text, string code) =>
        string.Join("\n", new[] { Lacks(text, code), Credit(text, code) }.Where(t => t.Length > 0));

    static string Format(TextService text, string key, params object[] values) => string.Format(CultureInfo.InvariantCulture, text.Fetch(key), values);
}
