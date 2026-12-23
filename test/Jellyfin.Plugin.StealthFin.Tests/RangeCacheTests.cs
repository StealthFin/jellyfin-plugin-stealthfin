// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Plugin.StealthFin.Api;
using Jellyfin.Plugin.StealthFin.Library;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

public class RangeCacheTests
{
    private static Guid Id(int n) => new(n, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);

    private static Dictionary<Guid, RangeEntry> Fresh(params (int Id, string? Kind, int? Series)[] items) =>
        items.ToDictionary(i => Id(i.Id), i => new RangeEntry(i.Kind, i.Series is int s ? Id(s) : null));

    [Fact]
    public void StoresAndFinds()
    {
        var cache = new RangeCache();
        cache.BeginRead();
        cache.EndRead(Fresh((1, "SDR", null), (2, "DV", 9)));

        var (known, missing) = cache.Look(new[] { Id(1), Id(2), Id(3) });
        Assert.Equal("SDR", known[Id(1)].Kind);
        Assert.Equal(Id(9), known[Id(2)].SeriesId);
        Assert.Equal(new[] { Id(3) }, missing);
    }

    [Fact]
    public void ItemWithoutVideoStreamIsKeptToo()
    {
        var cache = new RangeCache();
        cache.BeginRead();
        cache.EndRead(Fresh((1, null, null)));

        var (known, missing) = cache.Look(new[] { Id(1) });
        Assert.Empty(missing);
        Assert.Null(known[Id(1)].Kind);
    }

    [Fact]
    public void ChangeWhileReadingDropsOnlyThatItem()
    {
        var cache = new RangeCache();
        cache.BeginRead();
        cache.Changed(Id(2));
        cache.EndRead(Fresh((1, "SDR", null), (2, "HLG", null), (3, "DV", null)));

        var (known, missing) = cache.Look(new[] { Id(1), Id(2), Id(3) });
        Assert.Equal(new[] { Id(1), Id(3) }, known.Keys.OrderBy(k => k));
        Assert.Equal(new[] { Id(2) }, missing);
    }

    [Fact]
    public void ChangeOutsideAReadForgetsTheItem()
    {
        var cache = new RangeCache();
        cache.BeginRead();
        cache.EndRead(Fresh((1, "SDR", null), (2, "HLG", null)));
        cache.Changed(Id(1));

        Assert.Equal(new[] { Id(1) }, cache.Look(new[] { Id(1), Id(2) }).Missing);

        // A change noted for an earlier read does not hold back the next one.
        cache.BeginRead();
        cache.EndRead(Fresh((1, "HDR10", null)));
        Assert.Equal("HDR10", cache.Look(new[] { Id(1) }).Known[Id(1)].Kind);
    }

    [Fact]
    public void LookGivesACopy()
    {
        var cache = new RangeCache();
        cache.BeginRead();
        cache.EndRead(Fresh((1, "SDR", null)));
        var (known, _) = cache.Look(new[] { Id(1) });
        cache.Changed(Id(1));

        Assert.Equal("SDR", known[Id(1)].Kind);
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void RemovedSeriesTakesItsEpisodesAlong()
    {
        var cache = new RangeCache();
        cache.BeginRead();
        cache.EndRead(Fresh((1, "SDR", 9), (2, "DV", 9), (3, "SDR", 8), (4, "HLG", null)));
        cache.SeriesRemoved(Id(9));

        Assert.Equal(new[] { Id(3), Id(4) }, cache.Look(new[] { Id(1), Id(2), Id(3), Id(4) }).Known.Keys.OrderBy(k => k));
    }

    [Fact]
    public void SeriesRemovedWhileReadingKeepsItsEpisodesOutOfTheStore()
    {
        var cache = new RangeCache();
        cache.BeginRead();
        cache.SeriesRemoved(Id(9));
        cache.EndRead(Fresh((1, "SDR", 9), (3, "SDR", 8)));

        Assert.Equal(new[] { Id(3) }, cache.Look(new[] { Id(1), Id(3) }).Known.Keys);
    }

    [Fact]
    public void RemovedOtherFolderForgetsEverything()
    {
        var cache = new RangeCache();
        cache.BeginRead();
        cache.EndRead(Fresh((1, "SDR", null), (2, "DV", null)));
        cache.FolderRemoved();
        Assert.Equal(0, cache.Count);

        cache.BeginRead();
        cache.FolderRemoved();
        cache.EndRead(Fresh((3, "SDR", null)));
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void FailedReadStoresNothingAndEndsTheRead()
    {
        var cache = new RangeCache();
        cache.BeginRead();
        cache.EndRead(null);
        cache.Changed(Id(1));
        cache.BeginRead();
        cache.EndRead(Fresh((1, "SDR", null)));

        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public async Task ChangesAndReadsFromManyThreadsStayConsistent()
    {
        var cache = new RangeCache();
        var tasks = Enumerable.Range(0, 8).Select(t => Task.Run(() =>
        {
            for (var i = 0; i < 2000; i++)
            {
                var id = (i * 7 + t) % 50;
                if (t % 2 == 0)
                {
                    cache.Changed(Id(id));
                    cache.Look(new[] { Id(id) });
                }
                else if (t == 1)
                {
                    cache.BeginRead();
                    cache.EndRead(Fresh((id, "SDR", id % 5)));
                }
                else
                {
                    cache.SeriesRemoved(Id(id % 5));
                }
            }
        })).ToArray();
        await Task.WhenAll(tasks);

        Assert.InRange(cache.Count, 0, 50);
    }

    [Fact]
    public void BuildGivesEveryItemAnEntry()
    {
        var a = Id(1);
        var b = Id(2);
        var series = new Dictionary<Guid, Guid?> { [b] = Id(9), [a] = Guid.Empty };
        var streams = new[] { new VideoRanges.StreamColor(b, 0, null, "smpte2084", "bt2020nc", "bt2020", null, null, null, null, null) };

        var entries = VideoRanges.Build(new[] { a, b }, streams, series);

        Assert.Equal(new RangeEntry(null, null), entries[a]);
        Assert.Equal(new RangeEntry("HDR10", Id(9)), entries[b]);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("nonsense", false)]
    [InlineData("00000000000000000000000000000000", false)]
    [InlineData("0000000000000000000000000000000a,", false)]
    [InlineData("0000000000000000000000000000000a,,0000000000000000000000000000000b", false)]
    [InlineData("0000000000000000000000000000000a", true)]
    [InlineData("0000000000000000000000000000000a, 0000000000000000000000000000000b", true)]
    public void ParentIdValues(string value, bool good) =>
        Assert.Equal(good, StealthFinController.ParentIds(new[] { value }) is not null);

    // The server's model binding turns an empty value into null.
    [Fact]
    public void NullParentIdIsBad() => Assert.Null(StealthFinController.ParentIds(new string?[] { null }));

    [Fact]
    public void EmptySecondParentIdIsBad() =>
        Assert.Null(StealthFinController.ParentIds(new[] { "0000000000000000000000000000000a", string.Empty }));

    [Fact]
    public void NoParentIdAtAllGivesNoIds() =>
        Assert.Empty(StealthFinController.ParentIds(Array.Empty<string>())!);

    [Fact]
    public void RepeatedIdsCountOnce() =>
        Assert.Single(StealthFinController.ParentIds(new[] { "0000000000000000000000000000000a", "0000000000000000000000000000000A" })!);
}
