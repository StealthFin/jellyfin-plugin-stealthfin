// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.StealthFin.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Plugins;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Library;

/// <summary>
/// Finds films for the formats of the device check. It goes through all films
/// and episodes in small parts with a pause between them, in the background,
/// and keeps what it found in memory. It starts by itself a while after the
/// server, and again once the library has changed and been quiet for a while;
/// the settings page can start and stop it. Whoever asks for films only ever
/// reads the last result and never waits for a search.
/// </summary>
public sealed class CheckFilmSearch : IHostedService, IDisposable
{
    /// <summary>So many titles are read at once.</summary>
    public const int Part = 500;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan QuietFor = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan BetweenSearches = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan AfterStop = TimeSpan.FromHours(1);

    private readonly ILibraryManager _libraryManager;
    private readonly CheckFilmReader _reader;
    private readonly ILogger<CheckFilmSearch> _logger;
    private readonly object _gate = new();
    private Timer? _timer;
    private CancellationTokenSource? _running;
    private Task _task = Task.CompletedTask;
    private Result? _result;
    private long _changes;
    private DateTime _lastChange = DateTime.UtcNow;
    private DateTime _notBefore = DateTime.MinValue;
    private int _done;
    private int _total;
    private bool _hasFailed;
    private bool _isStopped;

    public CheckFilmSearch(ILibraryManager libraryManager, CheckFilmReader reader, ILogger<CheckFilmSearch> logger)
    {
        _libraryManager = libraryManager;
        _reader = reader;
        _logger = logger;
    }

    /// <summary>What the last complete search found, and how many changes of the library it knew.</summary>
    private sealed record Result(CheckFinds Finds, long Changes, DateTime FinishedAt);

    /// <summary>For the settings page.</summary>
    /// <param name="FinishedAt">When the last complete search ended, null if there was none since the server started.</param>
    /// <param name="HasFailed">The last search ended with an error.</param>
    public sealed record State(bool IsRunning, int Done, int Total, DateTime? FinishedAt, bool HasFailed);

