// SPDX-License-Identifier: AGPL-3.0-or-later
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.StealthFin.Library;

/// <summary>A picture or sound stream of a file, as the server has stored it.</summary>
/// <param name="Color">For a picture: the fields that decide its range.</param>
public sealed record CheckStream(
    bool IsVideo,
    int Index,
    string? Codec,
    string? Profile = null,
    int? Width = null,
    int? BitDepth = null,
    string? PixelFormat = null,
    VideoRanges.StreamColor? Color = null);

/// <summary>One file of a title: the title itself or another version of it.</summary>
/// <param name="Id">The item of this version.</param>
public sealed record CheckFile(Guid Id, string? Path, long? RunTimeTicks, long? Size, int? Bitrate, IReadOnlyList<CheckStream> Streams);

/// <summary>
/// The formats of the app's device check, by the names the app gives them.
/// The names are part of the API (<c>notFound</c>) and of the stored choices:
/// never change one, only add new ones. What a file is good for comes only
/// from what the server stored about its streams. A format the server does not
/// name for sure counts as not there.
/// </summary>
public static class CheckFormats
{
    public const string Atmos = ".ATMOS";

    /// <summary>All formats, pictures first, in the order of the app's page. The place in this list is the bit in a mask.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        "picture.H264.SDR",
        "picture.HEVC.SDR",
        "picture.HEVC.SDR.4K",
        "picture.HEVC.HDR10",
        "picture.HEVC.HDR10_PLUS",
        "picture.HEVC.HLG",
        "picture.HEVC.HDR10.DV8",
        "picture.HEVC.HLG.DV8",
        "picture.HEVC.HDR10.DV7",
        "picture.HEVC.DV5",
        "picture.AV1.SDR",
        "picture.AV1.SDR.4K",
        "picture.AV1.HDR10",
        "picture.AV1.HLG",
        "picture.AV1.HDR10.DV10",
        "picture.VP9.SDR",
        "sound.AC3",
        "sound.EAC3",
        "sound.EAC3.ATMOS",
        "sound.TRUEHD",
        "sound.TRUEHD.ATMOS",
        "sound.DTS",
        "sound.DTS_HD",
        "sound.DTS_HD.DTS_X",
        "sound.AAC",
        "sound.FLAC",
        "sound.OPUS",
        "sound.PCM",
    ];

    /// <summary>The length a title needs. The app refuses anything below, so naming it would help nobody.</summary>
    public static readonly long ShortestTicks = TimeSpan.FromMinutes(5).Ticks;

    /// <summary>The number of columns that separates the plain formats from those ending in <c>.4K</c>. Both sides have to use the same one.</summary>
    private const int Width4K = 3800;

    /// <summary>
    /// Endings of files a device can read as they are, with how usual they are
    /// (0 the most). Anything else (disc folders, disc images, links to other
    /// places, rare endings) is never picked, but its formats are not called
    /// missing either: an app may still know what to do with it.
    /// </summary>
    private static readonly Dictionary<string, int> Endings = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mkv"] = 0, [".mp4"] = 0, [".m4v"] = 0, [".mov"] = 0, [".webm"] = 0,
        [".ts"] = 1, [".m2ts"] = 1, [".mts"] = 1, [".avi"] = 1, [".mpg"] = 1, [".mpeg"] = 1,
    };

    private static readonly Dictionary<string, int> Places = All.Select((id, i) => (id, i)).ToDictionary(p => p.id, p => p.i);

    /// <summary>The place of a format in <see cref="All"/>, -1 for an unknown name.</summary>
    public static int PlaceOf(string? id) => id is not null && Places.TryGetValue(id, out var place) ? place : -1;

    public static bool IsPicture(int place) => All[place].StartsWith("picture.", StringComparison.Ordinal);

    /// <summary>The formats in a mask, by their places.</summary>
    public static IEnumerable<int> Of(uint mask) => Enumerable.Range(0, All.Count).Where(place => Has(mask, place));

    public static bool Has(uint mask, int place) => (mask & (1u << place)) != 0;

    /// <summary>How usual the kind of file is (0 the most), or null if the search should not pick it.</summary>
    public static int? EndingRank(string? path) =>
        path is not null && !path.Contains("://", StringComparison.Ordinal) && Endings.TryGetValue(Path.GetExtension(path), out var rank) ? rank : null;

    /// <summary>
    /// What a file is good for, as a mask: the format of its first picture and
    /// those of its sounds. 0 without a picture or if the film is too short.
    /// </summary>
    public static uint MaskOf(CheckFile file)
    {
        if ((file.RunTimeTicks ?? 0) < ShortestTicks || PictureOf(file) is not CheckStream picture)
        {
            return 0;
        }

        var mask = Bit(PictureFormat(picture));
        foreach (var sound in file.Streams.Where(s => !s.IsVideo))
        {
            mask |= Bit(SoundFormat(sound));
        }

        return mask;
    }

    /// <summary>
    /// The formats nobody should call missing because of this file, although
    /// the search does not count them: all of them while the server has not
    /// read its streams, and those of a picture that is unusual or not fully
    /// described.
    /// </summary>
    public static uint DoubtOf(CheckFile file)
    {
        if (file.Streams.Count == 0)
        {
            return (1u << All.Count) - 1;
        }

        if ((file.RunTimeTicks ?? 0) < ShortestTicks || PictureOf(file) is not { Color: not null } picture || PictureFormat(picture) is not null)
        {
            return 0;
        }

        if (PictureFormat(picture with { PixelFormat = null, BitDepth = null }) is string unusual)
        {
            return Bit(unusual);
        }

        var range = VideoRanges.RangeTypeOf(picture.Color).ToString();
        var isDolbyVision = range.StartsWith("DOVI", StringComparison.Ordinal);
        if (!isDolbyVision && range != "Unknown")
        {
            return 0;
        }

        // Dolby Vision without a usable profile may count as any HDR format of its codec, an unknown range as SDR.
        var codec = "picture." + picture.Codec?.ToUpperInvariant() + ".";
        return All.Where(id => id.StartsWith(codec, StringComparison.Ordinal) && id.Contains(".SDR", StringComparison.Ordinal) != isDolbyVision)
            .Aggregate(0u, (mask, id) => mask | Bit(id));
    }

    public static CheckStream? PictureOf(CheckFile file) => file.Streams.Where(s => s.IsVideo).MinBy(s => s.Index);

    private static uint Bit(string? id) => PlaceOf(id) is var place and >= 0 ? 1u << place : 0;

    /// <summary>The format of a picture, or null if the check has none for it.</summary>
    public static string? PictureFormat(CheckStream picture)
    {
        // No device decodes 4:2:2 or 4:4:4, nor H.264 with 10 bits.
        var codec = picture.Codec?.ToUpperInvariant();
        if (picture.Color is null || !IsUsualPixel(picture.PixelFormat) || (codec == "H264" && picture.BitDepth > 8))
        {
            return null;
        }

        var range = VideoRanges.RangeTypeOf(picture.Color);
        var name = range.ToString();
        string? id;
        if (name == "SDR")
        {
            id = "picture." + codec + ".SDR" + (codec is "HEVC" or "AV1" && picture.Width >= Width4K ? ".4K" : string.Empty);
        }
        else if (name is "HDR10" or "HLG")
        {
            id = "picture." + codec + "." + name;
        }
        else if (name == "HDR10Plus")
        {
            id = "picture." + codec + ".HDR10_PLUS";
        }
        else if (name.StartsWith("DOVI", StringComparison.Ordinal) && name != "DOVIInvalid" && picture.Color.DvProfile is int profile)
        {
            // Three kinds of names: HLG as the base layer, no base layer at all (profile 5), and everything else.
            var below = name == "DOVIWithHLG" ? ".HLG" : profile == 5 ? string.Empty : ".HDR10";
            id = "picture." + codec + below + ".DV" + profile;
        }
        else
        {
            return null;
        }

        return PlaceOf(id) >= 0 ? id : null;
    }

    private static bool IsUsualPixel(string? format) =>
        string.IsNullOrEmpty(format) || format.StartsWith("yuv420p", StringComparison.OrdinalIgnoreCase)
        || format.StartsWith("yuvj420p", StringComparison.OrdinalIgnoreCase) || format.StartsWith("nv12", StringComparison.OrdinalIgnoreCase)
        || format.StartsWith("p010", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The format of a sound, or null if the check has none for it. Dolby Atmos,
    /// DTS:X and DTS-HD only where the server names them.
    /// </summary>
    public static string? SoundFormat(CheckStream sound)
    {
        var codec = sound.Codec?.ToLowerInvariant() ?? string.Empty;
        // The server's own reading of the profile.
        var spatial = new MediaStream { Type = MediaStreamType.Audio, Codec = codec, Profile = sound.Profile }.AudioSpatialFormat.ToString();
        var id = codec switch
        {
            "dts" when spatial == "DTSX" => "sound.DTS_HD.DTS_X",
            "dts" when sound.Profile?.StartsWith("DTS-HD", StringComparison.OrdinalIgnoreCase) == true => "sound.DTS_HD",
            "eac3" or "truehd" when spatial == "DolbyAtmos" => "sound." + codec.ToUpperInvariant() + Atmos,
            _ when codec.StartsWith("pcm_", StringComparison.Ordinal) => "sound.PCM",
            _ => "sound." + codec.ToUpperInvariant(),
        };
        return PlaceOf(id) >= 0 ? id : null;
    }

    /// <summary>
    /// How much a device needs beside the format under test, 0 the least: who
    /// tests a sound needs a picture almost every device shows, and the other
    /// way round. Otherwise a rare picture would keep a device from the sound.
    /// </summary>
    public static (int ForPicture, int ForSound) Demands(uint mask)
    {
        var sound = HasAny(mask, "sound.AAC", "sound.AC3", "sound.EAC3") ? 0
            : HasAny(mask, "sound.EAC3.ATMOS", "sound.FLAC", "sound.OPUS", "sound.PCM") ? 1 : 2;
        var picture = HasAny(mask, "picture.H264.SDR", "picture.HEVC.SDR") ? 0
            : HasAny(mask, "picture.HEVC.SDR.4K", "picture.HEVC.HDR10") ? 1 : 2;
        return (sound, picture);
    }

    private static bool HasAny(uint mask, params string[] ids) => ids.Any(id => Has(mask, PlaceOf(id)));
}
