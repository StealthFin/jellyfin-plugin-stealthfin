// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Plugin.StealthFin.Api;
using Jellyfin.Plugin.StealthFin.Configuration;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>A row without a title is stored without one, and goes out with the words by which the app knows it.</summary>
public class HomeRowTitlesTests
{
    private static readonly IReadOnlyList<(string Id, string Name, string Type)> Libraries =
        [("1", "Filme", "movies"), ("2", "Serien", "tvshows"), ("3", "Musik", "music")];

    private static string?[] TitlesOf(params HomeRow[] rows) =>
        StealthFinController.HomeSections(rows, Libraries).Select(section => section!["title"]?.GetValue<string>()).ToArray();

    [Fact]
    public void TheDefaultRowsAreStoredWithoutTitlesAndGoOutAsBefore()
    {
        Assert.All(HomeRow.Defaults(), row => Assert.Equal(string.Empty, row.Title));
        string?[] before =
        [
            "Weiterschauen", "Als Nächstes", "Kürzlich erschienen in Filme", "Kürzlich erschienen in Serien",
            "Neueste in Filme", "Neueste in Serien", "Bibliotheken",
        ];
        Assert.Equal(before, TitlesOf(HomeRow.Defaults()));
    }

    [Fact]
    public void ATitleOfTheAdministratorOrOfAnOlderListGoesOutAsItIs()
    {
        string?[] own = ["Heute Abend", "Continue Watching", "Frisch: Filme"];
        Assert.Equal(
            own,
            TitlesOf(
                new HomeRow { Title = " Heute Abend ", Kind = "nextUp" },
                new HomeRow { Title = "Continue Watching", Filter = "IsResumable" },
                new HomeRow { Title = "Frisch: {library}", Kind = "latest", LibraryType = "movies" }));
    }

    [Fact]
    public void ARowThatTheAppHasNoNameForGoesOutWithoutOne()
    {
        string?[] none = [null, null, null, string.Empty];
        Assert.Equal(
            none,
            TitlesOf(
                new HomeRow { SortBy = "Random" },
                new HomeRow { Filter = "IsResumable", LibraryId = "1" },
                new HomeRow { Kind = "latest", LibraryId = "1" },
                new HomeRow { LibraryType = "movies", ReleasedOnly = true, SortBy = "PremiereDate", SortOrder = "Ascending" }));
    }
}
