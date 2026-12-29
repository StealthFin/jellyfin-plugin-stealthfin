// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Jellyfin.Plugin.StealthFin.Library;

/// <summary>
/// The titles the app's device check plays, set on the dashboard page so that
/// every device checks with the same ones. The list is stored as the page
/// wrote it; it is cleaned each time it is read, so a hand-edited or old file
/// never gives a wrong answer.
/// </summary>
public static class DeviceCheckFilms
{
    /// <summary>The most titles the list holds.</summary>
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
    /// The ids (32 hex digits, as every other route spells them) of the
    /// cleaned list that <paramref name="mayPlay"/> accepts, in the list's
    /// order. A title that is gone or that the account may not see is left
    /// out without a word.
    /// </summary>
    public static List<string> Visible(IEnumerable<string?>? stored, Func<Guid, bool> mayPlay) =>
        Clean(stored).Where(mayPlay).Select(id => id.ToString("N")).ToList();
}
