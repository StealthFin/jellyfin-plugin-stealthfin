// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Data.Events.Users;
using MediaBrowser.Controller.Events;

namespace Jellyfin.Plugin.StealthFin.Store;

/// <summary>Deletes an account's data together with the account.</summary>
public class UserDeletedConsumer : IEventConsumer<UserDeletedEventArgs>
{
    private readonly UserStore _store;
    private readonly PackageStore _packages;

    public UserDeletedConsumer(UserStore store, PackageStore packages)
    {
        _store = store;
        _packages = packages;
    }

    public Task OnEvent(UserDeletedEventArgs eventArgs)
    {
        try
        {
            _store.Forget(eventArgs.Argument.Id);
        }
        finally
        {
            _packages.Forget(eventArgs.Argument.Id);
        }

        return Task.CompletedTask;
    }
}
