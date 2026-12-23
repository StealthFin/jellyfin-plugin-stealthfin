// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.StealthFin.Library;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

public class VideoRangesTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    private static VideoRanges.StreamColor Stream(
        Guid? item = null,
        int index = 0,
        string? transfer = null,
        string? space = null,
        string? primaries = null,
        int? dvProfile = null,
        int? compat = null,
        bool dvFlags = false,
        bool? hdr10Plus = null,
        string? codecTag = null) =>
        new(item ?? A, index, codecTag, transfer, space, primaries, dvProfile, dvFlags ? 1 : null, dvFlags ? 1 : null, compat, hdr10Plus);

    [Theory]
    [InlineData(VideoRangeType.SDR, "SDR")]
    [InlineData(VideoRangeType.HDR10, "HDR10")]
    [InlineData(VideoRangeType.HDR10Plus, "HDR10Plus")]
    [InlineData(VideoRangeType.HLG, "HLG")]
    [InlineData(VideoRangeType.DOVI, "DV")]
    [InlineData(VideoRangeType.DOVIWithHDR10, "DV")]
    [InlineData(VideoRangeType.DOVIWithHLG, "DV")]
    [InlineData(VideoRangeType.DOVIWithSDR, "DV")]
    [InlineData(VideoRangeType.DOVIWithEL, "DV")]
    [InlineData(VideoRangeType.DOVIWithHDR10Plus, "DV")]
    [InlineData(VideoRangeType.DOVIWithELHDR10Plus, "DV")]
    [InlineData(VideoRangeType.DOVIInvalid, null)]
    [InlineData(VideoRangeType.Unknown, null)]
    public void MapsEveryRangeType(VideoRangeType type, string? kind) =>
        Assert.Equal(kind, VideoRanges.KindOf(type));

    [Fact]
    public void EveryKnownRangeTypeHasAKindTheAppLists()
    {
        // DOVIInvalid is classified from its stream (tests below).
        foreach (var type in Enum.GetValues<VideoRangeType>().Where(t => t is not VideoRangeType.Unknown and not VideoRangeType.DOVIInvalid))
        {
            Assert.Contains(VideoRanges.KindOf(type), VideoRanges.KindNames);
        }
    }

    [Fact]
    public void SdrStream() =>
        Assert.Equal("SDR", VideoRanges.KindOf(Stream(transfer: "bt709", space: "bt709", primaries: "bt709")));

    [Fact]
    public void StreamWithoutColourInformationIsSdr() =>
        Assert.Equal("SDR", VideoRanges.KindOf(Stream()));

    [Fact]
    public void Hdr10Stream() =>
        Assert.Equal("HDR10", VideoRanges.KindOf(Stream(transfer: "smpte2084", space: "bt2020nc", primaries: "bt2020")));

    [Fact]
    public void Hdr10PlusStream() =>
        Assert.Equal("HDR10Plus", VideoRanges.KindOf(Stream(transfer: "smpte2084", space: "bt2020nc", primaries: "bt2020", hdr10Plus: true)));

    [Fact]
    public void HlgStream() =>
        Assert.Equal("HLG", VideoRanges.KindOf(Stream(transfer: "arib-std-b67", space: "bt2020nc", primaries: "bt2020")));

    [Fact]
    public void DolbyVisionProfile5() =>
        Assert.Equal("DV", VideoRanges.KindOf(Stream(dvProfile: 5, compat: 0, dvFlags: true)));

    [Fact]
    public void DolbyVisionProfile81() =>
        Assert.Equal("DV", VideoRanges.KindOf(Stream(transfer: "smpte2084", space: "bt2020nc", primaries: "bt2020", dvProfile: 8, compat: 1, dvFlags: true)));

    [Fact]
    public void DolbyVisionProfile84() =>
        Assert.Equal("DV", VideoRanges.KindOf(Stream(transfer: "arib-std-b67", space: "bt2020nc", primaries: "bt2020", dvProfile: 8, compat: 4, dvFlags: true)));

    [Fact]
    public void DolbyVisionProfile7() =>
        Assert.Equal("DV", VideoRanges.KindOf(Stream(transfer: "smpte2084", space: "bt2020nc", primaries: "bt2020", dvProfile: 7, compat: 6, dvFlags: true)));

    [Fact]
    public void DolbyVisionByCodecTag() =>
        Assert.Equal("DV", VideoRanges.KindOf(Stream(codecTag: "dvh1", dvProfile: 5)));

    [Fact]
    public void DolbyVisionWithoutItsFlagsIsTheBaseLayer() =>
        Assert.Equal("HDR10", VideoRanges.KindOf(Stream(transfer: "smpte2084", space: "bt2020nc", primaries: "bt2020", dvProfile: 8, compat: 1)));

    // Out-of-spec Dolby Vision: profile 8 with compatibility id 6, which
    // profile 8 does not define, plays as its base layer.
    [Fact]
    public void Profile8WithCompatibility6IsInvalidOnTheServer() =>
        Assert.Equal(VideoRangeType.DOVIInvalid, new MediaBrowser.Model.Entities.MediaStream
        {
            Type = MediaBrowser.Model.Entities.MediaStreamType.Video,
            ColorTransfer = "smpte2084",
            ColorSpace = "bt2020nc",
            ColorPrimaries = "bt2020",
            DvProfile = 8,
            DvBlSignalCompatibilityId = 6,
            RpuPresentFlag = 1,
            BlPresentFlag = 1,
        }.VideoRangeType);

    [Fact]
    public void InvalidDolbyVisionOnPqIsHdr10()
    {
        var s = Stream(transfer: "smpte2084", space: "bt2020nc", primaries: "bt2020", dvProfile: 8, compat: 6, dvFlags: true);
        Assert.Equal("HDR10", VideoRanges.KindOf(s));
    }

    [Fact]
    public void InvalidDolbyVisionOnPqWithHdr10PlusIsHdr10Plus() =>
        Assert.Equal("HDR10Plus", VideoRanges.KindOf(Stream(transfer: "smpte2084", space: "bt2020nc", primaries: "bt2020", dvProfile: 8, compat: 6, dvFlags: true, hdr10Plus: true)));

    [Fact]
    public void InvalidDolbyVisionOnHlgIsHlg() =>
        Assert.Equal("HLG", VideoRanges.KindOf(Stream(transfer: "arib-std-b67", space: "bt2020nc", primaries: "bt2020", dvProfile: 8, compat: 6, dvFlags: true)));

    [Fact]
    public void InvalidDolbyVisionOnSdrIsSdr() =>
        Assert.Equal("SDR", VideoRanges.KindOf(Stream(transfer: "bt709", space: "bt709", primaries: "bt709", dvProfile: 8, compat: 6, dvFlags: true)));

    // Profile 8.1 that does not signal BT.2020 PQ is out of spec too.
    [Fact]
    public void Profile81WithoutBt2020IsItsBaseLayer() =>
        Assert.Equal("SDR", VideoRanges.KindOf(Stream(transfer: "bt709", space: "bt709", primaries: "bt709", dvProfile: 8, compat: 1, dvFlags: true)));

    [Fact]
    public void FirstVideoStreamPerItemWins()
    {
        var first = VideoRanges.FirstPerItem(new[]
        {
            Stream(A, 3, transfer: "smpte2084"),
            Stream(B, 1, transfer: "arib-std-b67"),
            Stream(A, 0),
            Stream(B, 2),
        });

        Assert.Equal(2, first.Count);
        Assert.Equal(0, first[A].StreamIndex);
        Assert.Equal("SDR", VideoRanges.KindOf(first[A]));
        Assert.Equal("HLG", VideoRanges.KindOf(first[B]));
    }

    [Fact]
    public void NoStreamsNoItems() => Assert.Empty(VideoRanges.FirstPerItem(Array.Empty<VideoRanges.StreamColor>()));

    private static readonly Guid Show = Guid.Parse("00000000-0000-0000-0000-0000000000f1");
    private static readonly Guid Other = Guid.Parse("00000000-0000-0000-0000-0000000000f2");
    private static readonly Guid E1 = Guid.Parse("00000000-0000-0000-0000-0000000000e1");
    private static readonly Guid E2 = Guid.Parse("00000000-0000-0000-0000-0000000000e2");
    private static readonly Guid E3 = Guid.Parse("00000000-0000-0000-0000-0000000000e3");
    private static readonly Guid E4 = Guid.Parse("00000000-0000-0000-0000-0000000000e4");

    [Fact]
    public void MixedSeriesGetsOnePairPerKind()
    {
        var items = VideoRanges.WithSeries(
            new (Guid, string, Guid?)[] { (E1, "SDR", Show), (E2, "DV", Show), (E3, "SDR", Show), (A, "HLG", null) },
            _ => true);

        Assert.Equal(
            new (Guid, string)[] { (E1, "SDR"), (E2, "DV"), (E3, "SDR"), (A, "HLG"), (Show, "SDR"), (Show, "DV") },
            items);
    }

    [Fact]
    public void NoPairTwice()
    {
        var items = VideoRanges.WithSeries(
            new (Guid, string, Guid?)[] { (E1, "DV", Show), (E2, "DV", Show), (E3, "DV", Other), (E4, "DV", Other) },
            _ => true);

        Assert.Equal(items.Count, items.Distinct().Count());
        Assert.Equal(2, items.Count(i => i.Id == Show || i.Id == Other));
    }

    // The caller hands in only the episodes the account may see: a blocked
    // episode (here E2, DV) leaves no pair of its kind behind.
    [Fact]
    public void BlockedEpisodeLeavesNoPair()
    {
        var items = VideoRanges.WithSeries(new (Guid, string, Guid?)[] { (E1, "SDR", Show) }, _ => true);

        Assert.Contains((Show, "SDR"), items);
        Assert.DoesNotContain((Show, "DV"), items);
    }

    [Fact]
    public void SeriesTheAccountMayNotSeeGetsNoPair()
    {
        var items = VideoRanges.WithSeries(
            new (Guid, string, Guid?)[] { (E1, "SDR", Show), (E3, "HLG", Other) },
            id => id == Other);

        Assert.DoesNotContain(items, i => i.Id == Show);
        Assert.Contains((Other, "HLG"), items);
        Assert.Contains((E1, "SDR"), items);
    }

    [Fact]
    public void NoEpisodesNoSeries() =>
        Assert.Equal(new (Guid, string)[] { (A, "SDR") }, VideoRanges.WithSeries(new (Guid, string, Guid?)[] { (A, "SDR", null) }, _ => true));
}
