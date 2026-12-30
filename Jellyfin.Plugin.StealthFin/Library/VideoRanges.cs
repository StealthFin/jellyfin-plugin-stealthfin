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

    // What the server stored per item, kept until the library reports a change; see RangeCache.
    private readonly RangeCache _cache = new();

    // Only one reader fills the cache at a time; a second request waits and then finds it filled.
    private readonly SemaphoreSlim _reader = new(1, 1);

    public VideoRanges(ILibraryManager libraryManager, IServiceProvider services, ILogger<VideoRanges> logger)
    {
        _libraryManager = libraryManager;
        _services = services;
        _logger = logger;
        _libraryManager.ItemAdded += OnItemChanged;
        _libraryManager.ItemUpdated += OnItemChanged;
        _libraryManager.ItemRemoved += OnItemRemoved;
    }

    public void Dispose()
    {
        _libraryManager.ItemAdded -= OnItemChanged;
        _libraryManager.ItemUpdated -= OnItemChanged;
        _libraryManager.ItemRemoved -= OnItemRemoved;
        _reader.Dispose();
    }

    private void OnItemChanged(object? sender, ItemChangeEventArgs e) => _cache.Changed(e.Item.Id);

    private void OnItemRemoved(object? sender, ItemChangeEventArgs e)
    {
        switch (e.Item)
        {
            case Series:
                _cache.SeriesRemoved(e.Item.Id);
                break;
            case Folder:
                _cache.FolderRemoved();
                break;
            default:
                _cache.Changed(e.Item.Id);
                break;
        }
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

    internal static VideoRangeType RangeTypeOf(StreamColor s) => new MediaStream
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
    /// The ids of the libraries the account may see; only these count as
    /// <c>parentId</c>. A folder inside a library, the root and anything else
    /// is treated like a library the account cannot see.
    /// </summary>
    public HashSet<Guid> LibrariesOf(User user) =>
        _libraryManager.GetUserRootFolder().GetChildren(user, true).Select(f => f.Id).ToHashSet();

    /// <summary>
    /// The films and episodes below the given libraries that the account may
    /// see, each with its range kind, then the series pairs (see
    /// <see cref="WithSeries"/>); items without a known range are left out.
    /// Ids that are no library of the account are skipped without a word.
    /// </summary>
    public async Task<Result> ForAsync(User user, IReadOnlyList<Guid> parentIds, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var allowed = LibrariesOf(user);
        var ids = new List<Guid>();
        var seen = new HashSet<Guid>();
        var served = new List<Guid>();
        foreach (var parentId in parentIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!allowed.Contains(parentId) || served.Contains(parentId))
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

        // What is kept is taken once, here; the answer is built from this copy.
        var (entries, missing) = _cache.Look(ids);
        var source = "memory";
        if (missing.Count > 0)
        {
            (var fresh, source) = await FillAsync(missing, cancellationToken).ConfigureAwait(false);
            foreach (var (id, entry) in fresh)
            {
                entries[id] = entry;
            }
        }

        // Only the items this account may see (ids) are looked at from here on.
        var ranged = new List<(Guid Id, string Kind, Guid? SeriesId)>(ids.Count);
        foreach (var id in ids)
        {
            if (entries.TryGetValue(id, out var entry) && entry.Kind is not null)
            {
                ranged.Add((id, entry.Kind, entry.SeriesId));
            }
        }

        var visibleSeries = new Dictionary<Guid, bool>();
        var items = WithSeries(ranged, seriesId =>
        {
            if (!visibleSeries.TryGetValue(seriesId, out var visible))
            {
                visible = _libraryManager.GetItemById(seriesId) is { } series && series.IsVisibleStandalone(user);
                visibleSeries[seriesId] = visible;
            }

            return visible;
        });

        _logger.LogDebug(
            "StealthFin: video ranges of {Items} items ({Ranged} with a range, {Read} read) in {Ms} ms (items {ItemsMs} ms, read via {Source})",
            ids.Count,
            ranged.Count,
            missing.Count,
            (int)watch.Elapsed.TotalMilliseconds,
            (int)itemsMs,
            source);
        return new Result(served, items, source, watch.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// Reads the given items from the server's stored data, one reader at a
    /// time. Items another reader has filled in the meantime are not read again.
    /// </summary>
    private async Task<(Dictionary<Guid, RangeEntry> Entries, string Source)> FillAsync(List<Guid> wanted, CancellationToken cancellationToken)
    {
        await _reader.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var (entries, missing) = _cache.Look(wanted);
            if (missing.Count == 0)
            {
                return (entries, "memory");
            }

            string source;
            Dictionary<Guid, RangeEntry>? fresh = null;
            _cache.BeginRead();
            try
            {
                (fresh, source) = await ReadAsync(missing, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _cache.EndRead(fresh);
            }

            foreach (var (id, entry) in fresh)
            {
                entries[id] = entry;
            }

            return (entries, source);
        }
        finally
        {
            _reader.Release();
        }
    }

    /// <summary>
    /// An entry for every given item, also those without a video stream. In
    /// two queries through the server's database context (the video streams;
    /// the series of the episodes) when the server offers it, otherwise one
    /// query per item through the server's own repositories.
    /// </summary>
    private async Task<(Dictionary<Guid, RangeEntry> Entries, string Source)> ReadAsync(List<Guid> ids, CancellationToken cancellationToken)
    {
        var factory = _services.GetService<IDbContextFactory<JellyfinDbContext>>();
        List<StreamColor> streams;
        Dictionary<Guid, Guid?> series;
        string source;
        if (factory is not null)
        {
            try
            {
                (streams, series) = await ReadFromDatabaseAsync(factory, ids, cancellationToken).ConfigureAwait(false);
                source = "database";
                return (Build(ids, streams, series), source);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.LogWarning(e, "StealthFin: video streams not readable in one query, reading them per item");
            }
        }

        (streams, series) = ReadPerItem(ids, cancellationToken);
        return (Build(ids, streams, series), "per-item");
    }

    /// <summary>The entries of the given items from their video streams and series.</summary>
    public static Dictionary<Guid, RangeEntry> Build(IEnumerable<Guid> ids, IEnumerable<StreamColor> streams, IReadOnlyDictionary<Guid, Guid?> series)
    {
        var first = FirstPerItem(streams);
        var entries = new Dictionary<Guid, RangeEntry>();
        foreach (var id in ids)
        {
            var kind = first.TryGetValue(id, out var s) ? KindOf(s) : null;
            entries[id] = new RangeEntry(kind, series.TryGetValue(id, out var seriesId) && seriesId != Guid.Empty ? seriesId : null);
        }

        return entries;
    }

    private static async Task<(List<StreamColor> Streams, Dictionary<Guid, Guid?> Series)> ReadFromDatabaseAsync(
        IDbContextFactory<JellyfinDbContext> factory,
        List<Guid> ids,
        CancellationToken cancellationToken)
    {
        var context = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var streams = new List<StreamColor>(ids.Count);
            var series = new Dictionary<Guid, Guid?>();
            // Chunks keep the parameter list of one statement small.
            foreach (var chunk in ids.Chunk(2000))
            {
                streams.AddRange(await context.MediaStreamInfos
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
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false));
                foreach (var row in await context.BaseItems
                    .AsNoTracking()
                    .Where(i => chunk.Contains(i.Id) && i.SeriesId != null)
                    .Select(i => new { i.Id, i.SeriesId })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    series[row.Id] = row.SeriesId;
                }
            }

            return (streams, series);
        }
    }

    private (List<StreamColor> Streams, Dictionary<Guid, Guid?> Series) ReadPerItem(List<Guid> ids, CancellationToken cancellationToken)
    {
        var repository = _services.GetRequiredService<IMediaStreamRepository>();
        var streams = new List<StreamColor>(ids.Count);
        var series = new Dictionary<Guid, Guid?>();
        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_libraryManager.GetItemById(id) is Episode episode)
            {
                series[id] = episode.SeriesId;
            }

            foreach (var s in repository.GetMediaStreams(new MediaStreamQuery { ItemId = id, Type = MediaStreamType.Video }))
            {
                streams.Add(new StreamColor(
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

        return (streams, series);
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
