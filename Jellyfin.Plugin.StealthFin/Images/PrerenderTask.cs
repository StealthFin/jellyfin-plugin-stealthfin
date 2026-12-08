// SPDX-License-Identifier: AGPL-3.0-or-later
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.StealthFin.Images;

/// <summary>
/// «StealthFin: Bilder vorberechnen»: checks the images of the whole library
/// and renders the sizes the app asks for where they are missing or changed.
/// </summary>
public class PrerenderTask : IScheduledTask
{
    private readonly ImagePrerenderer _prerenderer;

    public PrerenderTask(ImagePrerenderer prerenderer)
    {
        _prerenderer = prerenderer;
    }

    public string Name => "StealthFin: Bilder vorberechnen";

    public string Key => "StealthFinPrerenderImages";

    public string Description =>
        "Berechnet die Bildgrößen, die die StealthFin-App anfragt, im Voraus, wo sie fehlen oder das Bild sich geändert hat.";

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
