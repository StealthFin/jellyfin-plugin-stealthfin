// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Plugin.StealthFin.Configuration;
using Jellyfin.Plugin.StealthFin.Library;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

public class DeviceCheckFilmsTests
{
    private static Guid Id(int n) => Guid.Parse($"00000000-0000-0000-0000-{n:x12}");

    private static string N(int n) => Id(n).ToString("N");

    [Fact]
    public void DefaultIsEmpty()
    {
        Assert.Empty(new PluginConfiguration().DeviceCheckFilms);
        Assert.Empty(DeviceCheckFilms.Clean(new PluginConfiguration().DeviceCheckFilms));
    }

    [Fact]
    public void ListKeepsItsOrder() =>
        Assert.Equal([Id(3), Id(1), Id(2)], DeviceCheckFilms.Clean([N(3), N(1), N(2)]));

    [Fact]
    public void InvalidEntriesAreDropped() =>
        Assert.Equal([Id(1), Id(2)], DeviceCheckFilms.Clean([null, "", "  ", "nonsense", N(1), "12345", Guid.Empty.ToString("N"), N(2)]));

    [Fact]
    public void DoubleIdsAreDroppedEvenInAnotherSpelling()
    {
        var dashed = Id(1).ToString("D").ToUpperInvariant();
        Assert.Equal([Id(1), Id(2)], DeviceCheckFilms.Clean([N(1), N(2), dashed, " " + N(1) + " "]));
    }

    [Fact]
    public void AtMostThirtyAreKept()
    {
        var many = Enumerable.Range(1, 45).Select(N).ToArray();
        var clean = DeviceCheckFilms.Clean(many);
        Assert.Equal(30, DeviceCheckFilms.Most);
        Assert.Equal(30, clean.Count);
        Assert.Equal(Id(1), clean[0]);
        Assert.Equal(Id(30), clean[^1]);
    }

    [Fact]
    public void InvalidEntriesDoNotUseUpTheRoom()
    {
        var mixed = Enumerable.Range(1, 40).SelectMany(n => new[] { "bad" + n, N(n) }).ToArray();
        Assert.Equal(30, DeviceCheckFilms.Clean(mixed).Count);
    }

    [Fact]
    public void NoListIsAnEmptyList() => Assert.Empty(DeviceCheckFilms.Clean(null));

    [Fact]
    public void ChoicesKeepOnlyKnownFormatsWithAnId()
    {
        DeviceCheckChoice?[] stored =
        [
            null,
            new() { Format = "sound.AC3", Film = N(1) },
            new() { Format = "sound.AC3", Film = N(2) },
            new() { Format = "sound.NEW", Film = N(3) },
            new() { Format = "sound.DTS", Film = "nonsense" },
            new() { Format = "sound.AAC", Film = Guid.Empty.ToString("N") },
            new() { Format = " picture.H264.SDR ", Film = Id(4).ToString("D").ToUpperInvariant() },
        ];
        var choices = DeviceCheckFilms.Choices(stored);
        Assert.Equal(2, choices.Count);
        Assert.Equal(Id(1), choices[CheckFormats.PlaceOf("sound.AC3")]);
        Assert.Equal(Id(4), choices[CheckFormats.PlaceOf("picture.H264.SDR")]);
        Assert.Empty(DeviceCheckFilms.Choices(null));
    }

    [Fact]
    public void AnOldConfigurationWithoutTheListStillLoads()
    {
        var xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <HiddenLibraries><string>Musik</string></HiddenLibraries>
            </PluginConfiguration>
            """;
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(PluginConfiguration));
        using var reader = new StringReader(xml);
        var config = (PluginConfiguration)serializer.Deserialize(reader)!;
        Assert.Empty(config.DeviceCheckFilms);
        Assert.Empty(config.DeviceCheckChoices);
        Assert.True(config.DeviceCheckSearch);
    }

    [Fact]
    public void AStoredListLoads()
    {
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <DeviceCheckFilms><string>{N(2)}</string><string>{N(1)}</string></DeviceCheckFilms>
            </PluginConfiguration>
            """;
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(PluginConfiguration));
        using var reader = new StringReader(xml);
        var config = (PluginConfiguration)serializer.Deserialize(reader)!;
        Assert.Equal([N(2), N(1)], config.DeviceCheckFilms);
    }

    [Fact]
    public void ChoicesAndTheSwitchAreStored()
    {
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(PluginConfiguration));
        using var writer = new StringWriter();
        serializer.Serialize(writer, new PluginConfiguration
        {
            DeviceCheckSearch = false,
            DeviceCheckChoices = [new() { Format = "sound.AC3", Film = N(1) }],
        });
        using var reader = new StringReader(writer.ToString());
        var config = (PluginConfiguration)serializer.Deserialize(reader)!;
        Assert.False(config.DeviceCheckSearch);
        Assert.Equal(Id(1), DeviceCheckFilms.Choices(config.DeviceCheckChoices)[CheckFormats.PlaceOf("sound.AC3")]);
    }
}
