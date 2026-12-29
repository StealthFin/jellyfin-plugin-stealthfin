// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>The files in strings/ and the places that use their texts, by the same rules as in the app.</summary>
public class TextsTests
{
    private const string Project = "Jellyfin.Plugin.StealthFin";
    private const string PageFile = Project + "/Configuration/configPage.html";
    private const string Id = @"[a-z][a-z0-9]*(?:_[a-z0-9]+)*(?:\.[a-z0-9]+(?:_[a-z0-9]+)*)+";

    /// <summary>Names of settings that look like the ID of a text.</summary>
    private static readonly string[] SettingKeys = ["seerr.enabled", "seerr.moderation"];

    /// <summary>Words with a capital letter in the script of the page that nobody sees: stored values and names of fields.</summary>
    private static readonly string[] Values =
    [
        "Always", "Ascending", "Audio", "Default", "Descending", "Enter", "Episode", "Filter", "Kind", "Limit", "Locked", "Movie",
        "Items", "None", "Orientation", "Plugins", "Random", "Series", "Smart", "Video",
    ];

    private static readonly string[] Categories = ["zero", "one", "two", "few", "many", "other"];

    [Fact]
    public void EveryTextHasAContextAndNoContextIsLeftOver()
    {
        var ids = Ids(Language("de")).ToHashSet();
        var contexts = Contexts();
        Check(ids.Except(contexts.Keys).Select(id => $"{id} has no entry in context.csv")
            .Concat(contexts.Keys.Except(ids).Select(id => $"{id} is in context.csv but not in de.csv")));
    }

    [Fact]
    public void EveryContextExplainsItsText()
    {
        var errors = new List<string>();
        foreach (var (id, context) in Contexts())
        {
            if (!Regex.IsMatch(id, $"^{Id}$"))
            {
                errors.Add($"'{id}' is not an ID such as home.continue");
            }

            if (string.IsNullOrWhiteSpace(context.Text) || string.IsNullOrWhiteSpace(context.Location) || context.MaxLength <= 0)
            {
                errors.Add($"{id} needs a context, a location and a max_length");
            }

            if (Regex.IsMatch(context.Text, @"\b(as|see) above\b", RegexOptions.IgnoreCase))
            {
                errors.Add($"{id} refers to a place above: name the ID");
            }

            errors.AddRange(context.Placeholders
                .Where(p => !Regex.IsMatch(context.Text, $@"\b{p.Name}\b") || p.Type is not ("int" or "string"))
                .Select(p => $"{id}: the placeholder {p.Name} is not explained in the context or is neither int nor string"));
        }

        Check(errors);
    }

