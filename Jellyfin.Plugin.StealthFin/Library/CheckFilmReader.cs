// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Library;

/// <summary>
/// Reads what the server stored about the files of films and episodes, for the
/// device check. No file is opened or even looked for.
/// </summary>
public class CheckFilmReader
{
    private readonly ILibraryManager _libraryManager;
    private readonly IServiceProvider _services;
    private readonly ILogger<CheckFilmReader> _logger;

    public CheckFilmReader(ILibraryManager libraryManager, IServiceProvider services, ILogger<CheckFilmReader> logger)
    {
        _libraryManager = libraryManager;
        _services = services;
        _logger = logger;
    }

    /// <summary>A title to look at, with the items of its other versions.</summary>
    public sealed record Entry(Guid Id, bool IsEpisode, IReadOnlyList<Guid> Versions);

    /// <summary>All films, then all episodes. Missing episodes and extras are not among them.</summary>
    public virtual async Task<IReadOnlyList<Entry>> TitlesAsync(CancellationToken cancellationToken)
    {
        // The other versions are items of their own, which the server leaves out of its lists.
        var primaries = new Dictionary<Guid, Guid>();
        if (_services.GetService<IDbContextFactory<JellyfinDbContext>>() is { } factory)
        {
            var context = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                foreach (var row in await context.BaseItems.AsNoTracking()
                    .Where(i => i.PrimaryVersionId != null && !i.IsVirtualItem)
                    .Select(i => new { i.Id, i.PrimaryVersionId })
                    .ToListAsync(cancellationToken).ConfigureAwait(false))
                {
                    primaries[row.Id] = row.PrimaryVersionId!.Value;
                }
            }
        }

