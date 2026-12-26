// SPDX-License-Identifier: AGPL-3.0-or-later
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.StealthFin.Images;

/// <summary>
/// The scheduled task that checks the images of the whole library
/// and renders the sizes the app asks for where they are missing or changed.
/// Its name and description are in the language of the server.
/// </summary>
public class PrerenderTask : IScheduledTask
{
    private readonly ImagePrerenderer _prerenderer;
    private readonly IServerConfigurationManager _server;

    public PrerenderTask(ImagePrerenderer prerenderer, IServerConfigurationManager server)
    {
        _prerenderer = prerenderer;
        _server = server;
    }

    public string Name => Texts.Get("prerender.task", _server.Configuration.UICulture);

    public string Key => "StealthFinPrerenderImages";

    public string Description => Texts.Get("prerender.task.text", _server.Configuration.UICulture);

    public string Category => "StealthFin";

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        _prerenderer.RunAllAsync(progress, cancellationToken);

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.DailyTrigger,
            TimeOfDayTicks = TimeSpan.FromHours(3.5).Ticks,
        };
    }
}
