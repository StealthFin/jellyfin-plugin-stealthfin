// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;

namespace Jellyfin.Plugin.StealthFin;

/// <summary>
/// The setting <c>navigationBar</c>: the buttons of the bar of the app on phone and tablet, as a list of IDs in order.
/// Before <see cref="More"/> stand 0 to <see cref="MostInBar"/> buttons for the bar, after it the rest, for «Mehr».
/// Home is always first and never in the list.
/// </summary>
internal static class NavigationBar
{
    /// <summary>The key of the setting.</summary>
    public const string Key = "navigationBar";

    /// <summary>The boundary between the bar and «Mehr».</summary>
    public const string More = "more";

    /// <summary>The most buttons between Home and «Mehr» (five in all, upright).</summary>
    public const int MostInBar = 3;

    /// <summary>The buttons that can be chosen, in the order of the default.</summary>
    public static readonly string[] Buttons = ["search", "favorites", "library", "wishlist", "genres", "downloads", "settings"];

    /// <summary>The default: search, favorites and library in the bar, the rest in «Mehr».</summary>
    public static string[] Default() => Sanitize(null);

    /// <summary>
    /// A list the app can use, whatever came in: unknown and double IDs gone (case and blanks ignored), missing ones
    /// at the end, <see cref="More"/> exactly once. Without it the boundary comes after the first three; with more
    /// than three before it, the surplus moves behind it.
    /// </summary>
    public static string[] Sanitize(IEnumerable<string?>? ids)
    {
        var known = new List<string>();
        var more = -1;
        foreach (var raw in ids ?? [])
        {
            var id = Buttons.FirstOrDefault(b => string.Equals(b, raw?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (id is not null && !known.Contains(id))
            {
                known.Add(id);
            }
            else if (id is null && more < 0 && string.Equals(raw?.Trim(), More, StringComparison.OrdinalIgnoreCase))
            {
                more = known.Count;
            }
        }

        known.AddRange(Buttons.Where(b => !known.Contains(b)));
        var boundary = more < 0 ? Math.Min(MostInBar, known.Count) : more;
        var inBar = known.Take(Math.Min(boundary, MostInBar));
        var rest = known.Skip(Math.Min(boundary, MostInBar));
        return [.. inBar, More, .. rest];
    }

    /// <summary>
    /// <see cref="Sanitize"/> for a JSON value: an array is cleaned, anything else that is not null counts as an
    /// empty list (the default). Null stays null.
    /// </summary>
    public static JsonArray? Clean(JsonNode? value)
    {
        if (value is null)
        {
            return null;
        }

        var ids = value is JsonArray array
            ? array.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).ToList()
            : null;
        var result = new JsonArray();
        foreach (var id in Sanitize(ids))
        {
            result.Add(JsonValue.Create(id));
        }

        return result;
    }

    /// <summary>
    /// Cleans the list in the entry <c>{ locked, value }</c> of <paramref name="settings"/>. An entry without a
    /// value, or one that cannot be read (a double key, a broken text), counts as not set and is taken out, so the
    /// app keeps its own bar. Other keys are not touched.
    /// </summary>
    public static void CleanEntry(JsonObject settings)
    {
        if (!settings.ContainsKey(Key))
        {
            return;
        }

        try
        {
            if (settings[Key] is JsonObject entry && Clean(entry["value"]) is JsonArray list)
            {
                var locked = entry["locked"] is JsonValue l && l.TryGetValue<bool>(out var b) ? b : true;
                settings[Key] = new JsonObject { ["locked"] = locked, ["value"] = list };
                return;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // A double key in the entry or a lone surrogate in a text: not usable, like no value.
        }

        settings.Remove(Key);
    }
}
