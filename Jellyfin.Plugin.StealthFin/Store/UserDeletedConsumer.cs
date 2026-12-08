// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Data.Events.Users;
using MediaBrowser.Controller.Events;

namespace Jellyfin.Plugin.StealthFin.Store;

/// <summary>Deletes an account's data together with the account.</summary>
public class UserDeletedConsumer : IEventConsumer<UserDeletedEventArgs>
{
    private readonly UserStore _store;

    public UserDeletedConsumer(UserStore store)
    {
        _store = store;
    }

    public Task OnEvent(UserDeletedEventArgs eventArgs)
    {
        _store.Forget(eventArgs.Argument.Id);
        return Task.CompletedTask;
    }
}