    [Fact]
    public void EveryLanguageKeepsTheRules()
    {
        var contexts = Contexts();
        var german = Language("de");
        var errors = new List<string>();
        foreach (var language in Languages())
        {
            var isGerman = language == "de";
            if (!Regex.IsMatch(language, "^[a-z]{2,3}(-[A-Z][a-z]{3})?(-[A-Z]{2})?$"))
            {
                errors.Add($"strings/{language}.csv: '{language}' is not a language tag such as fr or pt-BR");
            }

            var texts = Language(language);
            errors.AddRange(Ids(texts).Except(Ids(german)).Select(id => $"{language}: {id} is not in de.csv"));
            foreach (var (key, text) in texts)
            {
                var id = key.Split('#')[0];
                var category = key.Contains('#') ? key.Split('#')[1] : null;
                if (!contexts.TryGetValue(id, out var context) || (text.Length == 0 && !isGerman))
                {
                    continue; // reported above, or not translated yet: the German text is used
                }

                void Error(string message) => errors.Add($"{language}: {key} {message}");

                if (text.Length == 0 || text != text.Trim())
                {
                    Error("is empty or has white space around it");
                }

                if (isGerman && text.Contains('\u00DF'))
                {
                    Error("has a sharp s, write ss");
                }

                if (isGerman && text.Length > context.MaxLength)
                {
                    Error($"has {text.Length} characters, allowed are {context.MaxLength}");
                }

                var known = context.Placeholders.Select(p => p.Name).ToHashSet();
                var found = Regex.Matches(text, @"\{([a-z][A-Za-z0-9]*)\}").Select(m => m.Groups[1].Value).ToHashSet();
                // Only the number that chooses the plural form may be missing.
                if (!found.IsSubsetOf(known) || known.Except(found).Any(name => category is null || name != "count"))
                {
                    Error($"has the placeholders [{string.Join(", ", found)}], context.csv says [{string.Join(", ", known)}]");
                }

                if (Regex.Replace(text, @"\{[a-z][A-Za-z0-9]*\}", string.Empty).IndexOfAny(['{', '}']) >= 0)
                {
                    Error("has a brace that belongs to no placeholder");
                }

                if (category is null)
                {
                    var number = context.Placeholders.Any(p => p.Type == "int");
                    if (number != Regex.IsMatch(context.Text, @"\bNo plural: \S"))
                    {
                        Error("has a number without plural forms: add them, or write «No plural:» and the reason into its context (only there)");
                    }

                    if (Ids(german.Where(t => t.Key.Contains('#'))).Contains(id))
                    {
                        Error("needs plural forms, as in German");
                    }

                    continue;
                }

                if (!Categories.Contains(category))
                {
                    Error("is not a plural form such as #one or #other");
                }

                if (context.Placeholders.FirstOrDefault() != ("count", "int"))
                {
                    Error("has plural forms, so its first placeholder must be count:int");
                }

                if (category is not ("zero" or "one" or "two") && !found.Contains("count") && !Regex.IsMatch(context.Text, @"\bNo number: \S"))
                {
                    Error("does not show {count}: do so, or write «No number:» and the reason into its context");
                }

                foreach (var needed in isGerman ? new[] { "one", "other" } : new[] { "other" })
                {
                    if (!texts.ContainsKey($"{id}#{needed}"))
                    {
                        Error($"has no counterpart {id}#{needed}");
                    }
                }

                if (german.ContainsKey(id) || texts.ContainsKey(id))
                {
                    Error("exists with and without plural forms");
                }
            }
        }

        Check(errors.Distinct());
    }

    [Fact]
    public void EveryTextIsUsedAndEveryUsedTextExists()
    {
        var ids = Ids(Language("de")).ToHashSet();
        var used = UsesInPage().Select(use => use.Groups[2].Value).Concat(UsesInServer()).ToHashSet();
        Check(used.Except(ids).Select(id => $"{id} is used but not in de.csv")
            .Concat(ids.Except(used).Select(id => $"{id} is used nowhere")));
    }

    [Fact]
    public void EveryPlaceholderIsFilled()
    {
        var page = Page();
        var contexts = Contexts();
        var errors = UsesInServer().Where(id => contexts.TryGetValue(id, out var context) && context.Placeholders.Length > 0)
            .Select(id => $"{id}: the server fills no placeholders").ToList();
        foreach (var use in UsesInPage())
        {
            var id = use.Groups[2].Value;
            if (!contexts.TryGetValue(id, out var context))
            {
                continue; // reported above
            }

            // In the markup elements with data-p stand in for the placeholders, in the script an object follows the ID.
            var filled = page[..use.Index].EndsWith("data-t=", StringComparison.Ordinal)
                ? Regex.Matches(
                    Regex.Match(page[page.LastIndexOf('<', use.Index)..], @"^<(\w+)[^>]*>(.*?)</\1>", RegexOptions.Singleline).Groups[2].Value,
                    "data-p=\"(\\w+)\"")
                : Regex.Matches(
                    Regex.Match(page[(use.Index + use.Length)..], @"^\s*,\s*\{([^{}]*)\}").Groups[1].Value,
                    "(\\w+)\"?\\s*:");
            var names = filled.Select(m => m.Groups[1].Value).ToHashSet();
            if (!names.SetEquals(context.Placeholders.Select(p => p.Name)))
            {
                errors.Add($"{id} is filled with [{string.Join(", ", names)}], context.csv says [{string.Join(", ", context.Placeholders.Select(p => p.Name))}]");
            }
        }

        Check(errors);
    }

