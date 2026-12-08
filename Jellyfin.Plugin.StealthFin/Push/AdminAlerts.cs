// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Data;
using Jellyfin.Data.Events.Users;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Events.Authentication;
using MediaBrowser.Controller.Events.Session;
using MediaBrowser.Controller.Events.Updates;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.StealthFin.Push;

/// <summary>Sends an administrator event to every administrator who wants it.</summary>
public class AdminAlerts
{
    private readonly IUserManager _userManager;
    private readonly Notifier _notifier;

    public AdminAlerts(IUserManager userManager, Notifier notifier)
    {
        _userManager = userManager;
        _notifier = notifier;
    }

    /// <param name="eventKey">The event's key.</param>
    /// <param name="build">The note, per language.</param>
    /// <param name="causedBy">The account that caused it; it is not told about itself.</param>
    public async Task SendAsync(string eventKey, Func<string?, Note> build, Guid? causedBy = null)
    {
        if (!FcmClient.IsConfigured)
        {
            return;
        }

        foreach (var id in _userManager.GetUsersIds())
        {
            if (id.Equals(causedBy) || _userManager.GetUserById(id) is not User user
                || !user.HasPermission(PermissionKind.IsAdministrator))
            {
                continue;
            }

            await _notifier.SendAsync(id, eventKey, build).ConfigureAwait(false);
        }
    }

    public static Note Plain(string title, string message, string family) =>
        new(title, message, family, "general", new Dictionary<string, object?>());
}

public class LockedOutAlert : IEventConsumer<UserLockedOutEventArgs>
{
    private readonly AdminAlerts _alerts;

    public LockedOutAlert(AdminAlerts alerts) => _alerts = alerts;

    public Task OnEvent(UserLockedOutEventArgs eventArgs) =>
        _alerts.SendAsync("userLockedOut", lang => AdminAlerts.Plain(
            PushTexts.Get(lang, "lockedOut"),
            PushTexts.Get(lang, "lockedOutBody", eventArgs.Argument.Username),
            "account"));
}

public class SignInFailedAlert : IEventConsumer<AuthenticationRequestEventArgs>
{
    private readonly AdminAlerts _alerts;

    public SignInFailedAlert(AdminAlerts alerts) => _alerts = alerts;

    public Task OnEvent(AuthenticationRequestEventArgs eventArgs) =>
        _alerts.SendAsync("signInFailed", lang => AdminAlerts.Plain(
            PushTexts.Get(lang, "signInFailed"),
            PushTexts.Get(lang, "signInFailedBody", eventArgs.Username ?? "?", eventArgs.RemoteEndPoint ?? eventArgs.DeviceName ?? "?"),
            "account"));
}

public class SessionStartedAlert : IEventConsumer<SessionStartedEventArgs>
{
    private readonly AdminAlerts _alerts;

    public SessionStartedAlert(AdminAlerts alerts) => _alerts = alerts;

    public Task OnEvent(SessionStartedEventArgs eventArgs)
    {
        var s = eventArgs.Argument;
        if (s is null || s.UserId.Equals(Guid.Empty))
        {
            return Task.CompletedTask;
        }

        return _alerts.SendAsync(
            "sessionStarted",
            lang => AdminAlerts.Plain(
                PushTexts.Get(lang, "sessionStarted", s.UserName ?? "?"),
                PushTexts.Get(lang, "sessionStartedBody", s.Client ?? "?", s.DeviceName ?? "?"),
                "server-alerts"),
            s.UserId);
    }
}

public class PlaybackStartedAlert : IEventConsumer<PlaybackStartEventArgs>
{
    private readonly AdminAlerts _alerts;

    public PlaybackStartedAlert(AdminAlerts alerts) => _alerts = alerts;

    public Task OnEvent(PlaybackStartEventArgs eventArgs)
    {
        var who = eventArgs.Users.FirstOrDefault();
        var item = eventArgs.Item;
        if (who is null || item is null)
        {
            return Task.CompletedTask;
        }

        var name = item is MediaBrowser.Controller.Entities.TV.Episode e ? $"{e.SeriesName} · {e.Name}" : item.Name;
        return _alerts.SendAsync(
            "playbackStarted",
            lang => AdminAlerts.Plain(PushTexts.Get(lang, "playbackStarted", who.Username), name, "server-alerts"),
            who.Id);
    }
}

public class TaskFailedAlert : IEventConsumer<TaskCompletionEventArgs>
{
    private readonly AdminAlerts _alerts;

    public TaskFailedAlert(AdminAlerts alerts) => _alerts = alerts;

    public Task OnEvent(TaskCompletionEventArgs eventArgs)
    {
        if (eventArgs.Result.Status != TaskCompletionStatus.Failed)
        {
            return Task.CompletedTask;
        }

        return _alerts.SendAsync("taskFailed", lang => AdminAlerts.Plain(
            PushTexts.Get(lang, "taskFailed"),
            eventArgs.Task.Name,
            "server-alerts"));
    }
}

public class PluginChangedAlert :
    IEventConsumer<PluginInstalledEventArgs>,
    IEventConsumer<PluginUpdatedEventArgs>,
    IEventConsumer<PluginUninstalledEventArgs>
{
    private readonly AdminAlerts _alerts;

    public PluginChangedAlert(AdminAlerts alerts) => _alerts = alerts;

    public Task OnEvent(PluginInstalledEventArgs eventArgs) =>
        Send("pluginInstalled", eventArgs.Argument.Name, eventArgs.Argument.Version?.ToString() ?? string.Empty);

    public Task OnEvent(PluginUpdatedEventArgs eventArgs) =>
        Send("pluginUpdated", eventArgs.Argument.Name, eventArgs.Argument.Version?.ToString() ?? string.Empty);

    public Task OnEvent(PluginUninstalledEventArgs eventArgs) =>
        Send("pluginUninstalled", eventArgs.Argument.Name, string.Empty);

    private Task Send(string text, string name, string version) =>
        _alerts.SendAsync("pluginChanged", lang => AdminAlerts.Plain(
            PushTexts.Get(lang, "pluginChanged"),
            PushTexts.Get(lang, text, name, version),
            "server-alerts"));
}
