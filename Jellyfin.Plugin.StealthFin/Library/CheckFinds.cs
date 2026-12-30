// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Jellyfin.Plugin.StealthFin.Library;

/// <summary>
/// A film or episode the search found, with one of its files. A title with
/// several versions has one entry for each file that is good for something.
/// </summary>
/// <param name="Id">The title, as the app opens it.</param>
/// <param name="FileId">The item of the version; the same as <paramref name="Id"/> for the main one.</param>
/// <param name="Mask">The formats of the file, see <see cref="CheckFormats"/>.</param>
/// <param name="Kind">How usual the file is without looking at its formats, 0 the most: ending, film or episode, size.</param>
/// <param name="Bitrate">In bits per second, <see cref="int.MaxValue"/> if unknown.</param>
/// <param name="Doubt">Formats the file is not picked for, but that nobody should call missing because of it.</param>
public sealed record CheckFind(Guid Id, Guid FileId, uint Mask, int Kind, int Bitrate, uint Doubt = 0)
{
    /// <summary>Up to this many bits per second almost every connection keeps up; more is only taken if nothing else is there.</summary>
    private const int UsualBitrate = 40_000_000;
    private const int LargeBitrate = 80_000_000;

    /// <summary>A film that is shorter is often a clip or a sample.</summary>
    private static readonly long UsualTicks = TimeSpan.FromMinutes(40).Ticks;

    /// <summary>
    /// The least a whole film has, in bits per second for each column of the picture: 150 kbit/s at 1920, 25 at 320.
    /// Far below what even a thrifty encoder needs, so only files cut off early on (a broken copy or download) are under it.
    /// </summary>
    private const int LeastPerColumn = 80;

    /// <summary>The entry for a file, or null if it says nothing about any format.</summary>
    public static CheckFind? From(Guid titleId, bool isEpisode, CheckFile file)
    {
        var mask = CheckFormats.MaskOf(file);
        var doubt = CheckFormats.DoubtOf(file);
        // The length stands at the start of a file: one that was cut off still claims all of it, but cannot be played.
        var bySize = file is { Size: > 0, RunTimeTicks: > 0 } ? file.Size.Value * 8.0 * TimeSpan.TicksPerSecond / file.RunTimeTicks.Value : 0;
        var isCutOff = bySize > 0 && bySize < (CheckFormats.PictureOf(file)?.Width ?? 0) * (double)LeastPerColumn;
        if (mask == 0 || isCutOff || CheckFormats.EndingRank(file.Path) is not int ending)
        {
            return (mask | doubt) == 0 ? null : new CheckFind(titleId, file.Id, 0, 0, int.MaxValue, mask | doubt);
        }

        // Two sources for the same number: whichever is higher is the careful guess.
        var rate = Math.Max(file.Bitrate ?? 0, bySize);
        var bitrate = rate <= 0 || rate >= int.MaxValue ? int.MaxValue : (int)rate;
        var size = bitrate <= UsualBitrate ? 0 : bitrate <= LargeBitrate || bitrate == int.MaxValue ? 1 : 2;
        var isShort = !isEpisode && file.RunTimeTicks < UsualTicks;
        return new CheckFind(titleId, file.Id, mask, (size * 100) + (ending * 10) + (isEpisode ? 2 : isShort ? 1 : 0), bitrate, doubt);
    }

    /// <summary>How well the file suits the test of a format, 0 the best. What the device needs beside it counts most.</summary>
    public int RankFor(int format)
    {
        var (forPicture, forSound) = CheckFormats.Demands(Mask);
        return ((CheckFormats.IsPicture(format) ? forPicture : forSound) * 1000) + Kind;
    }
}

/// <summary>
/// What one complete search found: for every format its files, the best one
/// first. Nothing in it depends on an account. It never changes; a later
/// search makes a new one.
/// </summary>
public sealed class CheckFinds
{
    private readonly CheckFind[][] _byFormat;
    private readonly CheckFind[][] _doubtful;

    public CheckFinds(IEnumerable<CheckFind> finds)
    {
        var lists = CheckFormats.All.Select(_ => new List<CheckFind>()).ToArray();
        var doubtful = CheckFormats.All.Select(_ => new List<CheckFind>()).ToArray();
        foreach (var find in finds)
        {
            foreach (var format in CheckFormats.Of(find.Mask))
            {
                lists[format].Add(find);
            }

            foreach (var format in CheckFormats.Of(find.Doubt))
            {
                doubtful[format].Add(find);
            }
        }

        // Ids break a tie, or the choice could change from one search to the next.
        _byFormat = lists.Select((list, format) => list
            .OrderBy(f => f.RankFor(format)).ThenBy(f => f.Bitrate).ThenBy(f => f.Id).ThenBy(f => f.FileId).ToArray()).ToArray();
        _doubtful = doubtful.Select(list => list.ToArray()).ToArray();
    }

    public IReadOnlyList<CheckFind> For(int format) => _byFormat[format];

    /// <summary>Files that keep a format from being called missing, see <see cref="CheckFind.Doubt"/>.</summary>
    public IReadOnlyList<CheckFind> DoubtfulFor(int format) => _doubtful[format];
}
