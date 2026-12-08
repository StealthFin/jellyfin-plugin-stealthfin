// SPDX-License-Identifier: AGPL-3.0-or-later
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.StealthFin.Images;

/// <summary>
/// One size of one image the app asks the server for. The numbers are the query
/// the app builds (<c>fillWidth</c>, <c>fillHeight</c>, <c>maxWidth</c>,
/// <c>maxHeight</c>, <c>quality</c>), so the server's resized-image cache holds
/// exactly the file the app's request later looks up.
/// </summary>
public sealed record ImageVariant(
    string Id,
    int? FillWidth,
    int? FillHeight,
    int? MaxWidth,
    int? MaxHeight,
    int Quality);

/// <summary>
/// The sizes the StealthFin app requests, from the app source (repo "player"):
/// <list type="bullet">
/// <item><c>utils/jellyfin/image/getItemImageUrl.ts</c>: <c>requestPixels</c> rounds every side up to
/// <c>IMAGE_SIZE_STEP_PX</c> = 100; with width and height the request is
/// <c>fillWidth</c> + <c>fillHeight</c> + <c>maxWidth</c>/<c>maxHeight</c> = <c>MAX_IMAGE_SIDE_PX</c> (1920);
/// with a width only just <c>fillWidth</c>, with a height only just <c>fillHeight</c>
/// (a logo, at most <c>MAX_LOGO_HEIGHT_PX</c> = 600). Quality: Backdrop 80
/// (<c>BACKDROP_IMAGE_QUALITY</c>), everything else 90 (<c>IMAGE_QUALITY</c>), both in <c>constants/Images.ts</c>.</item>
/// <item><c>components/tv/TVPosterCard.tsx</c> and the TV grid (N66): portrait card width
/// <c>TVPosterSizes.poster</c> = 300 and landscape card width 470 at 1080p, scaled by <c>scaleSize</c>
/// and the pixel ratio: 300 px poster and 500x300 landscape on Android TV (960x540 at 2x) and tvOS.</item>
/// <item><c>components/cards/CardData.ts</c> (phone rows): portrait card 118 dp, landscape 200 dp, at 2x
/// and 3x: posters 300 and 400 px wide, landscape 400x300 and 600x400.</item>
/// <item><c>components/ItemContent.tv.tsx</c> (detail page): poster 0.22 of the window width, episode 0.35,
/// that is 500x700 (poster) and 700x400 (episode still).</item>
/// <item><c>components/home/TVHomeBackdrop.tsx</c>: backdrop covers the window, 2000x1100 px.</item>
/// <item><c>components/series/TVSeriesHeader.tsx</c>, <c>ItemContent.tsx</c>: logo <c>LOGO_HEIGHT</c> = 130 dp
/// at 1x/2x/3x: 200, 300 and 400 px high.</item>
/// </list>
/// Phones and tablets with other windows or pixel ratios ask for other sizes
/// from the same 100 px steps; those are made on first view as before.
/// </summary>
public static class ImageVariants
{
    private const int MaxSide = 1920;
    private const int PosterQuality = 90;
    private const int BackdropQuality = 80;

    private static ImageVariant Fill(string id, int w, int h, int quality) => new(id, w, h, MaxSide, MaxSide, quality);

    /// <summary>Primary image of a movie, series, season or collection.</summary>
    public static readonly IReadOnlyList<ImageVariant> Poster =
    [
        new("p300", 300, null, null, null, PosterQuality),
        new("p400", 400, null, null, null, PosterQuality),
        new("p500", 500, null, null, null, PosterQuality),
        Fill("p500x700", 500, 700, PosterQuality),
    ];

    /// <summary>Landscape card: a Thumb, or the Primary still of an episode.</summary>
    public static readonly IReadOnlyList<ImageVariant> Landscape =
    [
        Fill("l500x300", 500, 300, PosterQuality),
        Fill("l400x300", 400, 300, PosterQuality),
        Fill("l600x400", 600, 400, PosterQuality),
        Fill("l700x400", 700, 400, PosterQuality),
    ];

    /// <summary>Backdrop covering the window, and the Backdrop as a landscape card (quality 80).</summary>
    public static readonly IReadOnlyList<ImageVariant> Backdrop =
    [
        Fill("b2000x1100", 2000, 1100, BackdropQuality),
        Fill("bl500x300", 500, 300, BackdropQuality),
        Fill("bl400x300", 400, 300, BackdropQuality),
        Fill("bl600x400", 600, 400, BackdropQuality),
    ];

    /// <summary>Title logo, by height (no maximums when the app sends only a height).</summary>
    public static readonly IReadOnlyList<ImageVariant> Logo =
    [
        new("g200", null, 200, null, null, PosterQuality),
        new("g300", null, 300, null, null, PosterQuality),
        new("g400", null, 400, null, null, PosterQuality),
    ];

    /// <summary>The variants for an image of this type on an item of this kind.</summary>
    public static IReadOnlyList<ImageVariant> For(ImageType type, bool isEpisode) => type switch
    {
        ImageType.Primary => isEpisode ? Landscape : Poster,
        ImageType.Thumb => Landscape,
        ImageType.Backdrop => Backdrop,
        ImageType.Logo => Logo,
        _ => [],
    };
}
