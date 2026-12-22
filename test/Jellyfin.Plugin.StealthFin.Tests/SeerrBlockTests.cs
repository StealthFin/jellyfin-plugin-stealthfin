// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;
using Jellyfin.Plugin.StealthFin.Api;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

public class SeerrBlockTests
{
    private const string Block = """
        {"seerr":{
          "enabled":{"locked":true,"value":true},
          "serverUrl":{"locked":true,"value":"https://wunsch.example.org"},
          "moderation":{"locked":true,"value":false},
          "showTab":{"locked":false,"value":true},
          "apiKey":"abc","autoLogin":true,"nested":{"password":"x","keep":1}}}
        """;

    [Fact]
    public void UsersGetTheFourFieldsAndNoCredential()
    {
        var settings = JsonNode.Parse(Block)!.AsObject();
        StealthFinController.Redact(settings);

        var seerr = settings["seerr"]!.AsObject();
        Assert.False(seerr.ContainsKey("apiKey"));
        Assert.False(seerr["nested"]!.AsObject().ContainsKey("password"));
        Assert.True(seerr["enabled"]!["value"]!.GetValue<bool>());
        Assert.Equal("https://wunsch.example.org", seerr["serverUrl"]!["value"]!.GetValue<string>());
        Assert.False(seerr["moderation"]!["value"]!.GetValue<bool>());
        Assert.False(seerr["showTab"]!["locked"]!.GetValue<bool>());
        Assert.True(seerr["showTab"]!["value"]!.GetValue<bool>());
    }

    [Fact]
    public void NoneOfTheFourFieldNamesLooksLikeACredential()
    {
        var settings = JsonNode.Parse("""{"seerr":{"enabled":1,"serverUrl":2,"moderation":3,"showTab":4}}""")!.AsObject();
        StealthFinController.Redact(settings);
        Assert.Equal(4, settings["seerr"]!.AsObject().Count);
    }
}
