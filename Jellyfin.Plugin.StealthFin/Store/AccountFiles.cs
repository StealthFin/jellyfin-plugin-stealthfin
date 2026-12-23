// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Store;

/// <summary>
/// Keeps one JSON file per account under the plugin's data folder. All access
/// goes through <see cref="Read{TResult}"/> and <see cref="Write{TResult}"/>, which hold a
/// per-account lock, so concurrent requests never see half a change.
/// </summary>
/// <typeparam name="T">What the file holds.</typeparam>
public abstract class AccountFiles<T>
    where T : class, new()
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
    };

    private readonly string _folder;
    private readonly string _ending;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, object> _locks = new();
    private readonly ConcurrentDictionary<Guid, T> _cache = new();

    /// <param name="folder">Where the files are.</param>
    /// <param name="ending">What follows the account's id in the name of its file.</param>
    /// <param name="logger">The log.</param>
    protected AccountFiles(string folder, string ending, ILogger logger)
    {
        _folder = folder;
        _ending = ending;
        Directory.CreateDirectory(_folder);
        _logger = logger;
    }

    /// <summary>Reads the account's data under its lock.</summary>
    public TResult Read<TResult>(Guid userId, Func<T, TResult> read)
    {
        lock (LockFor(userId))
        {
            return read(Load(userId));
        }
    }

    /// <summary>
    /// Changes the account's data under its lock and saves it. If that fails,
    /// the change is gone as a whole: the next reader gets what the file holds.
    /// </summary>
    /// <param name="userId">The account.</param>
    /// <param name="change">Changes the data.</param>
    /// <param name="isChanged">Whether there is something to save, by default always.</param>
    /// <typeparam name="TResult">What the change answers.</typeparam>
    /// <returns>The answer of <paramref name="change"/>.</returns>
    public TResult Write<TResult>(Guid userId, Func<T, TResult> change, Func<TResult, bool>? isChanged = null)
    {
        lock (LockFor(userId))
        {
            var data = Load(userId);
            try
            {
                var result = change(data);
                if (isChanged is null || isChanged(result))
                {
                    Save(userId, data);
                }

                return result;
            }
            catch
            {
                _cache.TryRemove(userId, out _);
                throw;
            }
        }
    }

    /// <summary>Deletes everything stored for an account (account deleted).</summary>
    public void Forget(Guid userId)
    {
        lock (LockFor(userId))
        {
            _cache.TryRemove(userId, out _);
            // With the copies kept aside and what an interrupted save left.
            foreach (var file in Directory.GetFiles(_folder, Path.GetFileName(FileFor(userId)) + "*"))
            {
                File.Delete(file);
            }
        }
    }

    private object LockFor(Guid userId) => _locks.GetOrAdd(userId, _ => new object());

    private string FileFor(Guid userId) => Path.Combine(_folder, userId.ToString("N") + _ending);

    private T Load(Guid userId)
    {
        if (_cache.TryGetValue(userId, out var cached))
        {
            return cached;
        }

        var file = FileFor(userId);
        T data;
        if (File.Exists(file))
        {
            try
            {
                data = JsonSerializer.Deserialize<T>(File.ReadAllText(file), JsonOptions)
                    ?? new T();
            }
            catch (JsonException ex)
            {
                // A damaged file must not take the account's playback down. It
                // is kept aside so nothing is lost for good. A file that cannot
                // be read right now is not damaged: that error goes to the
                // caller, or the next change would replace a good file.
                _logger.LogError(ex, "StealthFin: could not read {File}, starting empty", file);
                File.Copy(file, file + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"), true);
                data = new T();
            }
        }
        else
        {
            data = new T();
        }

        _cache[userId] = data;
        return data;
    }

    private void Save(Guid userId, T data)
    {
        var file = FileFor(userId);
        var temp = file + ".tmp";
        using (var stream = File.Create(temp))
        {
            JsonSerializer.Serialize(stream, data, JsonOptions);
            stream.Flush(true);
        }

        File.Move(temp, file, true);
    }
}
