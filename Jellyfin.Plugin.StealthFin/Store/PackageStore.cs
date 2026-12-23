// SPDX-License-Identifier: AGPL-3.0-or-later
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Store;

/// <summary>
/// The texts the app keeps for every account, see <see cref="DataPackage"/>. In
/// files of their own: neither a damaged file nor an older version of the plugin
/// takes them down together with the settings.
/// </summary>
public class PackageStore : AccountFiles<AccountPackages>
{
    public PackageStore(IApplicationPaths paths, ILogger<PackageStore> logger)
        : this(Path.Combine(paths.PluginConfigurationsPath, "StealthFin"), logger)
    {
    }

    internal PackageStore(string folder, ILogger logger)
        : base(folder, ".packages.json", logger)
    {
    }
}
