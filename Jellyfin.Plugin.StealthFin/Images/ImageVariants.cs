// SPDX-License-Identifier: AGPL-3.0-or-later
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.StealthFin.Images;

/// <summary>
/// One size of one image the app asks for: only <c>maxWidth</c> and
/// <c>quality</c> are set, exactly the query
/// <c>?maxWidth=&lt;step&gt;&amp;quality=90</c> the app builds, so the server's
/// resized-image cache holds the file the app's request later looks up
/// (the cache key holds maxWidth, width, fillWidth, maxHeight, quality and the
/// output format; the tag is not part of it).
/// </summary>
public sealed record ImageVariant(string Id, int MaxWidth, int Quality);

/// <summary>
/// The width ladders the StealthFin app requests (owner decision of 2026-12-20).
/// Every step is a <c>maxWidth</c> in pixels, quality 90, no height, no fill.
/// Logos are not pre-rendered.
/// </summary>
public static class ImageVariants
{
    /// <summary>The JPEG quality of every request the app sends.</summary>
    public const int Quality = 90;

    private static readonly int[] PrimarySteps = [128, 192, 256, 320, 384, 448, 512, 640];
    private static readonly int[] ThumbSteps = [192, 256, 320, 384, 448, 576, 704];
    private static readonly int[] BackdropSteps = [256, 384, 576, 704, 960, 1280, 1920];

    /// <summary>Primary image (poster; the still of an episode).</summary>
    public static readonly IReadOnlyList<ImageVariant> Primary = Ladder(PrimarySteps);

    /// <summary>Thumb image.</summary>
    public static readonly IReadOnlyList<ImageVariant> Thumb = Ladder(ThumbSteps);

    /// <summary>Backdrop image.</summary>
    public static readonly IReadOnlyList<ImageVariant> Backdrop = Ladder(BackdropSteps);

    /// <summary>The variants for an image of this type (Logo and the rest: none).</summary>
    public static IReadOnlyList<ImageVariant> For(ImageType type) => type switch
    {
        ImageType.Primary => Primary,
        ImageType.Thumb => Thumb,
        ImageType.Backdrop => Backdrop,
        _ => [],
    };

    /// <summary>
    /// The variants worth rendering for an image of this width. The server hands out the
    /// original unchanged for a <c>maxWidth</c> at or above its width (measured on
    /// Jellyfin 12.4), so those steps are skipped. A width of 0 or less means unknown:
    /// all steps.
    /// </summary>
    public static IEnumerable<ImageVariant> Wanted(ImageType type, int originalWidth) =>
        For(type).Where(v => originalWidth <= 0 || v.MaxWidth < originalWidth);

    private static IReadOnlyList<ImageVariant> Ladder(int[] steps) =>
        steps.Select(w => new ImageVariant("w" + w, w, Quality)).ToArray();
}
