// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Plugin.StealthFin.Configuration;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

public class PrerenderParallelismTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(8, 4)]
    [InlineData(16, 8)]
    [InlineData(0, 1)]
    public void MaxIsHalfTheCoresAndAtLeastOne(int cores, int expected)
        => Assert.Equal(expected, PluginConfiguration.MaxParallelismFor(cores));

    [Theory]
    [InlineData(-5, 8, 1)]
    [InlineData(0, 8, 1)]
    [InlineData(1, 8, 1)]
    [InlineData(3, 8, 3)]
    [InlineData(4, 8, 4)]
    [InlineData(9, 8, 4)]
    [InlineData(4, 2, 1)]
    [InlineData(2, 4, 2)]
    [InlineData(3, 4, 2)]
    public void ClampStaysInOneToHalfTheCores(int value, int cores, int expected)
        => Assert.Equal(expected, PluginConfiguration.ClampParallelism(value, cores));

    [Fact]
    public void DefaultStaysGentle() => Assert.Equal(1, new PluginConfiguration().PrerenderParallelism);
}
