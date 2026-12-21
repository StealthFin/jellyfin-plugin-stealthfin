// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using System.Xml.Serialization;
using Jellyfin.Plugin.StealthFin.Configuration;
using Jellyfin.Plugin.StealthFin.Store;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>What older versions stored still loads after settings and routes were taken out.</summary>
public class OldDataTests
{
    [Fact]
    public void OldAccountFileWithChoicesAndArrivedTitlesLoads()
    {
        const string old = """
            {"devices":[{"deviceId":"d1","token":"t1","language":"de","channels":1,"categories":1,"updated":"2026-01-01T00:00:00Z"}],
             "choices":{"events":{"itemAdded":false},"mutedLibraries":["a"],"follow":{"favorites":false,"started":true},"mutedShows":["b"],"pause":{"until":null}},
             "awaited":[{"mediaType":"movie","tmdbId":603,"title":"Test","addedAt":"2026-01-01T00:00:00Z","arrived":true,"arrivedItemId":"x"}],
             "settings":{"subtitleScale":"150"}}
            """;

        var data = JsonSerializer.Deserialize<UserData>(old)!;

        Assert.Single(data.Settings);
    }

    [Fact]
    public void OldPluginConfigurationWithOldSettingsLoads()
    {
        const string old = """
            <?xml version="1.0" encoding="utf-8"?>
            <PluginConfiguration>
              <SettingsJson>{"skipIntro":{"locked":true,"value":"auto"},"detailPreviewImageEnabled":{"locked":false,"value":false}}</SettingsJson>
              <HomeExcludedLibraries><string>Musik</string></HomeExcludedLibraries>
              <FirebaseServiceAccountJson>{}</FirebaseServiceAccountJson>
              <FcmBaseUrl>http://x</FcmBaseUrl>
              <NewItemDelaySeconds>5</NewItemDelaySeconds>
              <LanguageFavorites><string>ger</string></LanguageFavorites>
              <SomethingTakenOut>1</SomethingTakenOut>
            </PluginConfiguration>
            """;

        using var reader = new StringReader(old);
        var config = (PluginConfiguration)new XmlSerializer(typeof(PluginConfiguration)).Deserialize(reader)!;

        Assert.Contains("skipIntro", config.SettingsJson);
        Assert.Equal(["Musik"], config.HomeExcludedLibraries);
    }

    [Fact]
    public void FreshInstallSendsNoSettingsOfItsOwn()
    {
        Assert.Equal(string.Empty, new PluginConfiguration().SettingsJson);
    }
}
