// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;
using Jellyfin.Plugin.StealthFin.Api;
using Jellyfin.Plugin.StealthFin.Configuration;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

public class LibraryPlayHiddenTests
{
    [Fact]
    public void DefaultIsEmpty()
    {
        Assert.Empty(new PluginConfiguration().LibraryPlayHidden);
    }

    [Fact]
    public void ListIsTrimmedDistinctAndLocked()
    {
        var settings = new JsonObject();
        StealthFinController.AddList(settings, "libraryPlayHidden", ["Musik", " musik ", "", "  ", "Konzerte"], true);

        var node = settings["libraryPlayHidden"]!.AsObject();
        Assert.True(node["locked"]!.GetValue<bool>());
        Assert.Equal(["Musik", "Konzerte"], node["value"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void ListMayBeADefault()
    {
        var settings = new JsonObject();
        StealthFinController.AddList(settings, "libraryPlayHidden", ["Musik"], false);
        Assert.False(settings["libraryPlayHidden"]!["locked"]!.GetValue<bool>());
    }

    [Fact]
    public void ListsAreLockedUnlessSetOtherwise()
    {
        var config = new PluginConfiguration();
        Assert.True(config.HomeExcludedLibrariesLocked);
        Assert.True(config.LibraryPlayHiddenLocked);
    }

    [Fact]
    public void EmptyListIsLeftOut()
    {
        foreach (var items in new string[]?[] { null, [], ["", " "] })
        {
            var settings = new JsonObject();
            StealthFinController.AddList(settings, "libraryPlayHidden", items, true);
            Assert.False(settings.ContainsKey("libraryPlayHidden"));
        }
    }
}