    [Fact]
    public void ThePageHasNoVisibleTextOfItsOwn()
    {
        var page = Page();
        var errors = new List<string>();

        var markup = Regex.Replace(page, @"<(style|script|code)\b.*?</\1>", string.Empty, RegexOptions.Singleline);
        errors.AddRange(Regex.Matches(markup, ">([^<]*)").Select(m => m.Groups[1].Value.Trim()).Where(text => text.Length > 0 && text != "StealthFin"));

        var script = Regex.Match(page, "<script[^>]*>(.*?)</script>", RegexOptions.Singleline).Groups[1].Value;
        // Regular expressions may hold a single quote mark, which would look like the start of a string.
        script = Regex.Replace(script, @"(?<=[(,|=!]\s*)/(?![/*])(?:\\.|\[(?:\\.|[^\]\\\n])*\]|[^/\\\n])+/[a-z]*", "0");
        var strings = Regex.Matches(script, @"'((?:[^'\\\n]|\\.)*)'|""((?:[^""\\\n]|\\.)*)""")
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        errors.AddRange(strings.Where(IsVisibleText));

        errors.AddRange(Regex.Matches(page, "\\b(?:title|alt|placeholder|aria-label)=\"[^\"'<>]*\\p{L}[^\"'<>]*\"").Select(m => m.Value));
        Check(errors.Select(text => $"a visible text without an ID, or a new value for the list {nameof(Values)}: {text}"));
    }

    /// <summary>Whether a string of the script, which may be a piece of markup, holds words for people.</summary>
    private static bool IsVisibleText(string text)
    {
        if (Regex.IsMatch(text, "[äöüÄÖÜ\u00DF«»„“]"))
        {
            return true;
        }

        if (Regex.IsMatch(text, @"^[.#\[]"))
        {
            return false; // a selector
        }

        if (text.IndexOfAny(['<', '>']) >= 0)
        {
            // What is left without the tags, of which the first and the last may be cut off.
            return Regex.IsMatch(Regex.Replace(Regex.Replace(text, "^[^<>]*>", string.Empty), "<[^>]*>?", string.Empty), @"\p{L}");
        }

        if (text.Contains('"'))
        {
            return false; // a piece of a tag
        }

        return Regex.IsMatch(text, @"\p{L}{2,}\S*\s+\S*\p{L}{2,}")
            || (Regex.IsMatch(text, @"^\s*\p{Lu}\p{Ll}+\W*$") && !Values.Contains(text));
    }

    [Fact]
    public void NothingHasASharpS()
    {
        Check(ServerFiles().Concat([PageFile, "strings/de.csv", "strings/context.csv"])
            .Where(file => Read(file).Contains('\u00DF')).Select(file => $"{file} has a sharp s, write ss"));
    }

    [Fact]
    public void TheBuildPutsAllLanguagesIntoThePluginAndIntoItsPage()
    {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("Jellyfin.Plugin.StealthFin.Configuration.configPage.html")!;
        using var reader = new StreamReader(stream);
        var page = reader.ReadToEnd();
        Assert.DoesNotContain("/*TEXTS*/", page);
        var texts = page.Split("var FILES = {")[1].Split("\n")[0];
        Assert.EndsWith("};", texts);
        Assert.DoesNotContain("<", texts);
        foreach (var language in Languages())
        {
            Assert.Contains($"\"{language}\":\"id,text\\n", page);
            Assert.NotNull(typeof(Plugin).Assembly.GetManifestResourceInfo($"strings/{language}.csv"));
        }
    }

    [Fact]
    public void TheServerFindsATextInItsLanguageElseInGermanElseItsId()
    {
        var german = Language("de")["prerender.task"];
        Assert.Equal(german, Texts.Get("prerender.task", "de"));
        Assert.Equal(german, Texts.Get("prerender.task", "de-CH"));
        Assert.Equal(german, Texts.Get("prerender.task", "xx-XX"));
        Assert.Equal(german, Texts.Get("prerender.task", null));
        Assert.Equal("no.such_text", Texts.Get("no.such_text", "de"));

        var languages = new Dictionary<string, Dictionary<string, string>>
        {
            ["de"] = new() { ["a"] = "a de", ["b"] = "b de", ["c"] = "c de" },
            ["pt"] = new() { ["a"] = "a pt", ["b"] = "b pt" },
            ["pt-BR"] = new() { ["a"] = "a br" },
        };
        Assert.Equal(["a br", "b pt", "c de", "d"], new[] { "a", "b", "c", "d" }.Select(id => Texts.Get(id, "pt-BR", languages)));
        Assert.Equal("a pt", Texts.Get("a", "pt-PT", languages));
    }

