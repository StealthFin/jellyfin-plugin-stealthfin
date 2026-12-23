// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.StealthFin.Api;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>The refresh rate of the TV is a default for each device, never a fixed value.</summary>
public class MatchFrameRateTests
{
    [Fact]
    public void UsersGetTheDefault()
    {
        var settings = JsonNode.Parse("""{"matchFrameRate":{"locked":false,"value":false}}""")!.AsObject();
        StealthFinController.Redact(settings);

        Assert.False(settings["matchFrameRate"]!["locked"]!.GetValue<bool>());
        Assert.False(settings["matchFrameRate"]!["value"]!.GetValue<bool>());
    }

    [Fact]
    public void OnlyThisFieldOfTheFormCannotBeFixed()
    {
        var assembly = typeof(Plugin).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(), n => n.EndsWith("configPage.html", StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);

        // The last value of a field: it can only be a default.
        var line = Assert.Single(reader.ReadToEnd().Split('\n'), l => Regex.IsMatch(l, @"^\s*\["".*, true\],?\s*$"));
        Assert.Contains("\"matchFrameRate\"", line);
    }
}
