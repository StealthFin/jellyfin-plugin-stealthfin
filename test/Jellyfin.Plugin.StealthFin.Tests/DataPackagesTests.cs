// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Jellyfin.Plugin.StealthFin.Store;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>The texts the app keeps for an account.</summary>
public class DataPackagesTests
{
    private readonly UserData _account = new();

    [Fact]
    public void APackageNobodyWroteIsEmpty()
    {
        var package = DataPackages.Of(_account, "clips");

        Assert.Equal(0, package.Revision);
        Assert.Null(package.Data);
        Assert.Empty(_account.Packages);
    }

    [Fact]
    public void EveryChangeRaisesTheRevision()
    {
        Assert.Equal(1, DataPackages.Put(_account, "clips", 0, "a").Now.Revision);
        Assert.Equal(2, DataPackages.Put(_account, "clips", 1, "b").Now.Revision);
        Assert.Equal("b", DataPackages.Of(_account, "clips").Data);
    }

    [Fact]
    public void AnOutdatedChangeLeavesTheStoredOne()
    {
        DataPackages.Put(_account, "clips", 0, "from the TV");

        var (answer, now) = DataPackages.Put(_account, "clips", 0, "from the phone");

        Assert.Equal(PackageAnswer.Outdated, answer);
        Assert.Equal(1, now.Revision);
        Assert.Equal("from the TV", now.Data);
        Assert.Equal("from the TV", DataPackages.Of(_account, "clips").Data);
    }

    [Fact]
    public void ARevisionFromTheFutureIsOutdatedToo()
    {
        Assert.Equal(PackageAnswer.Outdated, DataPackages.Put(_account, "clips", 5, "a").Answer);
        Assert.Empty(_account.Packages);
    }

    [Fact]
    public void AnEmptiedPackageKeepsCounting()
    {
        DataPackages.Put(_account, "clips", 0, "a");
        DataPackages.Put(_account, "clips", 1, null);

        Assert.Equal(PackageAnswer.Outdated, DataPackages.Put(_account, "clips", 0, "b").Answer);
        Assert.Equal(2, DataPackages.Of(_account, "clips").Revision);
    }

    [Fact]
    public void OnlySoManyNames()
    {
        for (var i = 0; i < DataPackages.Most; i++)
        {
            Assert.Equal(PackageAnswer.Stored, DataPackages.Put(_account, "n" + i, 0, "a").Answer);
        }

        Assert.Equal(PackageAnswer.TooMany, DataPackages.Put(_account, "more", 0, "a").Answer);
        Assert.Equal(PackageAnswer.Stored, DataPackages.Put(_account, "n0", 1, "b").Answer);
    }

    [Fact]
    public void ItSurvivesTheFileAndOldFilesHaveNone()
    {
        DataPackages.Put(_account, "clips", 0, "{\"a\":\"ü\"}");

        var read = JsonSerializer.Deserialize<UserData>(JsonSerializer.Serialize(_account))!;

        Assert.Equal("{\"a\":\"ü\"}", DataPackages.Of(read, "clips").Data);
        Assert.Empty(JsonSerializer.Deserialize<UserData>("{\"settings\":{}}")!.Packages);
    }
}