    [Fact]
    public void TheServerReadsAFileAsItIsWritten()
    {
        Assert.Equal(Language("de"), Texts.Parse(Read("strings/de.csv")).Where(t => t.Key != "id").ToDictionary());
        var texts = Texts.Parse("id,text\r\na.b,\"One, \"\"two\"\"\nthree\"\nc.d#one,{count} x\n");
        Assert.Equal("One, \"two\"\nthree", texts["a.b"]);
        Assert.Equal("{count} x", texts["c.d#one"]);
    }

    private sealed record Context(string Text, string Location, int MaxLength, (string Name, string Type)[] Placeholders);

    private static void Check(IEnumerable<string> errors) => Assert.True(!errors.Any(), string.Join('\n', errors));

    /// <summary>A file of the repository, by its path from there.</summary>
    private static string Read(string file) => File.ReadAllText(Path.Combine(Root(), file)).Replace("\r", string.Empty);

    private static string Root() =>
        typeof(TextsTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "Repository").Value!;

    private static string[] Languages() =>
        Directory.GetFiles(Path.Combine(Root(), "strings"), "*.csv").Select(f => Path.GetFileNameWithoutExtension(f)!).Where(name => name != "context").ToArray();

    private static Dictionary<string, string> Language(string language) =>
        Rows($"strings/{language}.csv", "id,text").ToDictionary(cells => cells[0], cells => cells[1]);

    private static Dictionary<string, Context> Contexts() =>
        Rows("strings/context.csv", "id,context,location,max_length,placeholders").ToDictionary(cells => cells[0], cells => new Context(
            cells[1],
            cells[2],
            int.TryParse(cells[3], CultureInfo.InvariantCulture, out var length) ? length : 0,
            cells[4].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => (p.Split(':')[0], p.Split(':')[^1])).ToArray()));

    private static IEnumerable<string> Ids(IEnumerable<KeyValuePair<string, string>> texts) => texts.Select(t => t.Key.Split('#')[0]).Distinct();

    /// <summary>The lines of a CSV file below its header, without the quotes. Fails for a line that is not as the header says.</summary>
    private static List<string[]> Rows(string file, string header)
    {
        var csv = Read(file);
        const string Cell = "(\"(?:[^\"]|\"\")*\"|[^\",\\n]*)";
        var line = new Regex($"^{string.Join(",", header.Split(',').Select(_ => Cell))}$", RegexOptions.Multiline);
        var rest = line.Replace(csv, string.Empty).Trim('\n');
        Assert.True(rest.Length == 0, $"{file}: not a line with {header}: {rest}");
        var rows = line.Matches(csv).Select(m => m.Groups.Cast<Group>().Skip(1)
            .Select(g => g.Value.StartsWith('"') ? g.Value[1..^1].Replace("\"\"", "\"") : g.Value).ToArray()).ToList();
        Assert.Equal(header, string.Join(',', rows[0]));
        Check(rows.GroupBy(cells => cells[0]).Where(same => same.Count() > 1).Select(same => $"{file}: {same.Key} is there twice"));
        return rows.Skip(1).ToList();
    }

    /// <summary>The page as it is in the repository, without its comments.</summary>
    private static string Page() =>
        Regex.Replace(Regex.Replace(Read(PageFile), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline), @"(?<=^|\s)//.*$", string.Empty, RegexOptions.Multiline);

    /// <summary>Every place of the page that names a text, in the markup and in the script.</summary>
    private static IEnumerable<Match> UsesInPage() =>
        Regex.Matches(Page(), $@"(['""])({Id})\1").Where(m => !SettingKeys.Contains(m.Groups[2].Value));

    private static IEnumerable<string> UsesInServer() =>
        ServerFiles().SelectMany(file => Regex.Matches(Read(file), @"Texts\.Get\(\s*""([^""]*)""")).Select(m => m.Groups[1].Value);

    /// <summary>The C# files of the plugin.</summary>
    private static IEnumerable<string> ServerFiles() =>
        Directory.GetFiles(Path.Combine(Root(), Project), "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Root(), file).Replace('\\', '/'))
            .Where(file => !file.StartsWith($"{Project}/obj/", StringComparison.Ordinal) && !file.StartsWith($"{Project}/bin/", StringComparison.Ordinal));
}
