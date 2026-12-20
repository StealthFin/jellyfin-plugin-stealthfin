// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Plugin.StealthFin.Images;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

public class ImageVariantsTests
{
    [Theory]
    [InlineData(ImageType.Primary, new[] { 128, 192, 256, 320, 384, 448, 512, 640 })]
    [InlineData(ImageType.Thumb, new[] { 192, 256, 320, 384, 448, 576, 704 })]
    [InlineData(ImageType.Backdrop, new[] { 256, 384, 576, 704, 960, 1280, 1920 })]
    public void Ladder_is_the_apps(ImageType type, int[] widths)
    {
        var v = ImageVariants.For(type);
        Assert.Equal(widths, v.Select(x => x.MaxWidth).ToArray());
        Assert.All(v, x => Assert.Equal(90, x.Quality));
        Assert.Equal(v.Count, v.Select(x => x.Id).Distinct().Count());
    }

    [Theory]
    [InlineData(ImageType.Logo)]
    [InlineData(ImageType.Banner)]
    [InlineData(ImageType.Art)]
    public void Other_types_are_not_rendered(ImageType type) => Assert.Empty(ImageVariants.For(type));

    [Fact]
    public void Steps_at_or_above_the_original_are_skipped()
    {
        Assert.Equal(new[] { 128, 192, 256, 320 }, ImageVariants.Wanted(ImageType.Primary, 384).Select(x => x.MaxWidth).ToArray());
        Assert.Equal(new[] { 128, 192 }, ImageVariants.Wanted(ImageType.Primary, 193).Select(x => x.MaxWidth).ToArray());
        Assert.Empty(ImageVariants.Wanted(ImageType.Primary, 128));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Unknown_width_renders_all_steps(int width) =>
        Assert.Equal(8, ImageVariants.Wanted(ImageType.Primary, width).Count());
}
