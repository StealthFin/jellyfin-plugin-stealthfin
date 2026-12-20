// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Text.Json;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Images;

/// <summary>
/// Fills the server's resized-image cache with the sizes the app asks for, so a
/// client gets a ready image and nothing is resized on the first view.
///
/// Each variant goes through <see cref="IImageProcessor.ProcessImage"/> with the
/// options the server's image endpoint builds for the same query (maxWidth,
/// quality, image index, no blur or background, and the output formats of a
/// client that sends no Accept header, which the app does not).
/// Steps at or above the original's width are skipped (the server serves the
/// original there) when the width is known. The processor names its cache
/// file from the source image, size, quality, date modified and output format,
/// so the endpoint later finds this very file.
///
/// New and changed items are collected from the library events and rendered
/// once the library has been quiet for a while; the scheduled task checks all.
/// </summary>
public sealed class ImagePrerenderer : IHostedService, IDisposable
{
    private static readonly BaseItemKind[] Kinds =
    [
        BaseItemKind.Movie,
        BaseItemKind.Series,
        BaseItemKind.Season,
        BaseItemKind.Episode,
        BaseItemKind.BoxSet,
    ];

    private static readonly ImageType[] Types = [ImageType.Primary, ImageType.Thumb, ImageType.Backdrop];

    /// <summary>
    /// The output formats of a request without <c>image/webp</c> in Accept, as the
    /// server's endpoint lists them (webp only when the client names it, then
    /// jpeg and png). The app's image loaders do not name webp.
    /// </summary>
    private static readonly ImageFormat[] ClientFormats = [ImageFormat.Jpg, ImageFormat.Png];

    private static readonly TimeSpan QuietFor = TimeSpan.FromSeconds(60);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly ILibraryManager _libraryManager;
    private readonly IImageProcessor _imageProcessor;
    private readonly ILogger<ImagePrerenderer> _logger;
    private readonly string _stateFile;
    private readonly object _stateLock = new();
    private readonly ConcurrentDictionary<Guid, byte> _pending = new();
    private readonly SemaphoreSlim _runLock = new(1, 1);
    private PrerenderState _state;
    private Timer? _timer;
    private DateTime _lastEvent;
    private CancellationTokenSource? _stopping;

    public ImagePrerenderer(
        ILibraryManager libraryManager,
        IImageProcessor imageProcessor,
        IApplicationPaths paths,
        ILogger<ImagePrerenderer> logger)
    {
        _libraryManager = libraryManager;
        _imageProcessor = imageProcessor;
        _logger = logger;
        var folder = Path.Combine(paths.DataPath, "StealthFin");
        Directory.CreateDirectory(folder);
        _stateFile = Path.Combine(folder, "prerender-state.json");
        _state = Load();
    }

    private static bool Enabled => Plugin.Instance?.Configuration.PrerenderEnabled ?? true;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stopping = new CancellationTokenSource();
        _libraryManager.ItemAdded += OnItemChanged;
        _libraryManager.ItemUpdated += OnItemChanged;
        _timer = new Timer(_ => _ = TickAsync(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnItemChanged;
        _libraryManager.ItemUpdated -= OnItemChanged;
        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        _stopping?.Cancel();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _stopping?.Dispose();
        _runLock.Dispose();
    }

    private void OnItemChanged(object? sender, ItemChangeEventArgs e)
    {
        if (!Enabled || e.Item is null || e.Item.IsVirtualItem || !IsWanted(e.Item))
        {
            return;
        }

        _pending[e.Item.Id] = 0;
        _lastEvent = DateTime.UtcNow;
    }

    private static bool IsWanted(BaseItem item) => item is Movie or Series or Season or Episode or BoxSet;

    private async Task TickAsync()
    {
        if (_pending.IsEmpty || DateTime.UtcNow - _lastEvent < QuietFor)
        {
            return;
        }

        if (!Enabled)
        {
            _pending.Clear();
            return;
        }

        // A nightly run takes its own turn; the new items wait and are
        // rendered right after (or are found by that run anyway).
        if (!await _runLock.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var ids = _pending.Keys.ToList();
            foreach (var id in ids)
            {
                _pending.TryRemove(id, out _);
            }

            _logger.LogInformation("StealthFin: pre-rendering images of {Count} new or changed items", ids.Count);
            await RenderItemsAsync(ids, null, _stopping?.Token ?? CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Shutting down: the state of what is done is saved.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "StealthFin: pre-rendering new items failed");
        }
        finally
        {
            _runLock.Release();
        }
    }

    /// <summary>
    /// The scheduled task: every movie, series, season, episode and collection.
    /// Renders only what is missing or whose image changed; throws only for
    /// a cancel.
    /// </summary>
    public async Task RunAllAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (!Enabled)
        {
            _logger.LogInformation("StealthFin: image pre-rendering is switched off");
            progress.Report(100);
            return;
        }

        await _runLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ids = _libraryManager.GetItemIds(new InternalItemsQuery
            {
                IncludeItemTypes = Kinds,
                IsVirtualItem = false,
                Recursive = true,
            });
            _logger.LogInformation("StealthFin: checking the images of {Count} items", ids.Count);
            var (rendered, failed) = await RenderItemsAsync(ids, progress, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("StealthFin: image check done, {Rendered} images rendered, {Failed} failed", rendered, failed);
            progress.Report(100);
        }
        finally
        {
            _runLock.Release();
        }
    }

