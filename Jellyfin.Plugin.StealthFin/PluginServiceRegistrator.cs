// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Data.Events.Users;
using Jellyfin.Plugin.StealthFin.Push;
using Jellyfin.Plugin.StealthFin.Store;
using MediaBrowser.Controller.Events.Authentication;
using MediaBrowser.Controller.Events.Session;
using MediaBrowser.Controller.Events.Updates;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.StealthFin;

/// <summary>Registers the plugin's services with the server.</summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<UserStore>();
        serviceCollection.AddScoped<IEventConsumer<UserDeletedEventArgs>, UserDeletedConsumer>();

        serviceCollection.AddSingleton<FcmClient>();
        serviceCollection.AddSingleton<Notifier>();
        serviceCollection.AddSingleton<AdminAlerts>();
        serviceCollection.AddHostedService<NewItemWatcher>();
        serviceCollection.AddSingleton<Library.VideoRanges>();
        serviceCollection.AddSingleton<Images.ImagePrerenderer>();
        serviceCollection.AddHostedService(sp => sp.GetRequiredService<Images.ImagePrerenderer>());
        serviceCollection.AddScoped<IEventConsumer<UserLockedOutEventArgs>, LockedOutAlert>();
        serviceCollection.AddScoped<IEventConsumer<AuthenticationRequestEventArgs>, SignInFailedAlert>();
        serviceCollection.AddScoped<IEventConsumer<SessionStartedEventArgs>, SessionStartedAlert>();
        serviceCollection.AddScoped<IEventConsumer<PlaybackStartEventArgs>, PlaybackStartedAlert>();
        serviceCollection.AddScoped<IEventConsumer<TaskCompletionEventArgs>, TaskFailedAlert>();
        serviceCollection.AddScoped<IEventConsumer<PluginInstalledEventArgs>, PluginChangedAlert>();
        serviceCollection.AddScoped<IEventConsumer<PluginUpdatedEventArgs>, PluginChangedAlert>();
        serviceCollection.AddScoped<IEventConsumer<PluginUninstalledEventArgs>, PluginChangedAlert>();
    }
}
