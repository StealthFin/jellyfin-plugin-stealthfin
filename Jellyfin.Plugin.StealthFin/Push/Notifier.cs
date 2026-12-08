// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Jellyfin.Plugin.StealthFin.Store;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Push;

/// <summary>One notification, written for one language.</summary>
/// <param name="Title">First line.</param>
/// <param name="Message">Second line.</param>
/// <param name="Family">Android channel (new-content, requests, account, server-alerts).</param>
/// <param name="Category">Buttons: "episode" (pause, mute show) or "general" (pause).</param>
/// <param name="Data">What the app gets on a tap (type, id, seriesId …).</param>
/// <param name="Tag">Replaces an earlier notification with the same tag.</param>
public sealed record Note(
    string Title,
    string Message,
    string Family,
    string Category,
    IReadOnlyDictionary<string, object?> Data,
    string? Tag = null);

/// <summary>Sends a notification to an account's devices, if the account wants it.</summary>
public class Notifier
{
    private readonly UserStore _store;
    private readonly FcmClient _fcm;
    private readonly ILogger<Notifier> _logger;

    public Notifier(UserStore store, FcmClient fcm, ILogger<Notifier> logger)
    {
        _store = store;
        _fcm = fcm;
        _logger = logger;
    }

    /// <summary>Whether the account takes this event now (on, not paused, has a device).</summary>
    public bool Wants(Guid userId, string eventKey) =>
        _store.Read(userId, d =>
            d.Devices.Count > 0
            && !IsPaused(d.Choices)
            && (!d.Choices.Events.TryGetValue(eventKey, out var on) || on));

    public static bool IsPaused(StoredChoices choices) =>
        choices.Pause is { } p && (p.Until is null || p.Until > DateTime.UtcNow);

    /// <summary>Sends to every device of the account; skipped unless <see cref="Wants"/>.</summary>
    /// <returns>How many devices it reached.</returns>
    public async Task<int> SendAsync(Guid userId, string eventKey, Func<string?, Note> build, bool ignoreChoices = false)
    {
        if (!ignoreChoices && !Wants(userId, eventKey))
        {
            return 0;
        }

        var devices = _store.Read(userId, d => d.Devices.ToList());
        var reached = 0;
        foreach (var device in devices)
        {
            var note = build(device.Language);
            var data = new Dictionary<string, string>
            {
                ["title"] = note.Title,
                ["message"] = note.Message,
                ["body"] = JsonSerializer.Serialize(note.Data),
            };
            if (device.Channels >= 1)
            {
                data["channelId"] = note.Family;
            }

            if (device.Categories >= 1)
            {
                data["categoryId"] = note.Category;
            }

            if (note.Tag is not null)
            {
                data["tag"] = note.Tag;
            }

            switch (await _fcm.SendAsync(device.Token, data, CancellationToken.None).ConfigureAwait(false))
            {
                case SendResult.Sent:
                    reached++;
                    break;
                case SendResult.TokenGone:
                    _logger.LogInformation("StealthFin: push token of a device is gone, forgetting the device");
                    _store.Write(userId, d => d.Devices.RemoveAll(x => x.Token == device.Token));
                    break;
            }
        }

        return reached;
    }
}
