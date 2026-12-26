// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;
using Jellyfin.Plugin.StealthFin.Api;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>The setting <c>navigationBar</c>: the buttons of the bar of the app on phone and tablet.</summary>
public class NavigationBarTests
{
    private static readonly string[] Standard =
        ["search", "favorites", "library", "more", "wishlist", "genres", "downloads", "settings"];

    private static JsonObject Settings(string json) => JsonNode.Parse(json)!.AsObject();

    private static string[] Value(JsonObject settings) =>
        settings["navigationBar"]!["value"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();

    [Fact]
    public void TheDefaultIsTheStandard() => Assert.Equal(Standard, NavigationBar.Default());

    [Fact]
    public void AGoodListStaysAsItIs()
    {
        string[] mine = ["downloads", "more", "search", "favorites", "library", "wishlist", "genres", "settings"];
        Assert.Equal(mine, NavigationBar.Sanitize(mine));
    }

    [Fact]
    public void ABarMayBeEmpty()
    {
        string[] mine = ["more", "search", "favorites", "library", "wishlist", "genres", "downloads", "settings"];
        Assert.Equal(mine, NavigationBar.Sanitize(mine));
    }

    [Fact]
    public void UnknownAndDoubleIdsGoAndMissingOnesComeLast()
    {
        Assert.Equal(
            ["downloads", "settings", "more", "library", "search", "favorites", "wishlist", "genres"],
            NavigationBar.Sanitize(["Downloads", "start", "bogus", " settings ", "settings", "more", "library", "search", "more", "", null]));
    }

    [Fact]
    public void StartIsNeverInTheList() => Assert.DoesNotContain("start", NavigationBar.Sanitize(["start", "home", "search"]));

    [Fact]
    public void WithoutMoreTheBoundaryStandsAfterTheFirstThree()
    {
        Assert.Equal(
            ["settings", "genres", "search", "more", "favorites", "library", "wishlist", "downloads"],
            NavigationBar.Sanitize(["settings", "genres", "search", "favorites"]));
    }

    [Fact]
    public void MoreThanThreeBeforeMoreMoveBehindIt()
    {
        Assert.Equal(
            ["search", "favorites", "library", "more", "wishlist", "genres", "downloads", "settings"],
            NavigationBar.Sanitize(["search", "favorites", "library", "wishlist", "genres", "more", "downloads", "settings"]));
        Assert.Equal(
            ["genres", "settings", "downloads", "more", "wishlist", "library", "favorites", "search"],
            NavigationBar.Sanitize(["genres", "settings", "downloads", "wishlist", "library", "more", "favorites", "search"]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("bogus")]
    [InlineData("start,x")]
    public void NothingUsableGivesTheDefault(string ids) =>
        Assert.Equal(Standard, NavigationBar.Sanitize(ids.Split(',', StringSplitOptions.RemoveEmptyEntries)));

    [Fact]
    public void EveryResultHasEachButtonOnceAndMoreOnceAtMostThreeIn()
    {
        var random = new Random(7);
        string[] pool = ["search", "favorites", "library", "wishlist", "genres", "downloads", "settings", "more", "start", "x", "SEARCH", ""];
        for (var run = 0; run < 500; run++)
        {
            var ids = Enumerable.Range(0, random.Next(0, 14)).Select(_ => pool[random.Next(pool.Length)]).ToArray();
            var list = NavigationBar.Sanitize(ids);
            Assert.Equal(8, list.Length);
            Assert.Equal(8, list.Distinct().Count());
            Assert.Equal(NavigationBar.Buttons.OrderBy(b => b), list.Where(b => b != "more").OrderBy(b => b));
            Assert.InRange(Array.IndexOf(list, "more"), 0, 3);
        }
    }

    [Fact]
    public void NotSetLeavesTheKeyOut()
    {
        var settings = Settings("{\"mergeNextUp\":{\"locked\":false,\"value\":true}}");
        NavigationBar.CleanEntry(settings);
        Assert.False(settings.ContainsKey("navigationBar"));
        Assert.True(settings.ContainsKey("mergeNextUp"));
    }

    [Theory]
    [InlineData("{\"navigationBar\":{\"locked\":false}}")]
    [InlineData("{\"navigationBar\":{\"locked\":false,\"value\":null}}")]
    [InlineData("{\"navigationBar\":null}")]
    [InlineData("{\"navigationBar\":\"search\"}")]
    [InlineData("{\"navigationBar\":[\"search\"]}")]
    public void AnEntryWithoutAValueIsLeftOut(string json)
    {
        var settings = Settings(json);
        NavigationBar.CleanEntry(settings);
        Assert.False(settings.ContainsKey("navigationBar"));
    }

    [Fact]
    public void ADefaultKeepsItsChoiceAndIsCleaned()
    {
        var settings = Settings("{\"navigationBar\":{\"locked\":false,\"value\":[\"genres\",\"x\",\"genres\",\"more\"]}}");
        NavigationBar.CleanEntry(settings);
        Assert.False(settings["navigationBar"]!["locked"]!.GetValue<bool>());
        Assert.Equal(["genres", "more", "search", "favorites", "library", "wishlist", "downloads", "settings"], Value(settings));
    }

    [Fact]
    public void ALockedListKeepsItsLockAndIsCleaned()
    {
        var settings = Settings("{\"navigationBar\":{\"locked\":true,\"value\":[\"search\",\"favorites\",\"library\",\"downloads\"]}}");
        NavigationBar.CleanEntry(settings);
        Assert.True(settings["navigationBar"]!["locked"]!.GetValue<bool>());
        Assert.Equal(["search", "favorites", "library", "more", "downloads", "wishlist", "genres", "settings"], Value(settings));
    }

    [Theory]
    [InlineData("{\"navigationBar\":{\"locked\":true,\"value\":\"search\"}}")]
    [InlineData("{\"navigationBar\":{\"locked\":true,\"value\":{\"a\":1}}}")]
    [InlineData("{\"navigationBar\":{\"locked\":true,\"value\":[1,null,{\"a\":1},[2],true]}}")]
    [InlineData("{\"navigationBar\":{\"value\":[]}}")]
    public void ABrokenValueNeverRaisesAnErrorAndGivesTheDefault(string json)
    {
        var settings = Settings(json);
        NavigationBar.CleanEntry(settings);
        Assert.Equal(Standard, Value(settings));
    }

    [Fact]
    public void AMissingLockCountsAsLocked()
    {
        var settings = Settings("{\"navigationBar\":{\"value\":[\"search\"]}}");
        NavigationBar.CleanEntry(settings);
        Assert.True(settings["navigationBar"]!["locked"]!.GetValue<bool>());
    }

    [Fact]
    public void AJsonListIsCleanedAndNullStaysNull()
    {
        var own = NavigationBar.Clean(JsonNode.Parse("[\"x\",\"downloads\",\"more\"]"));
        Assert.Equal(["downloads", "more", "search", "favorites", "library", "wishlist", "genres", "settings"], own!.Select(n => n!.GetValue<string>()));
        Assert.Null(NavigationBar.Clean(null));
    }

    [Theory]
    [InlineData("{\"navigationBar\":{\"locked\":true,\"locked\":false,\"value\":[\"search\"]}}")]
    [InlineData("{\"navigationBar\":{\"locked\":true,\"value\":[\"search\"],\"value\":[\"genres\"]}}")]
    [InlineData("{\"navigationBar\":{\"locked\":true,\"value\":[\"\\ud800\"]}}")]
    [InlineData("{\"navigationBar\":{\"locked\":\"\\ud800\",\"value\":[\"\\ud800\",\"search\"]}}")]
    public void AnEntryThatCannotBeReadIsLeftOutAndOtherKeysStay(string json)
    {
        var settings = Settings(json);
        settings["mergeNextUp"] = JsonNode.Parse("{\"locked\":false,\"value\":true}");
        NavigationBar.CleanEntry(settings);
        Assert.False(settings.ContainsKey("navigationBar"));
        Assert.True(settings["mergeNextUp"]!["value"]!.GetValue<bool>());
        _ = settings.ToJsonString();
    }

    [Fact]
    public void TheKeyPassesTheFilterForCredentialsAndTheAccountMayStoreIt()
    {
        var settings = Settings("{\"navigationBar\":{\"locked\":true,\"value\":[\"search\"]}}");
        StealthFinController.Redact(settings);
        Assert.True(settings.ContainsKey("navigationBar"));
    }

    private static string[] PageLines()
    {
        var assembly = typeof(Plugin).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(), n => n.EndsWith("configPage.html", StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().Split('\n');
    }

    [Fact]
    public void TheFormOffersItInTheGroupHomeAfterTheRowsAsAThreeWayChoiceWithAllButtons()
    {
        var lines = PageLines();
        var home = Array.FindIndex(lines, l => l.TrimStart().StartsWith("{\"id\":\"home\"", StringComparison.Ordinal));
        var rows = Array.FindIndex(lines, l => l.Trim().StartsWith("\"homerows\"", StringComparison.Ordinal));
        var bar = Array.FindIndex(lines, l => l.Trim().StartsWith("\"navbar\"", StringComparison.Ordinal));
        var libs = Array.FindIndex(lines, l => l.Trim().StartsWith("\"libraries\"", StringComparison.Ordinal));
        Assert.True(home >= 0 && home < rows && rows < bar && bar < libs, "in the group Startseite, after the home rows");
        var page = string.Join('\n', lines);
        Assert.Contains("modeSelect('SfNavMode', 'settings.navigation_bar', MODES)", page);
        Assert.Contains("var NAV_ITEMS = ['" + string.Join("', '", NavigationBar.Buttons) + "'];", page);
        Assert.Contains("var NAV_MOST = " + NavigationBar.MostInBar + ";", page);
    }
}