    private async Task<(int Rendered, int Failed)> RenderItemsAsync(IReadOnlyList<Guid> ids, IProgress<double>? progress, CancellationToken ct)
    {
        var config = Plugin.Instance?.Configuration;
        var parallelism = Configuration.PluginConfiguration.ClampParallelism(config?.PrerenderParallelism ?? 1, Environment.ProcessorCount);
        var delay = TimeSpan.FromMilliseconds(Math.Clamp(config?.PrerenderDelayMs ?? 200, 0, 10000));
        var done = 0;
        var rendered = 0;
        var failed = 0;
        try
        {
            await Parallel.ForEachAsync(
                ids,
                new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = ct },
                async (id, token) =>
                {
                    var made = 0;
                    try
                    {
                        var item = _libraryManager.GetItemById(id);
                        if (item is not null && IsWanted(item) && !item.IsVirtualItem)
                        {
                            var (ok, bad) = await RenderItemAsync(item, token).ConfigureAwait(false);
                            made = ok;
                            Interlocked.Add(ref rendered, ok);
                            Interlocked.Add(ref failed, bad);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref failed);
                        _logger.LogWarning(ex, "StealthFin: pre-rendering the images of item {Id} failed", id);
                    }

                    var n = Interlocked.Increment(ref done);
                    if (progress is not null && (n % 25 == 0 || n == ids.Count))
                    {
                        progress.Report(100.0 * n / Math.Max(1, ids.Count));
                    }

                    if (n % 200 == 0)
                    {
                        Save();
                    }

                    // The pause only follows real work: checking an item that is up to date costs next to nothing.
                    if (made > 0 && delay > TimeSpan.Zero)
                    {
                        await Task.Delay(delay, token).ConfigureAwait(false);
                    }
                }).ConfigureAwait(false);
        }
        finally
        {
            // Also after a cancel: the next run resumes from here.
            Save();
        }

        return (rendered, failed);
    }

    private async Task<(int Rendered, int Failed)> RenderItemAsync(BaseItem item, CancellationToken ct)
    {
        var rendered = 0;
        var failed = 0;
        var isEpisode = item is Episode;
        var key = item.Id.ToString("N");
        foreach (var type in Types)
        {
            // Episodes show their own still; their backdrop belongs to the series.
            if (isEpisode && type is ImageType.Backdrop)
            {
                continue;
            }

            ItemImageInfo? info;
            try
            {
                info = item.GetImageInfo(type, 0);
            }
            catch (Exception)
            {
                info = null;
            }

            if (info is null || string.IsNullOrEmpty(info.Path) || !info.IsLocalFile || !File.Exists(info.Path))
            {
                continue;
            }

            var tag = _imageProcessor.GetImageCacheTag(item, info);
            var slotKey = type + "/0";
            SlotState slot;
            lock (_stateLock)
            {
                if (!_state.Items.TryGetValue(key, out var slots))
                {
                    slots = _state.Items[key] = new();
                }

                if (!slots.TryGetValue(slotKey, out slot!) || slot.Tag != tag)
                {
                    slot = slots[slotKey] = new SlotState { Tag = tag };
                }
            }

            var wanted = ImageVariants.Wanted(type, info.Width).ToList();
            lock (_stateLock)
            {
                // Forget variants of an older ladder.
                foreach (var old in slot.Files.Keys.Where(k => ImageVariants.For(type).All(v => v.Id != k)).ToList())
                {
                    slot.Files.Remove(old);
                }
            }

            foreach (var variant in wanted)
            {
                ct.ThrowIfCancellationRequested();
                string? known;
                lock (_stateLock)
                {
                    slot.Files.TryGetValue(variant.Id, out known);
                }

                // Done already: the tag is unchanged and the cache file is still there.
                if (known is not null && File.Exists(known))
                {
                    continue;
                }

                try
                {
                    var options = new ImageProcessingOptions
                    {
                        ItemId = item.Id,
                        Item = item,
                        Image = info,
                        ImageIndex = 0,
                        MaxWidth = variant.MaxWidth,
                        Quality = variant.Quality,
                        SupportedOutputFormats = ClientFormats,
                    };
                    var (path, _, _) = await _imageProcessor.ProcessImage(options).ConfigureAwait(false);
                    lock (_stateLock)
                    {
                        slot.Files[variant.Id] = path;
                    }

                    rendered++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failed++;
                    _logger.LogWarning(ex, "StealthFin: rendering {Variant} of {Type} for '{Name}' failed", variant.Id, type, item.Name);
                }
            }
        }

        return (rendered, failed);
    }

    private PrerenderState Load()
    {
        try
        {
            if (File.Exists(_stateFile))
            {
                return JsonSerializer.Deserialize<PrerenderState>(File.ReadAllText(_stateFile), JsonOptions) ?? new();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "StealthFin: the pre-render state could not be read, starting over");
        }

        return new();
    }

    private void Save()
    {
        try
        {
            string json;
            lock (_stateLock)
            {
                json = JsonSerializer.Serialize(_state, JsonOptions);
            }

            var temp = _stateFile + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _stateFile, true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "StealthFin: the pre-render state could not be saved");
        }
    }
}