    private static PluginConfiguration? Config => Plugin.Instance?.Configuration;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded += OnItem;
        _libraryManager.ItemUpdated += OnItem;
        _libraryManager.ItemRemoved += OnItem;
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationChanged += OnConfiguration;
        }

        _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnItem;
        _libraryManager.ItemUpdated -= OnItem;
        _libraryManager.ItemRemoved -= OnItem;
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationChanged -= OnConfiguration;
        }

        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        Task task;
        lock (_gate)
        {
            _isStopped = true;
            _running?.Cancel();
            task = _task;
        }

        await Task.WhenAny(task, Task.Delay(Timeout.Infinite, cancellationToken)).ConfigureAwait(false);
    }

    public void Dispose() => _timer?.Dispose();

    private void OnItem(object? sender, ItemChangeEventArgs e)
    {
        // A removed folder may have taken films along.
        if (e.Item is Video or Folder { IsVirtualItem: false })
        {
            Changed();
        }
    }

    internal void Changed()
    {
        lock (_gate)
        {
            _changes++;
            _lastChange = DateTime.UtcNow;
        }
    }

    private void OnConfiguration(object? sender, BasePluginConfiguration e)
    {
        if (e is PluginConfiguration { DeviceCheckSearch: false })
        {
            Stop();
        }
        else
        {
            lock (_gate)
            {
                _notBefore = DateTime.MinValue;
            }
        }
    }

    private void Tick()
    {
        try
        {
            bool isDue;
            lock (_gate)
            {
                isDue = _running is null && IsDue(DateTime.UtcNow, _lastChange, _notBefore, _result?.FinishedAt, _result?.Changes != _changes);
            }

            if (isDue && Config?.DeviceCheckSearch == true && !_libraryManager.IsScanRunning)
            {
                Start();
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "StealthFin: the search for films of the device check did not start");
        }
    }

    /// <summary>Whether a search should start by itself.</summary>
    public static bool IsDue(DateTime now, DateTime lastChange, DateTime notBefore, DateTime? lastSearch, bool hasChanged) =>
        hasChanged && now >= notBefore && now - lastChange >= QuietFor && (lastSearch is null || now - lastSearch >= BetweenSearches);

    /// <summary>Starts a search in the background, unless one is running.</summary>
    /// <returns>The end of the search, for tests. It never fails.</returns>
    public Task Start()
    {
        lock (_gate)
        {
            if (_running is not null || _isStopped)
            {
                return _task;
            }

            _running = new CancellationTokenSource();
            _done = 0;
            _total = 0;
            _hasFailed = false;
            var token = _running.Token;
            return _task = Task.Run(() => RunAsync(token), CancellationToken.None);
        }
    }

    /// <summary>Stops a running search. What an earlier one found stays, and none starts by itself for a while.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            if (_running is not null)
            {
                _running.Cancel();
                _notBefore = DateTime.UtcNow + AfterStop;
            }
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        long changes;
        lock (_gate)
        {
            changes = _changes;
        }

        try
        {
            var titles = await _reader.TitlesAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _total, titles.Count);
            var finds = new List<CheckFind>();
            foreach (var part in titles.Chunk(Part))
            {
                cancellationToken.ThrowIfCancellationRequested();
                finds.AddRange(await _reader.ReadAsync(part, cancellationToken).ConfigureAwait(false));
                Interlocked.Add(ref _done, part.Length);
                await Task.Delay(Pause, cancellationToken).ConfigureAwait(false);
            }

            var result = new CheckFinds(finds);
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                _result = new Result(result, changes, DateTime.UtcNow);
            }

            _logger.LogInformation("StealthFin: looked at {Count} titles for the device check", titles.Count);
        }
        catch (OperationCanceledException)
        {
            // Stopped: the last result stays.
        }
        catch (Exception e)
        {
            _logger.LogError(e, "StealthFin: the search for films of the device check failed");
            lock (_gate)
            {
                _hasFailed = true;
                _notBefore = DateTime.UtcNow + BetweenSearches;
            }
        }
        finally
        {
            lock (_gate)
            {
                _running?.Dispose();
                _running = null;
            }
        }
    }

    public State Now()
    {
        lock (_gate)
        {
            return new State(_running is not null, Volatile.Read(ref _done), Volatile.Read(ref _total), _result?.FinishedAt, _hasFailed);
        }
    }

    /// <summary>
    /// The titles for one account, from the settings and the last result.
    /// </summary>
    /// <returns>
    /// The plan, and whether what is missing in it is certain: a search went through the
    /// whole library, and nothing has changed there since.
    /// </returns>
    public (CheckPlan Plan, bool IsCertain) For(User user, PluginConfiguration config)
    {
        Result? result;
        bool isCurrent;
        lock (_gate)
        {
            result = _result;
            isCurrent = result is not null && result.Changes == _changes;
        }

        var isOn = config.DeviceCheckSearch;
        var plan = CheckPlan.Make(
            DeviceCheckFilms.Clean(config.DeviceCheckFilms),
            DeviceCheckFilms.Choices(config.DeviceCheckChoices),
            id => _reader.MaskOf(id, user),
            id => _reader.MayPlay(id, user),
            isOn ? result?.Finds : null,
            find => _reader.TitleOf(find, user),
            _reader.IsReadable,
            () => _reader.VisibleTo(user));
        return (plan, isOn && isCurrent && !_libraryManager.IsScanRunning);
    }

    /// <summary>The best titles for one format that the account may see, each once, for the list to choose from.</summary>
    public IReadOnlyList<Guid> Suggestions(User user, int format, int most)
    {
        Result? result;
        lock (_gate)
        {
            result = _result;
        }

        // Bounded, so that an account that may see little does not make the server look through everything.
        return result?.Finds.For(format).Take(most * 10).Where(_reader.IsReadable)
            .Select(find => _reader.TitleOf(find, user)).OfType<Guid>().Distinct().Take(most).ToList() ?? [];
    }

    /// <summary>The formats of titles, for the page. Only those the account may see.</summary>
    public IReadOnlyDictionary<Guid, uint> FormatsOf(User user, IEnumerable<Guid> ids) =>
        ids.Distinct().Where(id => _reader.MayPlay(id, user)).ToDictionary(id => id, id => _reader.MaskOf(id, user));
}
