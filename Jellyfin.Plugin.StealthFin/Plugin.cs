// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using Jellyfin.Plugin.StealthFin.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.StealthFin;

/// <summary>
/// StealthFin: the server side of the StealthFin app. Serves the settings the
/// administrator sets for the app, keeps each person's notification choices
/// and push devices, and the badge the dashboard shows for the app.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>Plugin id, fixed for the lifetime of the plugin.</summary>
    public static readonly Guid PluginId = Guid.Parse("46863e4a-e2cb-4063-84ab-dc7afed43029");

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>The loaded plugin, set by the constructor.</summary>
    public static Plugin? Instance { get; private set; }

    public override string Name => "StealthFin";

    public override Guid Id => PluginId;

    public override string Description =>
        "Server side of the StealthFin app: app settings, notification choices, push devices.";

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = Name,
            DisplayName = Name,
            EnableInMainMenu = true,
            MenuSection = "server",
            MenuIcon = "smart_display",
            EmbeddedResourcePath = string.Format(
                CultureInfo.InvariantCulture,
                "{0}.Configuration.configPage.html",
                GetType().Namespace),
        };
    }
}
