// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Store;

/// <summary>
/// Keeps what the plugin stores for every account (push devices, notification
/// choices, awaited titles) in one JSON file per account, under the
/// plugin's data folder. All access goes through <see cref="Read{T}"/> and
/// <see cref="Write{T}"/>, which hold a per-account lock, so concurrent
/// requests never see half a change.
/// </summary>
public class UserStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
    };

    private readonly string _folder;
    private readonly ILogger<UserStore> _logger;
    private readonly ConcurrentDictionary<Guid, object> _locks = new();
    private readonly ConcurrentDictionary<Guid, UserData> _cache = new();

    public UserStore(IApplicationPaths paths, ILogger<UserStore> logger)
    {
        _folder = Path.Combine(paths.PluginConfigurationsPath, "StealthFin");
        Directory.CreateDirectory(_folder);
        _logger = logger;
    }

    /// <summary>Reads the account's data under its lock.</summary>
    public T Read<T>(Guid userId, Func<UserData, T> read)
    {
        lock (LockFor(userId))
        {
            return read(Load(userId));
        }
    }

    /// <summary>Changes the account's data under its lock and saves it.</summary>
    public T Write<T>(Guid userId, Func<UserData, T> change)
    {
        lock (LockFor(userId))
        {
            var data = Load(userId);
            var result = change(data);
            Save(userId, data);
            return result;
        }
    }

    /// <summary>Like <see cref="Read{T}"/>, but null for an account that stored nothing.</summary>
    public T? ReadIfExists<T>(Guid userId, Func<UserData, T> read)
        where T : class
    {
        lock (LockFor(userId))
        {
            return _cache.ContainsKey(userId) || File.Exists(FileFor(userId)) ? read(Load(userId)) : null;
        }
    }

    /// <summary>
    /// Like <see cref="Write{T}"/>, but only for an account that has stored
    /// something already; saves only when <paramref name="change"/> says it changed.
    /// </summary>
    public void WriteIfExists(Guid userId, Func<UserData, int> change)
    {
        lock (LockFor(userId))
        {
            if (!_cache.ContainsKey(userId) && !File.Exists(FileFor(userId)))
            {
                return;
            }

            var data = Load(userId);
            if (change(data) > 0)
            {
                Save(userId, data);
            }
        }
    }

    /// <summary>Deletes everything stored for an account (account deleted).</summary>
    public void Forget(Guid userId)
    {
        lock (LockFor(userId))
        {
            _cache.TryRemove(userId, out _);
            var file = FileFor(userId);
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    private object LockFor(Guid userId) => _locks.GetOrAdd(userId, _ => new object());

    private string FileFor(Guid userId) => Path.Combine(_folder, userId.ToString("N") + ".json");

    private UserData Load(Guid userId)
    {
        if (_cache.TryGetValue(userId, out var cached))
        {
            return cached;
        }

        var file = FileFor(userId);
        UserData data;
        if (File.Exists(file))
        {
            try
            {
                data = JsonSerializer.Deserialize<UserData>(File.ReadAllText(file), JsonOptions)
                    ?? new UserData();
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                // A damaged file must not take the account's playback down. It
                // is kept aside so nothing is lost for good.
                _logger.LogError(ex, "StealthFin: could not read {File}, starting empty", file);
                File.Copy(file, file + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"), true);
                data = new UserData();
            }
        }
        else
        {
            data = new UserData();
        }

        _cache[userId] = data;
        return data;
    }

    private void Save(Guid userId, UserData data)
    {
        var file = FileFor(userId);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(data, JsonOptions));
        File.Move(temp, file, true);
    }
}
