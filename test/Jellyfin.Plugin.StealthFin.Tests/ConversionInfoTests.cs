// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Plugin.StealthFin.Playback;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

public class ConversionInfoTests
{
    private static string Read(string arguments) => ConversionInfo.From(arguments).ToJsonString();

    [Fact]
    public void ChipForThePictureProgramForTheSound()
    {
        const string Arguments = "-analyzeduration 200M -hwaccel qsv -hwaccel_output_format qsv -i file:\"/media/A film/a.mkv\" "
            + "-map 0:0 -codec:v:0 hevc_qsv -preset veryfast -codec:a:0 libfdk_aac -ac 6 -f hls \"/cache/x.m3u8\"";
        Assert.Equal(
            "{\"version\":1,\"video\":{\"copied\":false,\"encoder\":\"hevc_qsv\",\"hardware\":\"qsv\",\"decoder\":\"qsv\"},"
            + "\"audio\":{\"copied\":false,\"encoder\":\"libfdk_aac\",\"hardware\":\"none\"}}",
            Read(Arguments));
    }

    [Fact]
    public void ProgramForEverything()
    {
        var info = ConversionInfo.From("-i file:\"/a.mkv\" -c:v libx264 -c:a copy -f hls \"/x\"");
        Assert.Equal("none", (string?)info["video"]!["hardware"]);
        Assert.Equal("software", (string?)info["video"]!["decoder"]);
        Assert.True((bool)info["audio"]!["copied"]!);
        Assert.Null(info["audio"]!["encoder"]);
    }

    [Fact]
    public void ACopiedPictureIsNotDecoded()
    {
        var video = ConversionInfo.From("-hwaccel qsv -i \"/a.mkv\" -codec:v:0 copy -codec:a:0 ac3")["video"]!;
        Assert.True((bool)video["copied"]!);
        Assert.Null(video["decoder"]);
    }

    [Fact]
    public void AFileNameIsNeverAnArgumentAndNeverLeaves()
    {
        var text = Read("-i file:\"/media/-codec:v:0 secret \\\" name.mkv\" -codec:a:0 aac");
        Assert.Equal("{\"version\":1,\"audio\":{\"copied\":false,\"encoder\":\"aac\",\"hardware\":\"none\"}}", text);
    }
}
