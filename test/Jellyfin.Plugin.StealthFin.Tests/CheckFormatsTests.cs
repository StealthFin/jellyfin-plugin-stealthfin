// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Plugin.StealthFin.Library;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

public class CheckFormatsTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly long Film = TimeSpan.FromMinutes(100).Ticks;

    private static CheckStream Picture(
        string codec,
        int width = 1920,
        string? transfer = null,
        int? dv = null,
        int? compat = null,
        bool? hdr10Plus = null,
        int? depth = null,
        string? pixel = null)
    {
        var space = transfer is null ? null : "bt2020nc";
        var primaries = transfer is null ? null : "bt2020";
        int? flag = dv is null ? null : 1;
        return new(true, 0, codec, null, width, depth, pixel, new(A, 0, null, transfer, space, primaries, dv, flag, flag, compat, hdr10Plus));
    }

    private static CheckStream Sound(string codec, string? profile = null) => new(false, 1, codec, profile);

    private static CheckFile File(long? ticks, params CheckStream[] streams) => new(A, "/x/film.mkv", ticks, null, 8_000_000, streams);

    private static string[] Names(uint mask) => CheckFormats.Of(mask).Select(i => CheckFormats.All[i]).ToArray();

    /// <summary>The names are stored and sent to apps: this list only ever grows at places nobody has stored.</summary>
    [Fact]
    public void TheNamesOfTheFormatsNeverChange() => Assert.Equal(
        "picture.H264.SDR picture.HEVC.SDR picture.HEVC.SDR.4K picture.HEVC.HDR10 picture.HEVC.HDR10_PLUS picture.HEVC.HLG " +
        "picture.HEVC.HDR10.DV8 picture.HEVC.HLG.DV8 picture.HEVC.HDR10.DV7 picture.HEVC.DV5 picture.AV1.SDR picture.AV1.SDR.4K " +
        "picture.AV1.HDR10 picture.AV1.HLG picture.AV1.HDR10.DV10 picture.VP9.SDR sound.AC3 sound.EAC3 sound.EAC3.ATMOS sound.TRUEHD " +
        "sound.TRUEHD.ATMOS sound.DTS sound.DTS_HD sound.DTS_HD.DTS_X sound.AAC sound.FLAC sound.OPUS sound.PCM",
        string.Join(' ', CheckFormats.All));

    [Fact]
    public void OneTitleForEachFormatFitsIntoTheAnswer() => Assert.True(CheckFormats.All.Count <= DeviceCheckFilms.Most);

    [Fact]
    public void PicturesAreToldApart()
    {
        string? Of(CheckStream s) => CheckFormats.PictureFormat(s);
        Assert.Equal("picture.H264.SDR", Of(Picture("h264", 3840)));
        Assert.Equal("picture.HEVC.SDR", Of(Picture("hevc")));
        Assert.Equal("picture.HEVC.SDR.4K", Of(Picture("hevc", 3832)));
        Assert.Equal("picture.HEVC.HDR10", Of(Picture("hevc", transfer: "smpte2084")));
        Assert.Equal("picture.HEVC.HDR10_PLUS", Of(Picture("hevc", transfer: "smpte2084", hdr10Plus: true)));
        Assert.Equal("picture.HEVC.HLG", Of(Picture("hevc", transfer: "arib-std-b67")));
        Assert.Equal("picture.HEVC.HDR10.DV8", Of(Picture("hevc", transfer: "smpte2084", dv: 8, compat: 1)));
        Assert.Equal("picture.HEVC.HLG.DV8", Of(Picture("hevc", transfer: "arib-std-b67", dv: 8, compat: 4)));
        Assert.Equal("picture.HEVC.HDR10.DV7", Of(Picture("hevc", transfer: "smpte2084", dv: 7, compat: 6)));
        Assert.Equal("picture.HEVC.DV5", Of(Picture("hevc", dv: 5, compat: 0)));
        Assert.Equal("picture.AV1.SDR.4K", Of(Picture("av1", 3840)));
        Assert.Equal("picture.AV1.HDR10", Of(Picture("av1", transfer: "smpte2084")));
        Assert.Equal("picture.AV1.HDR10.DV10", Of(Picture("av1", transfer: "smpte2084", dv: 10, compat: 1)));
        Assert.Equal("picture.VP9.SDR", Of(Picture("vp9", 3840)));
    }

    [Fact]
    public void WhatTheCheckDoesNotKnowIsNoFormat()
    {
        Assert.Null(CheckFormats.PictureFormat(Picture("mpeg2video")));
        Assert.Null(CheckFormats.PictureFormat(Picture("vp9", transfer: "smpte2084")));
        Assert.Null(CheckFormats.PictureFormat(Picture("h264", depth: 10)));
        Assert.Null(CheckFormats.PictureFormat(Picture("hevc", pixel: "yuv444p10le")));
        Assert.Equal("picture.HEVC.SDR", CheckFormats.PictureFormat(Picture("hevc", depth: 10, pixel: "yuv420p10le")));
        Assert.Null(CheckFormats.SoundFormat(Sound("mp3")));
        Assert.Equal(-1, CheckFormats.PlaceOf("nonsense"));
        Assert.Equal(-1, CheckFormats.PlaceOf(null));
    }

    [Theory]
    [InlineData("ac3", null, "sound.AC3")]
    [InlineData("eac3", null, "sound.EAC3")]
    [InlineData("eac3", "Dolby Digital Plus + Dolby Atmos", "sound.EAC3.ATMOS")]
    [InlineData("truehd", null, "sound.TRUEHD")]
    [InlineData("truehd", "Dolby TrueHD + Dolby Atmos", "sound.TRUEHD.ATMOS")]
    [InlineData("dts", null, "sound.DTS")]
    [InlineData("dts", "DTS", "sound.DTS")]
    [InlineData("dts", "DTS-HD MA", "sound.DTS_HD")]
    [InlineData("dts", "DTS-HD MA + DTS:X", "sound.DTS_HD.DTS_X")]
    [InlineData("aac", "LC", "sound.AAC")]
    [InlineData("flac", null, "sound.FLAC")]
    [InlineData("opus", null, "sound.OPUS")]
    [InlineData("pcm_s24le", null, "sound.PCM")]
    public void SoundsAreToldApart(string codec, string? profile, string format) =>
        Assert.Equal(format, CheckFormats.SoundFormat(Sound(codec, profile)));

    [Fact]
    public void AFileCountsForItsPictureAndAllItsSounds() => Assert.Equal(
        ["picture.HEVC.HDR10", "sound.AC3", "sound.TRUEHD.ATMOS"],
        Names(CheckFormats.MaskOf(File(Film, Picture("hevc", transfer: "smpte2084"), Sound("truehd", "Dolby TrueHD + Dolby Atmos"), Sound("ac3")))));

    [Fact]
    public void ShortFilmsAndFilesWithoutAPictureCountForNothing()
    {
        Assert.Equal(0u, CheckFormats.MaskOf(File(TimeSpan.FromMinutes(5).Ticks - 1, Picture("h264"))));
        Assert.NotEqual(0u, CheckFormats.MaskOf(File(TimeSpan.FromMinutes(5).Ticks, Picture("h264"))));
        Assert.Equal(0u, CheckFormats.MaskOf(File(null, Picture("h264"))));
        Assert.Equal(0u, CheckFormats.MaskOf(File(Film, Sound("ac3"))));
    }

    [Theory]
    [InlineData("/x/film.mkv", true)]
    [InlineData("/x/film.MP4", true)]
    [InlineData("/x/film.m2ts", true)]
    [InlineData("/x/film.iso", false)]
    [InlineData("/x/film.strm", false)]
    [InlineData("/x/film/BDMV", false)]
    [InlineData("https://example.org/film.mkv", false)]
    [InlineData(null, false)]
    public void OtherKindsOfFilesAreNotTakenButKeepTheirFormatsInDoubt(string? path, bool isTaken)
    {
        var find = CheckFind.From(A, false, File(Film, Picture("h264"), Sound("aac")) with { Path = path })!;
        string[] formats = ["picture.H264.SDR", "sound.AAC"];
        Assert.Equal(isTaken ? formats : [], Names(find.Mask));
        Assert.Equal(isTaken ? [] : formats, Names(find.Doubt));
    }

    /// <summary>100 minutes long each. In doubt a file is taken: only what is far too small for its length and picture is not.</summary>
    [Theory]
    [InlineData(1920, 3_000_000L, false)]
    [InlineData(1920, 100_000_000L, false)]
    [InlineData(1920, 115_200_000L, true)]
    [InlineData(3840, 115_200_000L, false)]
    [InlineData(3840, 230_400_000L, true)]
    [InlineData(640, 40_000_000L, true)]
    [InlineData(1920, null, true)]
    [InlineData(1920, 0L, true)]
    [InlineData(null, 3_000_000L, true)]
    public void AFileThatWasCutOffIsNotTakenButKeepsItsFormatsInDoubt(int? width, long? size, bool isTaken)
    {
        var find = CheckFind.From(A, false, File(Film, Picture("h264") with { Width = width }, Sound("aac")) with { Size = size, Bitrate = null })!;
        string[] formats = ["picture.H264.SDR", "sound.AAC"];
        Assert.Equal(isTaken ? formats : [], Names(find.Mask));
        Assert.Equal(isTaken ? [] : formats, Names(find.Doubt));
    }

    [Fact]
    public void ASizeWithoutALengthSaysNothing() =>
        Assert.Null(CheckFind.From(A, false, File(null, Picture("h264"), Sound("aac")) with { Size = 3_000_000 }));

    [Fact]
    public void DoubtIsOnlyWhereTheServerIsNotSure()
    {
        string[] Of(params CheckStream[] streams) => Names(CheckFormats.DoubtOf(File(Film, streams)));
        Assert.Equal(CheckFormats.All, Of());
        Assert.Empty(Of(Picture("h264"), Sound("aac")));
        Assert.Empty(Of(Picture("mpeg2video")));
        Assert.Equal(["picture.H264.SDR"], Of(Picture("h264", depth: 10)));
        Assert.Equal(["picture.HEVC.HDR10"], Of(Picture("hevc", transfer: "smpte2084", pixel: "yuv444p10le")));
        Assert.Null(CheckFind.From(A, false, File(Film, Picture("mpeg2video"), Sound("mp3"))));
        Assert.Equal(CheckFormats.All, Names(CheckFind.From(A, false, File(null))!.Doubt));
    }

    [Fact]
    public void AChosenTitleCountsOnlyWithItsVisibleVersions()
    {
        var other = new Guid(7, 0, 0, new byte[8]);
        CheckFile[] files = [File(Film, Picture("h264"), Sound("aac")), File(Film, Picture("hevc"), Sound("opus")) with { Id = other }];
        Assert.Equal(["picture.H264.SDR", "sound.AAC"], Names(CheckFilmReader.MaskOf(files, id => id != other)));
        Assert.Equal(4, Names(CheckFilmReader.MaskOf(files, _ => true)).Length);
    }

    [Fact]
    public void UsualFilmsComeFirst()
    {
        var n = 0;
        CheckFind Find(string path = "/x/film.mkv", int bitrate = 8_000_000, long? size = null, string sound = "aac", bool isEpisode = false, string picture = "h264") =>
            CheckFind.From(new Guid(++n, 0, 0, new byte[8]), isEpisode, File(Film, Picture(picture), Sound(sound)) with { Path = path, Bitrate = bitrate, Size = size })!;
        var plain = Find();
        var rare = Find(sound: "truehd");
        var stream = Find(path: "/x/film.ts");
        var large = Find(bitrate: 60_000_000);
        // The file says 1 Mbit/s of itself, but it is 60 GB large.
        var liar = Find(bitrate: 1_000_000, size: 80_000_000_000);
        var episode = Find(isEpisode: true);
        var finds = new CheckFinds([rare, liar, large, episode, stream, plain]);
        Assert.Equal([plain, episode, stream, large, liar, rare], finds.For(CheckFormats.PlaceOf("picture.H264.SDR")));
        // For a sound the picture beside it counts.
        var odd = Find(picture: "vp9", bitrate: 1_000_000);
        Assert.Equal([plain, odd], new CheckFinds([odd, plain]).For(CheckFormats.PlaceOf("sound.AAC")));
    }

    [Fact]
    public void OtherVersionsBelongToTheirTitle()
    {
        Guid Id(int n) => new(n, 0, 0, new byte[8]);
        var titles = CheckFilmReader.Group([Id(1), Id(2), Id(3)], [Id(9)], new Dictionary<Guid, Guid> { [Id(3)] = Id(1), [Id(4)] = Id(2) });
        Assert.Equal([Id(1), Id(2), Id(9)], titles.Select(t => t.Id));
        Assert.Equal([Id(3)], titles[0].Versions);
        Assert.Equal([Id(4)], titles[1].Versions);
        Assert.Equal([false, false, true], titles.Select(t => t.IsEpisode));
    }
}
