// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Diagnostics;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Library;

/// <summary>
/// The dynamic range (SDR, HDR10, HDR10+, HLG, Dolby Vision) of the films and
/// episodes of a library (and, per kind of its episodes, of each series), for the app's library filter. The server's items
/// query has no such filter and its answers carry the range only inside the
/// full stream list of every item, so the plugin reads the video streams
/// itself: one items query for the ids the account may see and one query for
/// their video streams. The range comes from the server's own
/// <see cref="MediaStream.VideoRangeType"/>. Only what the server has already
/// stored about the files is read; no file is opened. The range of an item is
/// kept in memory (not the item lists, which depend on the account) until the
/// library reports a change.
/// </summary>
public sealed class VideoRanges : IDisposable
{
    /// <summary>The item kinds the list covers.</summary>
    public static readonly BaseItemKind[] Kinds = { BaseItemKind.Movie, BaseItemKind.Episode };

    private readonly ILibraryManager _libraryManager;
    private readonly IServiceProvider _services;
    private readonly ILogger<VideoRanges> _logger;

    // The range kind and the series of an episode, per item id; a null kind means the item has a video stream but no known range.
    // Nothing here depends on an account: what an account may see is decided anew on every request.
    private readonly ConcurrentDictionary<Guid, Entry> _cache = new();
    private long _generation;

    public VideoRanges(ILibraryManager libraryManager, IServiceProvider services, ILogger<VideoRanges> logger)
    {
        _libraryManager = libraryManager;
        _services = services;
        _logger = logger;
        _libraryManager.ItemAdded += OnItemChanged;
        _libraryManager.ItemUpdated += OnItemChanged;
        _libraryManager.ItemRemoved += OnItemChanged;
    }

    public void Dispose()
    {
        _libraryManager.ItemAdded -= OnItemChanged;
        _libraryManager.ItemUpdated -= OnItemChanged;
        _libraryManager.ItemRemoved -= OnItemChanged;
    }

    /// <summary>Forgets the range of a changed item (and of a changed series, season or library, which carry no range of their own).</summary>
    private void OnItemChanged(object? sender, ItemChangeEventArgs e)
    {
        Interlocked.Increment(ref _generation);
        _cache.TryRemove(e.Item.Id, out _);
    }

    /// <summary>The range kinds the app knows, in the order it lists them.</summary>
    public static IReadOnlyList<string> KindNames { get; } = new[] { "SDR", "HDR10", "HDR10Plus", "HLG", "DV" };

    /// <summary>
    /// The kind the app filters on, for the server's range type: every valid
    /// Dolby Vision variant (with a fallback layer or an enhancement layer)
    /// counts as DV. Out-of-spec Dolby Vision (DOVIInvalid) and Unknown give
    /// null here: the server plays the former by its base layer, which only
    /// the stream can tell (<see cref="KindOf(StreamColor)"/>).
    /// </summary>
    public static string? KindOf(VideoRangeType type) => type switch
    {
        VideoRangeType.SDR => "SDR",
        VideoRangeType.HDR10 => "HDR10",
        VideoRangeType.HDR10Plus => "HDR10Plus",
        VideoRangeType.HLG => "HLG",
        VideoRangeType.DOVI
            or VideoRangeType.DOVIWithHDR10
            or VideoRangeType.DOVIWithHLG
            or VideoRangeType.DOVIWithSDR
            or VideoRangeType.DOVIWithEL
            or VideoRangeType.DOVIWithHDR10Plus
            or VideoRangeType.DOVIWithELHDR10Plus => "DV",
        _ => null,
    };

    /// <summary>
    /// The range kind of a stored video stream, worked out by the server's own
    /// <see cref="MediaStream"/> from the fields it reads for that. Dolby
    /// Vision the server marks out of spec (DOVIInvalid) is not played as
    /// Dolby Vision but by its base layer, so it is classified as that layer:
    /// the same stream without its Dolby Vision signalling, through the same
    /// server logic (PQ gives HDR10, or HDR10+ with HDR10+ metadata; HLG gives
    /// HLG; anything else SDR).
    /// </summary>
    public static string? KindOf(StreamColor s)
    {
        var type = RangeTypeOf(s);
        if (type == VideoRangeType.DOVIInvalid)
        {
            type = RangeTypeOf(s with
            {
                CodecTag = null,
                DvProfile = null,
                RpuPresentFlag = null,
                BlPresentFlag = null,
                DvBlSignalCompatibilityId = null,
            });
        }

        return KindOf(type);
    }

