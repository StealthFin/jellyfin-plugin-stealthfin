// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;
using Jellyfin.Plugin.StealthFin.Api;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>The switch that shows libraries of the same kind as one tile in the app.</summary>
public class LibraryGroupTests
{
    private static string[] PageLines()
    {
        var assembly = typeof(Plugin).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(), n => n.EndsWith("configPage.html", StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().Split('\n');
    }

    private static int LineOf(string[] lines, string start) =>
        Array.FindIndex(lines, l => l.TrimStart().StartsWith(start, StringComparison.Ordinal));

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void TheValueAndTheLockReachUsersAsTheyAre(bool locked, bool value)
    {
        var settings = JsonNode.Parse(
            "{\"libraryGroup\":{\"locked\":" + (locked ? "true" : "false") + ",\"value\":" + (value ? "true" : "false") + "}}")!.AsObject();
        StealthFinController.Redact(settings);

        Assert.Equal(locked, settings["libraryGroup"]!["locked"]!.GetValue<bool>());
        Assert.Equal(value, settings["libraryGroup"]!["value"]!.GetValue<bool>());
    }

    [Fact]
    public void TheFormOffersItAsASwitchInTheGroupOfTheOtherLibrarySettingsAndCanFixIt()
    {
        var lines = PageLines();
        var look = LineOf(lines, "{\"id\":\"look\"");
        var hidden = LineOf(lines, "\"hiddenlibs\"");
        var group = LineOf(lines, "[\"libraryGroup\"");
        var play = LineOf(lines, "\"playlibs\"");
        var theme = LineOf(lines, "{\"id\":\"theme\"");
        Assert.True(look >= 0 && look < hidden && hidden < group && group < play && play < theme, "same group and order as in the app");
        Assert.Contains("\"bool\"", lines[group]);
        Assert.Contains("Gleiche Arten zusammenfassen", lines[group]);
        // A line that ends in `, true]` would make the setting always fixed.
        Assert.DoesNotMatch(@", true\],?\s*$", lines[group]);
    }
}
