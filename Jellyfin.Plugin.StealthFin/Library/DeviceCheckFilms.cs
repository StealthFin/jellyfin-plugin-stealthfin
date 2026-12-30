// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Plugin.StealthFin.Configuration;

namespace Jellyfin.Plugin.StealthFin.Library;

/// <summary>
/// The titles the app's device check plays, set on the dashboard page so that
/// every device checks with the same ones. The list is stored as the page
/// wrote it; it is cleaned each time it is read, so a hand-edited or old file
/// never gives a wrong answer.
/// </summary>
public static class DeviceCheckFilms
{
    /// <summary>The most titles the list and the answer hold. Apps read no more, and one for each format fits.</summary>
    public const int Most = 30;

    /// <summary>
    /// The ids of the stored entries in their order: anything that is no id
    /// (or the empty id) and every repeat of an id is dropped, then at most
    /// <see cref="Most"/> are kept.
    /// </summary>
    public static List<Guid> Clean(IEnumerable<string?>? stored)
    {
        var ids = new List<Guid>();
        foreach (var entry in stored ?? [])
        {
            if (ids.Count >= Most)
            {
                break;
            }

            if (Guid.TryParse(entry?.Trim(), out var id) && id != Guid.Empty && !ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    /// <summary>
    /// The titles chosen for single formats, by the place of the format in
    /// <see cref="CheckFormats.All"/>. An unknown format and anything that is no
    /// id is left out; of two entries for a format the first one counts.
    /// </summary>
    public static Dictionary<int, Guid> Choices(IEnumerable<DeviceCheckChoice?>? stored)
    {
        var choices = new Dictionary<int, Guid>();
        foreach (var choice in stored ?? [])
        {
            var format = CheckFormats.PlaceOf(choice?.Format?.Trim());
            if (format >= 0 && Guid.TryParse(choice?.Film?.Trim(), out var id) && id != Guid.Empty)
            {
                choices.TryAdd(format, id);
            }
        }

        return choices;
    }
}