    private static VideoRangeType RangeTypeOf(StreamColor s) => new MediaStream
    {
        Type = MediaStreamType.Video,
        CodecTag = s.CodecTag,
        ColorTransfer = s.ColorTransfer,
        ColorSpace = s.ColorSpace,
        ColorPrimaries = s.ColorPrimaries,
        DvProfile = s.DvProfile,
        RpuPresentFlag = s.RpuPresentFlag,
        BlPresentFlag = s.BlPresentFlag,
        DvBlSignalCompatibilityId = s.DvBlSignalCompatibilityId,
        Hdr10PlusPresentFlag = s.Hdr10PlusPresentFlag,
    }.VideoRangeType;

    /// <summary>
    /// The first video stream (lowest index) per item, so every item has one
    /// range even when the file carries several video tracks.
    /// </summary>
    public static Dictionary<Guid, StreamColor> FirstPerItem(IEnumerable<StreamColor> streams)
    {
        var first = new Dictionary<Guid, StreamColor>();
        foreach (var s in streams)
        {
            if (!first.TryGetValue(s.ItemId, out var seen) || s.StreamIndex < seen.StreamIndex)
            {
                first[s.ItemId] = s;
            }
        }

        return first;
    }

    /// <summary>
    /// The films and episodes below the given libraries (or folders) that the
    /// account may see, each with its range kind; items without a known range
    /// are left out. Libraries the account cannot see are skipped.
    /// </summary>
    public Result For(User user, IReadOnlyList<Guid> parentIds)
    {
        var watch = Stopwatch.StartNew();
        var ids = new List<Guid>();
        var seen = new HashSet<Guid>();
        var served = new List<Guid>();
        foreach (var parentId in parentIds)
        {
            var parent = _libraryManager.GetItemById(parentId);
            if (parent is not Folder || !parent.IsVisibleStandalone(user))
            {
                continue;
            }

            served.Add(parentId);
            var query = new InternalItemsQuery(user)
            {
                AncestorIds = new[] { parentId },
                IncludeItemTypes = Kinds,
                IsVirtualItem = false,
                Recursive = true,
            };
            foreach (var id in _libraryManager.GetItemIds(query))
            {
                if (seen.Add(id))
                {
                    ids.Add(id);
                }
            }
        }

        var itemsMs = watch.Elapsed.TotalMilliseconds;
        // A change that arrives while the streams are read leaves the new values out of the cache.
        var generation = Interlocked.Read(ref _generation);
        var missing = ids.Where(id => !_cache.ContainsKey(id)).ToList();
        var (streams, source) = ReadVideoStreams(missing);
        var first = FirstPerItem(streams);
        var fresh = new Dictionary<Guid, Entry>(first.Count);
        foreach (var (id, s) in first)
        {
            fresh[id] = new Entry(KindOf(s), _libraryManager.GetItemById(id) is Episode episode && episode.SeriesId != Guid.Empty ? episode.SeriesId : null);
        }

        if (Interlocked.Read(ref _generation) == generation)
        {
            foreach (var (id, entry) in fresh)
            {
                _cache[id] = entry;
            }
        }

        // Only the items this account may see (ids) are looked at from here on.
        var ranged = new List<(Guid Id, string Kind, Guid? SeriesId)>(ids.Count);
        foreach (var id in ids)
        {
            if ((fresh.TryGetValue(id, out var entry) || _cache.TryGetValue(id, out entry)) && entry.Kind is not null)
            {
                ranged.Add((id, entry.Kind, entry.SeriesId));
            }
        }

        var visibleSeries = new Dictionary<Guid, bool>();
        var items = WithSeries(ranged, seriesId =>
        {
            if (!visibleSeries.TryGetValue(seriesId, out var visible))
            {
                visible = _libraryManager.GetItemById(seriesId) is { } series && series.IsVisible(user);
                visibleSeries[seriesId] = visible;
            }

            return visible;
        });

        _logger.LogDebug(
            "StealthFin: video ranges of {Items} items ({Ranged} with a range, {Read} read) in {Ms} ms (items {ItemsMs} ms, streams via {Source})",
            ids.Count,
            ranged.Count,
            missing.Count,
            (int)watch.Elapsed.TotalMilliseconds,
            (int)itemsMs,
            source);
        return new Result(served, items, source, watch.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// The video streams of the given items. In one query through the server's
    /// database context when the server offers it, otherwise one stream query
    /// per item through the server's stream repository.
    /// </summary>
    private (IReadOnlyList<StreamColor> Streams, string Source) ReadVideoStreams(List<Guid> ids)
    {
        if (ids.Count == 0)
        {
            return (Array.Empty<StreamColor>(), "memory");
        }

        var factory = _services.GetService<IDbContextFactory<JellyfinDbContext>>();
        if (factory is not null)
        {
            try
            {
                return (ReadFromDatabase(factory, ids), "database");
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.LogWarning(e, "StealthFin: video streams not readable in one query, reading them per item");
            }
        }

        return (ReadPerItem(ids), "per-item");
    }

    private static List<StreamColor> ReadFromDatabase(IDbContextFactory<JellyfinDbContext> factory, List<Guid> ids)
    {
        using var context = factory.CreateDbContext();
        var result = new List<StreamColor>(ids.Count);
        // Chunks keep the parameter list of one statement small.
        foreach (var chunk in ids.Chunk(2000))
        {
            result.AddRange(context.MediaStreamInfos
                .AsNoTracking()
                .Where(s => s.StreamType == MediaStreamTypeEntity.Video && chunk.Contains(s.ItemId))
                .Select(s => new StreamColor(
                    s.ItemId,
                    s.StreamIndex,
                    s.CodecTag,
                    s.ColorTransfer,
                    s.ColorSpace,
                    s.ColorPrimaries,
                    s.DvProfile,
                    s.RpuPresentFlag,
                    s.BlPresentFlag,
                    s.DvBlSignalCompatibilityId,
                    s.Hdr10PlusPresentFlag))
                .ToList());
        }

        return result;
    }

    private List<StreamColor> ReadPerItem(List<Guid> ids)
    {
        var repository = _services.GetRequiredService<IMediaStreamRepository>();
        var result = new List<StreamColor>(ids.Count);
        foreach (var id in ids)
        {
            foreach (var s in repository.GetMediaStreams(new MediaStreamQuery { ItemId = id, Type = MediaStreamType.Video }))
            {
                result.Add(new StreamColor(
                    id,
                    s.Index,
                    s.CodecTag,
                    s.ColorTransfer,
                    s.ColorSpace,
                    s.ColorPrimaries,
                    s.DvProfile,
                    s.RpuPresentFlag,
                    s.BlPresentFlag,
                    s.DvBlSignalCompatibilityId,
                    s.Hdr10PlusPresentFlag));
            }
        }

        return result;
    }

    /// <summary>
    /// The items followed by one pair (series id, kind) for every kind among the
    /// given episodes of a series, each pair once, in order of first
    /// appearance. A series the account may not see (<paramref name="seriesVisible"/>)
    /// gets no pair. Built only from the episodes handed in, which are the
    /// ones this account may see.
    /// </summary>
    public static List<(Guid Id, string Kind)> WithSeries(
        IReadOnlyList<(Guid Id, string Kind, Guid? SeriesId)> ranged,
        Func<Guid, bool> seriesVisible)
    {
        var items = new List<(Guid Id, string Kind)>(ranged.Count);
        var pairs = new HashSet<(Guid, string)>();
        var seriesPairs = new List<(Guid Id, string Kind)>();
        foreach (var (id, kind, seriesId) in ranged)
        {
            items.Add((id, kind));
            if (seriesId is Guid series && pairs.Add((series, kind)) && seriesVisible(series))
            {
                seriesPairs.Add((series, kind));
            }
        }

        items.AddRange(seriesPairs);
        return items;
    }

    private record Entry(string? Kind, Guid? SeriesId);

    /// <summary>The stored fields of a video stream that decide its range.</summary>
    public record StreamColor(
        Guid ItemId,
        int StreamIndex,
        string? CodecTag,
        string? ColorTransfer,
        string? ColorSpace,
        string? ColorPrimaries,
        int? DvProfile,
        int? RpuPresentFlag,
        int? BlPresentFlag,
        int? DvBlSignalCompatibilityId,
        bool? Hdr10PlusPresentFlag);

    /// <summary>The answer: the libraries served and every item with its kind.</summary>
    public record Result(IReadOnlyList<Guid> Libraries, IReadOnlyList<(Guid Id, string Kind)> Items, string Source, double Milliseconds);
}
