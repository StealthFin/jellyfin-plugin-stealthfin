// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Data.Events.Users;
using Jellyfin.Plugin.StealthFin.Store;
using MediaBrowser.Controller.Library;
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
        serviceCollection.AddSingleton<PackageStore>();
        serviceCollection.AddSingleton<Library.VideoRanges>();
        serviceCollection.AddSingleton<Library.CheckFilmReader>();
        serviceCollection.AddSingleton<Library.CheckFilmSearch>();
        serviceCollection.AddHostedService(sp => sp.GetRequiredService<Library.CheckFilmSearch>());
        serviceCollection.AddScoped<IEventConsumer<UserDeletedEventArgs>, UserDeletedConsumer>();
        serviceCollection.AddSingleton<Images.ImagePrerenderer>();
        serviceCollection.AddHostedService(sp => sp.GetRequiredService<Images.ImagePrerenderer>());
    }
}
