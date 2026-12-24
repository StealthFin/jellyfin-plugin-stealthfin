// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;
using Jellyfin.Plugin.StealthFin.Api;
using Jellyfin.Plugin.StealthFin.Configuration;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

public class HiddenLibrariesTests
{
    [Fact]
    public void DefaultIsEmptyAndLocked()
    {
        var config = new PluginConfiguration();
        Assert.Empty(config.HiddenLibraries);
        Assert.True(config.HiddenLibrariesLocked);
    }

    [Fact]
    public void ListIsServedUnderItsKeyTrimmedAndDistinct()
    {
        var settings = new JsonObject();
        StealthFinController.AddList(settings, "hiddenLibraries", ["Musik", " musik ", "", "Konzerte"], true);

        var node = settings["hiddenLibraries"]!.AsObject();
        Assert.True(node["locked"]!.GetValue<bool>());
        Assert.Equal(["Musik", "Konzerte"], node["value"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void ListMayBeADefault()
    {
        var settings = new JsonObject();
        StealthFinController.AddList(settings, "hiddenLibraries", ["Musik"], false);
        Assert.False(settings["hiddenLibraries"]!["locked"]!.GetValue<bool>());
    }

    [Fact]
    public void EmptyListIsLeftOut()
    {
        foreach (var items in new string[]?[] { null, [], ["", " "] })
        {
            var settings = new JsonObject();
            StealthFinController.AddList(settings, "hiddenLibraries", items, true);
            Assert.False(settings.ContainsKey("hiddenLibraries"));
        }
    }

    [Fact]
    public void AnOldConfigurationWithoutTheListStillLoads()
    {
        var xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <HomeExcludedLibraries><string>Musik</string></HomeExcludedLibraries>
            </PluginConfiguration>
            """;
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(PluginConfiguration));
        using var reader = new StringReader(xml);
        var config = (PluginConfiguration)serializer.Deserialize(reader)!;
        Assert.Empty(config.HiddenLibraries);
        Assert.True(config.HiddenLibrariesLocked);
    }
}
