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
    public void NoListIsAnEmptyList()
    {
        Assert.Empty(DeviceCheckFilms.Clean(null));
        Assert.Empty(DeviceCheckFilms.Visible(null, _ => true));
    }

    [Fact]
    public void AnswerIsThirtyTwoHexDigitsInOrder() =>
        Assert.Equal([N(2), N(1)], DeviceCheckFilms.Visible([Id(2).ToString("D"), N(1)], _ => true));

    [Fact]
    public void ATitleTheAccountMayNotSeeIsLeftOut()
    {
        var allowed = new HashSet<Guid> { Id(1), Id(3) };
        Assert.Equal([N(1), N(3)], DeviceCheckFilms.Visible([N(1), N(2), N(3)], allowed.Contains));
        Assert.Empty(DeviceCheckFilms.Visible([N(2)], new HashSet<Guid>().Contains));
    }

    [Fact]
    public void ADeletedTitleIsLeftOut()
    {
        // The server finds no item for the id: the check says no.
        var existing = new HashSet<Guid> { Id(2) };
        Assert.Equal([N(2)], DeviceCheckFilms.Visible([N(1), N(2)], existing.Contains));
    }

    [Fact]
    public void ItIsAskedOnlyForCleanIds()
    {
        var asked = new List<Guid>();
        DeviceCheckFilms.Visible(["bad", N(1), N(1)], id => { asked.Add(id); return true; });
        Assert.Equal([Id(1)], asked);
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
        Assert.Empty(DeviceCheckFilms.Visible(config.DeviceCheckFilms, _ => true));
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
}
