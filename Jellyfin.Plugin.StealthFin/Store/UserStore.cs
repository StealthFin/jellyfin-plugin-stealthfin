// SPDX-License-Identifier: AGPL-3.0-or-later
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Store;

/// <summary>The app settings of every account.</summary>
public class UserStore : AccountFiles<UserData>
{
    public UserStore(IApplicationPaths paths, ILogger<UserStore> logger)
        : base(Path.Combine(paths.PluginConfigurationsPath, "StealthFin"), ".json", logger)
    {
    }
}
