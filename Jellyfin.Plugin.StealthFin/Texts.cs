// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.StealthFin;

/// <summary>
/// The texts that the server itself shows, from <c>strings/&lt;language&gt;.csv</c>. The settings page has the same
/// files in it and looks them up on its own.
/// </summary>
internal static partial class Texts
{
    /// <summary>The language of a text that another one does not have.</summary>
    internal const string BaseLanguage = "de";

    private static readonly Lazy<Dictionary<string, Dictionary<string, string>>> Languages = new(Load);

    /// <summary>
    /// The text in <paramref name="language"/> (such as <c>pt-BR</c>), else in the same language without its region,
    /// else in German, else the ID.
    /// </summary>
    public static string Get(string id, string? language) => Get(id, language, Languages.Value);

    internal static string Get(string id, string? language, Dictionary<string, Dictionary<string, string>> languages)
    {
        string[] order = [language ?? BaseLanguage, (language ?? BaseLanguage).Split('-')[0], BaseLanguage];
        foreach (var name in order)
        {
            if (languages.TryGetValue(name, out var texts) && texts.TryGetValue(id, out var text) && text.Length > 0)
            {
                return text;
            }
        }

        return id;
    }

    /// <summary>The texts of a language file by ID; a plural form has its category behind the ID (<c>#one</c>).</summary>
    internal static Dictionary<string, string> Parse(string csv)
    {
        var texts = new Dictionary<string, string>();
        foreach (Match line in Line().Matches(csv.Replace("\r", string.Empty)))
        {
            texts[line.Groups[1].Value] = line.Groups[2].Success
                ? line.Groups[2].Value.Replace("\"\"", "\"")
                : line.Groups[3].Value;
        }

        return texts;
    }

    private static Dictionary<string, Dictionary<string, string>> Load()
    {
        const string Folder = "strings/";
        const string Extension = ".csv";
        var assembly = typeof(Texts).Assembly;
        var languages = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Folder, StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            languages[name[Folder.Length..^Extension.Length]] = Parse(reader.ReadToEnd());
        }

        return languages;
    }

    /// <summary>ID, comma, text, in quotes where needed. Same rule as in the page.</summary>
    [GeneratedRegex("^([^,\\n]+),(?:\"((?:[^\"]|\"\")*)\"|([^\\n]*))$", RegexOptions.Multiline)]
    private static partial Regex Line();
}
