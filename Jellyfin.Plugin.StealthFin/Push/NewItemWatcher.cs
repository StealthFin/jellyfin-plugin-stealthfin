// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.StealthFin.Store;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Push;

/// <summary>
/// Tells people about new films and episodes, and about titles they waited for.
///
/// Items are collected when the library adds them and sent once the library
/// has been quiet for a while (<c>NewItemDelaySeconds</c>), so the metadata
/// (name, TMDB id) is there and a whole season comes as one notification.
/// </summary>
public sealed class NewItemWatcher : IHostedService, IDisposable
{
    private const int MostSingleMovies = 3;

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;
    private readonly UserStore _store;
    private readonly Notifier _notifier;
    private readonly ILogger<NewItemWatcher> _logger;
    private readonly ConcurrentDictionary<Guid, byte> _pending = new();
    private readonly SemaphoreSlim _flushLock = new(1, 1);
    private Timer? _timer;
    private DateTime _lastAdded;

    public NewItemWatcher(
        ILibraryManager libraryManager,
        IUserManager userManager,
        IUserDataManager userDataManager,
        UserStore store,
        Notifier notifier,
        ILogger<NewItemWatcher> logger)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _userDataManager = userDataManager;
        _store = store;
        _notifier = notifier;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded += OnItemAdded;
        _timer = new Timer(_ => _ = TickAsync(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnItemAdded;
        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _flushLock.Dispose();
    }

    private void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is (Movie or Episode) and { IsVirtualItem: false })
        {
            _pending[e.Item.Id] = 0;
            _lastAdded = DateTime.UtcNow;
        }
    }

    private static TimeSpan Delay() =>
        TimeSpan.FromSeconds(Math.Clamp(Plugin.Instance?.Configuration.NewItemDelaySeconds ?? 120, 1, 3600));

    private async Task TickAsync()
    {
        if (!await _flushLock.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (!FcmClient.IsConfigured)
            {
                _pending.Clear();
                return;
            }

            if (!_pending.IsEmpty && DateTime.UtcNow - _lastAdded >= Delay())
            {
                var ids = _pending.Keys.ToList();
                foreach (var id in ids)
                {
                    _pending.TryRemove(id, out _);
                }

                await FlushAsync(ids).ConfigureAwait(false);
            }

            await TellArrivedAfterPauseAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "StealthFin: sending new-item notifications failed");
        }
        finally
        {
            _flushLock.Release();
        }
    }

    private async Task FlushAsync(List<Guid> ids)
    {
        var items = ids.Select(_libraryManager.GetItemById).OfType<BaseItem>().ToList();
        if (items.Count == 0)
        {
            return;
        }

        foreach (var userId in _userManager.GetUsersIds())
        {
            if (_userManager.GetUserById(userId) is not User user)
            {
                continue;
            }

            var visible = items.Where(i => i.IsVisible(user, false)).ToList();
            if (visible.Count == 0)
            {
                continue;
            }

            // Titles the person waited for come as their own notification.
            var awaitedHits = MatchAwaited(user.Id, visible);
            foreach (var (title, item) in awaitedHits)
            {
                await SendAwaitedAsync(user.Id, title, item).ConfigureAwait(false);
            }

            var hitIds = awaitedHits.Select(h => h.Item.Id).ToHashSet();
            var seriesHit = awaitedHits.Select(h => h.Item).OfType<Episode>().Select(e => e.SeriesId).ToHashSet();
            var rest = visible.Where(i => !hitIds.Contains(i.Id) && !(i is Episode ep && seriesHit.Contains(ep.SeriesId))).ToList();
            if (rest.Count == 0 || !_notifier.Wants(user.Id, "itemAdded"))
            {
                continue;
            }

            var choices = _store.Read(user.Id, d => d.Choices);
            rest = rest.Where(i => !InMutedLibrary(i, choices)).ToList();

            var movies = rest.OfType<Movie>().ToList();
            await SendMoviesAsync(user.Id, movies).ConfigureAwait(false);

            foreach (var series in rest.OfType<Episode>().Where(e => !e.SeriesId.Equals(Guid.Empty)).GroupBy(e => e.SeriesId))
            {
                if (choices.MutedShows.Contains(series.Key.ToString("N")) || !Follows(user, series.Key, choices.Follow))
                {
                    continue;
                }

                await SendEpisodesAsync(user.Id, series.OrderBy(e => e.ParentIndexNumber).ThenBy(e => e.IndexNumber).ToList()).ConfigureAwait(false);
            }
        }
    }

    private bool InMutedLibrary(BaseItem item, StoredChoices choices) =>
        choices.MutedLibraries.Count > 0
        && _libraryManager.GetCollectionFolders(item).Any(f => choices.MutedLibraries.Contains(f.Id.ToString("N")));

    /// <summary>
    /// Whether the person follows the show: a favourite, or one they started,
    /// as they chose. With both choices off, every show counts.
    /// </summary>
    private bool Follows(User user, Guid seriesId, FollowChoice follow)
    {
        if (!follow.Favorites && !follow.Started)
        {
            return true;
        }

        if (_libraryManager.GetItemById(seriesId) is not Series series)
        {
            return false;
        }

        if (follow.Favorites && _userDataManager.GetUserData(user, series)?.IsFavorite == true)
        {
            return true;
        }

        return follow.Started && _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            AncestorIds = new[] { seriesId },
            IncludeItemTypes = new[] { BaseItemKind.Episode },
            IsPlayed = true,
            Limit = 1,
            Recursive = true,
        }).Count > 0;
    }

    private List<(AwaitedTitle Title, BaseItem Item)> MatchAwaited(Guid userId, List<BaseItem> items)
    {
        var awaited = _store.Read(userId, d => d.Awaited.Where(a => !a.Arrived).ToList());
        if (awaited.Count == 0)
        {
            return new();
        }

        var hits = new List<(AwaitedTitle, BaseItem)>();
        foreach (var a in awaited)
        {
            BaseItem? hit = a.MediaType == "movie"
                ? items.OfType<Movie>().FirstOrDefault(m => HasId(m, "Tmdb", a.TmdbId))
                : items.OfType<Episode>().FirstOrDefault(e => e.Series is Series s && (HasId(s, "Tmdb", a.TmdbId) || (a.TvdbId is int t && HasId(s, "Tvdb", t))));
            if (hit is not null)
            {
                hits.Add((a, hit));
            }
        }

        return hits;
    }

    private static bool HasId(BaseItem item, string provider, int id) =>
        item.ProviderIds is { } ids && ids.TryGetValue(provider, out var value) && value == id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private async Task SendAwaitedAsync(Guid userId, AwaitedTitle title, BaseItem item)
    {
        var paused = _store.Read(userId, d => Notifier.IsPaused(d.Choices));
        if (paused)
        {
            // Told once the pause is over (TellArrivedAfterPauseAsync).
            _store.Write(userId, d =>
            {
                foreach (var a in d.Awaited.Where(x => x.MediaType == title.MediaType && x.TmdbId == title.TmdbId))
                {
                    a.Arrived = true;
                    a.ArrivedItemId = item is Episode ep ? ep.SeriesId.ToString("N") : item.Id.ToString("N");
                }

                return 0;
            });
            return;
        }

        await _notifier.SendAsync(userId, "awaitedTitle", lang => AwaitedNote(lang, title, item)).ConfigureAwait(false);
        _store.Write(userId, d => d.Awaited.RemoveAll(x => x.MediaType == title.MediaType && x.TmdbId == title.TmdbId));
    }

    private async Task TellArrivedAfterPauseAsync()
    {
        foreach (var userId in _userManager.GetUsersIds())
        {
            var arrived = _store.ReadIfExists(userId, d => Notifier.IsPaused(d.Choices) ? new List<AwaitedTitle>() : d.Awaited.Where(a => a.Arrived).ToList());
            if (arrived is null || arrived.Count == 0)
            {
                continue;
            }

            foreach (var title in arrived)
            {
                var item = Guid.TryParse(title.ArrivedItemId, out var id) ? _libraryManager.GetItemById(id) : null;
                await _notifier.SendAsync(userId, "awaitedTitle", lang => AwaitedNote(lang, title, item)).ConfigureAwait(false);
                _store.Write(userId, d => d.Awaited.RemoveAll(x => x.MediaType == title.MediaType && x.TmdbId == title.TmdbId));
            }
        }
    }

    private static Note AwaitedNote(string? lang, AwaitedTitle title, BaseItem? item)
    {
        var data = new Dictionary<string, object?>();
        switch (item)
        {
            case Movie m:
                data["type"] = "movie";
                data["id"] = m.Id.ToString("N");
                break;
            case Episode e:
                data["type"] = "episode";
                data["seriesId"] = e.SeriesId.ToString("N");
                data["seasonIndex"] = e.ParentIndexNumber;
                break;
            case Series s:
                data["type"] = "episode";
                data["seriesId"] = s.Id.ToString("N");
                break;
        }

        return new Note(
            PushTexts.Get(lang, "awaited", title.Title),
            PushTexts.Get(lang, "awaitedBody"),
            "new-content",
            "general",
            data,
            $"awaited-{title.MediaType}-{title.TmdbId}");
    }

    private Task SendMoviesAsync(Guid userId, List<Movie> movies)
    {
        if (movies.Count == 0)
        {
            return Task.CompletedTask;
        }

        if (movies.Count <= MostSingleMovies)
        {
            return Task.WhenAll(movies.Select(m => _notifier.SendAsync(userId, "itemAdded", lang => new Note(
                PushTexts.Get(lang, "newMovie"),
                m.ProductionYear is int y ? $"{m.Name} ({y})" : m.Name,
                "new-content",
                "general",
                new Dictionary<string, object?> { ["type"] = "movie", ["id"] = m.Id.ToString("N") },
                "movie-" + m.Id.ToString("N")))));
        }

        var names = string.Join(", ", movies.Take(MostSingleMovies).Select(m => m.Name));
        return _notifier.SendAsync(userId, "itemAdded", lang => new Note(
            PushTexts.Get(lang, "newMovies", movies.Count),
            PushTexts.Get(lang, "newMoviesBody", names),
            "new-content",
            "general",
            new Dictionary<string, object?>()));
    }

    private Task SendEpisodesAsync(Guid userId, List<Episode> episodes)
    {
        var first = episodes[0];
        var seriesId = first.SeriesId.ToString("N");
        var data = new Dictionary<string, object?>
        {
            ["type"] = "episode",
            ["seriesId"] = seriesId,
            ["seasonIndex"] = first.ParentIndexNumber,
        };
        if (episodes.Count == 1)
        {
            data["id"] = first.Id.ToString("N");
        }

        return _notifier.SendAsync(userId, "itemAdded", lang => new Note(
            episodes.Count == 1
                ? PushTexts.Get(lang, "newEpisode", first.SeriesName)
                : PushTexts.Get(lang, "newEpisodes", episodes.Count, first.SeriesName),
            episodes.Count == 1
                ? $"S{first.ParentIndexNumber ?? 0:00}E{first.IndexNumber ?? 0:00} · {first.Name}"
                : string.Join(", ", episodes.Take(4).Select(e => $"S{e.ParentIndexNumber ?? 0:00}E{e.IndexNumber ?? 0:00}")) + (episodes.Count > 4 ? " …" : string.Empty),
            "new-content",
            "episode",
            data,
            "series-" + seriesId));
    }
}
