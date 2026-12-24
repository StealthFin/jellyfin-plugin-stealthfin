// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;
using Jellyfin.Plugin.StealthFin.Api;
using Jellyfin.Plugin.StealthFin.Configuration;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>The kind of home row «upcoming»: the next episode of each series that has not come out yet.</summary>
public class UpcomingRowTests
{
    private static readonly IReadOnlyList<(string Id, string Name, string Type)> NoLibraries = [];

    private static string Page()
    {
        var assembly = typeof(Plugin).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(), n => n.EndsWith("configPage.html", StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    [Fact]
    public void TheRowGoesToTheAppAsASectionWithoutAnything()
    {
        var rows = new[]
        {
            new HomeRow { Title = "Als Nächstes", Kind = "nextUp", Orientation = "horizontal" },
            new HomeRow { Title = "Kommende Folgen", Kind = "upcoming", Orientation = "horizontal", Limit = 7 },
        };

        var sections = StealthFinController.HomeSections(rows, NoLibraries);

        Assert.Equal(2, sections.Count);
        var upcoming = sections[1]!.AsObject();
        Assert.Equal("Kommende Folgen", upcoming["title"]!.GetValue<string>());
        Assert.Equal("horizontal", upcoming["orientation"]!.GetValue<string>());
        Assert.True(upcoming["upcoming"] is JsonObject { Count: 0 }, "the app decides how many");
        Assert.Null(upcoming["items"]);
    }

    [Fact]
    public void TheKindIsReadWhateverTheCase()
    {
        var sections = StealthFinController.HomeSections([new HomeRow { Kind = " Upcoming " }], NoLibraries);

        Assert.NotNull(sections[0]!["upcoming"]);
    }

    [Fact]
    public void TheDefaultRowsAndStoredRowsStayAsTheyAre()
    {
        Assert.DoesNotContain(HomeRow.Defaults(), row => row.Kind == "upcoming");
        var sections = StealthFinController.HomeSections(HomeRow.Defaults(), NoLibraries);
        Assert.All(sections, section => Assert.Null(section!["upcoming"]));
        // A list stored before has no such row, and the new field changes nothing in it.
        Assert.Equal("items", new HomeRow().Kind);
    }

    [Fact]
    public void TheFormOffersTheKindAndHasNoLimitForIt()
    {
        var page = Page();

        Assert.Contains("['upcoming', 'home_rows.kind.upcoming']", page);
        Assert.Contains("r.Kind === 'upcoming' ? ''", page);
    }

    [Fact]
    public void AnOlderAppSkipsTheSectionItDoesNotKnow()
    {
        // The app reads a section by the key of its kind and leaves one out that has none it knows. The section
        // carries its kind as the only key besides title and orientation, so there is nothing else to trip over.
        var sections = StealthFinController.HomeSections([new HomeRow { Title = "x", Kind = "upcoming" }], NoLibraries);

        var keys = sections[0]!.AsObject().Select(pair => pair.Key).Order().ToArray();
        Assert.Equal(["orientation", "title", "upcoming"], keys);
    }
}
