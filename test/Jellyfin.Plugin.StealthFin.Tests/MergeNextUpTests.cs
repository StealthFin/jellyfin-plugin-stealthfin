// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.StealthFin.Api;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>One row or two for what was begun and the next episodes, and the version on the settings page.</summary>
public class MergeNextUpTests
{
    private static string Page()
    {
        var assembly = typeof(Plugin).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(), n => n.EndsWith("configPage.html", StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheValueAndTheLockReachUsersAsTheyAre(bool locked)
    {
        var settings = JsonNode.Parse("{\"mergeNextUp\":{\"locked\":" + (locked ? "true" : "false") + ",\"value\":false}}")!.AsObject();
        StealthFinController.Redact(settings);

        Assert.Equal(locked, settings["mergeNextUp"]!["locked"]!.GetValue<bool>());
        Assert.False(settings["mergeNextUp"]!["value"]!.GetValue<bool>());
    }

    [Fact]
    public void TheFormOffersItAsASwitchBeforeHidingWatchedTitlesAndCanFixIt()
    {
        var lines = Page().Split('\n');
        var merge = Array.FindIndex(lines, l => l.TrimStart().StartsWith("[\"mergeNextUp\"", StringComparison.Ordinal));
        var hide = Array.FindIndex(lines, l => l.TrimStart().StartsWith("[\"homeHideWatched\"", StringComparison.Ordinal));
        Assert.True(merge >= 0 && merge < hide, "same place and order as in the app");
        Assert.Contains("\"bool\"", lines[merge]);
        Assert.Contains("Weiterschauen und Als Nächstes in einer Reihe", lines[merge]);
        Assert.DoesNotMatch(@", true\],?\s*$", lines[merge]);
    }

    [Fact]
    public void TheVersionComesFromThePluginListAndIsNotInTheHtml()
    {
        var page = Page();
        Assert.Contains("id=\"SfVersion\"", page);
        Assert.Contains("ApiClient.getUrl('Plugins')", page);
        Assert.DoesNotContain(typeof(Plugin).Assembly.GetName().Version!.ToString(), page);
    }
}