        return Group(Ids(BaseItemKind.Movie), Ids(BaseItemKind.Episode), primaries);
    }

    private IReadOnlyList<Guid> Ids(BaseItemKind kind) => _libraryManager.GetItemIds(new InternalItemsQuery
    {
        IncludeItemTypes = [kind],
        IsVirtualItem = false,
        Recursive = true,
    });

    /// <summary>Puts the other versions to their titles, also those that a list of the server names by themselves.</summary>
    public static IReadOnlyList<Entry> Group(IEnumerable<Guid> films, IEnumerable<Guid> episodes, IReadOnlyDictionary<Guid, Guid> primaries)
    {
        var versions = primaries.ToLookup(p => p.Value, p => p.Key);
        var seen = new HashSet<Guid>();
        return films.Select(id => (Id: id, IsEpisode: false)).Concat(episodes.Select(id => (Id: id, IsEpisode: true)))
            .Select(t => t with { Id = primaries.GetValueOrDefault(t.Id, t.Id) })
            .Where(t => seen.Add(t.Id))
            .Select(t => new Entry(t.Id, t.IsEpisode, versions[t.Id].Where(v => v != t.Id).ToList()))
            .ToList();
    }

    /// <summary>What a few titles are good for. In two queries if the server offers its database, else title by title.</summary>
    public virtual async Task<IReadOnlyList<CheckFind>> ReadAsync(IReadOnlyList<Entry> titles, CancellationToken cancellationToken)
    {
        if (_services.GetService<IDbContextFactory<JellyfinDbContext>>() is { } factory)
        {
            try
            {
                var files = await FilesAsync(factory, titles.SelectMany(t => t.Versions.Prepend(t.Id)).ToList(), cancellationToken).ConfigureAwait(false);
                return titles.SelectMany(t => t.Versions.Prepend(t.Id).Where(files.ContainsKey).Select(id => CheckFind.From(t.Id, t.IsEpisode, files[id])))
                    .OfType<CheckFind>().ToList();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.LogWarning(e, "StealthFin: files for the device check not readable in one query, reading them per item");
            }
        }

        var finds = new List<CheckFind>();
        foreach (var title in titles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_libraryManager.GetItemById(title.Id) is Video video)
            {
                finds.AddRange(FilesOf(video).Select(file => CheckFind.From(title.Id, title.IsEpisode, file)).OfType<CheckFind>());
            }
        }

        return finds;
    }

    private static async Task<Dictionary<Guid, CheckFile>> FilesAsync(
        IDbContextFactory<JellyfinDbContext> factory,
        List<Guid> ids,
        CancellationToken cancellationToken)
    {
        var context = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var items = await context.BaseItems.AsNoTracking()
                .Where(i => ids.Contains(i.Id))
                .Select(i => new { i.Id, i.Path, i.RunTimeTicks, i.Size, i.TotalBitrate })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            var streams = await context.MediaStreamInfos.AsNoTracking()
                .Where(s => ids.Contains(s.ItemId) && !s.IsExternal
                    && (s.StreamType == MediaStreamTypeEntity.Video || s.StreamType == MediaStreamTypeEntity.Audio))
                .Select(s => new
                {
                    s.ItemId,
                    Stream = new CheckStream(
                        s.StreamType == MediaStreamTypeEntity.Video,
                        s.StreamIndex,
                        s.Codec,
                        s.Profile,
                        s.Width,
                        s.BitDepth,
                        s.PixelFormat,
                        new VideoRanges.StreamColor(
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
                            s.Hdr10PlusPresentFlag)),
                })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            var byItem = streams.ToLookup(s => s.ItemId, s => s.Stream);
            return items.ToDictionary(i => i.Id, i => new CheckFile(i.Id, i.Path, i.RunTimeTicks, i.Size, i.TotalBitrate, byItem[i.Id].ToList()));
        }
    }

    /// <summary>
    /// The formats of a title that somebody chose, from those of its versions
    /// the account may see. 0 if there is no such title.
    /// </summary>
    public virtual uint MaskOf(Guid id, User user) =>
        _libraryManager.GetItemById(id) is (Movie or Episode) and Video video
            ? MaskOf(FilesOf(video), version => version == id || IsVisible(version, user))
            : 0;

    /// <summary>The formats of those files that <paramref name="maySee"/> accepts.</summary>
    public static uint MaskOf(IEnumerable<CheckFile> files, Func<Guid, bool> maySee) =>
        files.Where(file => maySee(file.Id)).Aggregate(0u, (mask, file) => mask | CheckFormats.MaskOf(file));

    private bool IsVisible(Guid id, User user) =>
        _libraryManager.GetItemById(id) is { IsVirtualItem: false } item && item.IsVisibleStandalone(user);

    private IEnumerable<CheckFile> FilesOf(Video title)
    {
        var repository = _services.GetRequiredService<IMediaStreamRepository>();
        return title.GetAllVersions().Prepend(title).DistinctBy(v => v.Id).Select(v => new CheckFile(
            v.Id,
            v.Path,
            v.RunTimeTicks,
            v.Size,
            v.TotalBitrate,
            repository.GetMediaStreams(new MediaStreamQuery { ItemId = v.Id })
                .Where(s => !s.IsExternal && s.Type is (MediaStreamType.Video or MediaStreamType.Audio))
                .Select(s => new CheckStream(
                    s.Type == MediaStreamType.Video,
                    s.Index,
                    s.Codec,
                    s.Profile,
                    s.Width,
                    s.BitDepth,
                    s.PixelFormat,
                    new VideoRanges.StreamColor(
                        v.Id,
                        s.Index,
                        s.CodecTag,
                        s.ColorTransfer,
                        s.ColorSpace,
                        s.ColorPrimaries,
                        s.DvProfile,
                        s.RpuPresentFlag,
                        s.BlPresentFlag,
                        s.DvBlSignalCompatibilityId,
                        s.Hdr10PlusPresentFlag)))
                .ToList()));
    }

    /// <summary>Whether the account may see a chosen title: a film or an episode that is there.</summary>
    public virtual bool MayPlay(Guid id, User user) =>
        _libraryManager.GetItemById(id) is (Movie or Episode) and { IsVirtualItem: false } item && item.IsVisibleStandalone(user);

    /// <summary>
    /// The title under which the account may see a found file: the title itself,
    /// or the version alone if only that lies in a library of the account. Null
    /// if it may not see the file.
    /// </summary>
    public virtual Guid? TitleOf(CheckFind find, User user) =>
        !MayPlay(find.FileId, user) ? null : find.FileId == find.Id || MayPlay(find.Id, user) ? find.Id : find.FileId;

    /// <summary>Whether a device can read a found file as it is: no disc, no placeholder, no link.</summary>
    public virtual bool IsReadable(CheckFind find) =>
        _libraryManager.GetItemById(find.FileId) is Video { VideoType: VideoType.VideoFile, IsPlaceHolder: false, IsShortcut: false, IsFileProtocol: true };

    /// <summary>All films and episodes in the libraries of the account that it may see, the other versions of titles too.</summary>
    public virtual IReadOnlySet<Guid> VisibleTo(User user)
    {
        var libraries = _libraryManager.GetUserRootFolder().GetChildren(user, true).Select(f => f.Id).ToArray();
        return libraries.Length == 0 ? new HashSet<Guid>() : _libraryManager.GetItemIds(new InternalItemsQuery(user)
        {
            AncestorIds = libraries,
            IncludeItemTypes = VideoRanges.Kinds,
            IncludeOwnedItems = true,
            IsVirtualItem = false,
            Recursive = true,
        }).ToHashSet();
    }
}
