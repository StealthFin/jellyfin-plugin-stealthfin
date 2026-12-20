// SPDX-License-Identifier: AGPL-3.0-or-later
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.StealthFin.Configuration;

/// <summary>What the administrator sets in the dashboard.</summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// The app settings as JSON: an object of setting key to
    /// <c>{ "locked": bool, "value": ... }</c>, plus blocks such as
    /// <c>"seerr": { ... }</c>. Empty means no settings: the app keeps its own.
    /// </summary>
    public string SettingsJson { get; set; } = DefaultSettingsJson;

    /// <summary>
    /// What a fresh install sets: the detail page's preview image is off, as a
    /// default the user may change.
    /// </summary>
    public const string DefaultSettingsJson = "{\"detailPreviewImageEnabled\":{\"locked\":false,\"value\":false}}";

    /// <summary>
    /// The Firebase service account (JSON key file) of the Firebase project the
    /// app is built with. Empty: no pushes are sent.
    /// </summary>
    public string FirebaseServiceAccountJson { get; set; } = string.Empty;

    /// <summary>
    /// Names of libraries kept off the app's home rows (Continue watching, Next
    /// up, recently added and released), on every device. The library itself
    /// and the search still show them. Compared ignoring case.
    /// </summary>
    public string[] HomeExcludedLibraries { get; set; } = [];

    /// <summary>
    /// Names of libraries whose pages show no "Play" and "Shuffle" buttons in
    /// the app. Compared ignoring case.
    /// </summary>
    public string[] LibraryPlayHidden { get; set; } = [];

    /// <summary>
    /// Language codes (ISO 639-1 or 639-2, any spelling) the app's audio and
    /// subtitle filters list first, in this order. One list for both filters:
    /// a language worth putting first for the sound is one for the subtitles.
    /// </summary>
    public string[] LanguageFavorites { get; set; } = [];

    /// <summary>
    /// Language codes the app's audio and subtitle filters leave out (for
    /// example "und" or "qaa"), unless the language is a favorite.
    /// </summary>
    public string[] LanguageHidden { get; set; } = [];

    /// <summary>
    /// True: the app shows its built-in home and the rows are not sent.
    /// False (the default): the app's home is made of <see cref="HomeRows"/>.
    /// </summary>
    public bool HomeUseBuiltIn { get; set; }

    /// <summary>
    /// The home rows the app shows when <see cref="HomeUseBuiltIn"/> is false, top
    /// to bottom. Empty (the default): <see cref="HomeRow.Defaults"/>. Not
    /// pre-filled here: the XML reader would add the stored rows to them.
    /// </summary>
    public HomeRow[] HomeRows { get; set; } = [];

    /// <summary>How long the library must be quiet before new items are told (seconds).</summary>
    public int NewItemDelaySeconds { get; set; } = 120;

    /// <summary>Pre-render the image sizes the app asks for (new items at once, all items nightly).</summary>
    public bool PrerenderEnabled { get; set; } = true;

    /// <summary>
    /// Items rendered at the same time while pre-rendering, from 1 up to
    /// <see cref="MaxPrerenderParallelism"/> (half the logical cores). Default 1 (gentle).
    /// </summary>
    public int PrerenderParallelism { get; set; } = 1;

    /// <summary>The highest value of <see cref="PrerenderParallelism"/> on this machine: half the logical cores, at least 1.</summary>
    public static int MaxPrerenderParallelism => MaxParallelismFor(Environment.ProcessorCount);

    /// <summary>Half of <paramref name="logicalCores"/>, at least 1.</summary>
    public static int MaxParallelismFor(int logicalCores) => Math.Max(1, logicalCores / 2);

    /// <summary>Brings <paramref name="value"/> into 1 .. half of <paramref name="logicalCores"/>.</summary>
    public static int ClampParallelism(int value, int logicalCores) => Math.Clamp(value, 1, MaxParallelismFor(logicalCores));

    /// <summary>Pause after an item that was rendered, in milliseconds.</summary>
    public int PrerenderDelayMs { get; set; } = 200;

    /// <summary>FCM address; only changed for tests.</summary>
    public string FcmBaseUrl { get; set; } = string.Empty;
}

/// <summary>One row of the app's home, as set on the dashboard page.</summary>
public class HomeRow
{
    /// <summary>The row's heading. Stock English titles ("Continue Watching") show in the app's language.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// <c>items</c> (a library query), <c>nextUp</c>, <c>latest</c> (newest) or
    /// <c>libraries</c> (every library as a tile).
    /// </summary>
    public string Kind { get; set; } = "items";

    /// <summary>
    /// <c>movies</c> or <c>tvshows</c>: one row per library of this type, found
    /// when the app asks, so it fits every server. Then <see cref="LibraryId"/> is not used.
    /// Put <c>{library}</c> in the title for the library's name.
    /// </summary>
    public string LibraryType { get; set; } = string.Empty;

    /// <summary>Only titles already released (premiere date up to today).</summary>
    public bool ReleasedOnly { get; set; }

    /// <summary>Library id for <c>items</c>; empty: all libraries.</summary>
    public string LibraryId { get; set; } = string.Empty;

    /// <summary>Item types such as Movie, Series, Episode; empty: any.</summary>
    public string[] ItemTypes { get; set; } = [];

    /// <summary>Jellyfin sort field, e.g. DateCreated, PremiereDate, SortName, Random.</summary>
    public string SortBy { get; set; } = string.Empty;

    /// <summary><c>Ascending</c> or <c>Descending</c>.</summary>
    public string SortOrder { get; set; } = "Descending";

    /// <summary>Jellyfin item filter: IsResumable, IsUnplayed, IsFavorite; empty: none.</summary>
    public string Filter { get; set; } = string.Empty;

    /// <summary>Most items in the row; 0: the app's default.</summary>
    public int Limit { get; set; }

    /// <summary><c>horizontal</c> (landscape cards) or <c>vertical</c> (posters).</summary>
    public string Orientation { get; set; } = "vertical";

    /// <summary>
    /// The rows of a fresh install: Continue watching, Next up, recently
    /// released and newest per movie and series library, then the libraries.
    /// </summary>
    public static HomeRow[] Defaults() =>
    [
        new() { Title = "Weiterschauen", Kind = "items", ItemTypes = ["Movie", "Episode"], SortBy = "DatePlayed", Filter = "IsResumable", Orientation = "horizontal" },
        new() { Title = "Als Nächstes", Kind = "nextUp", Orientation = "horizontal" },
        new() { Title = "Kürzlich erschienen in {library}", Kind = "items", LibraryType = "movies", ItemTypes = ["Movie"], SortBy = "PremiereDate", ReleasedOnly = true },
        new() { Title = "Kürzlich erschienen in {library}", Kind = "items", LibraryType = "tvshows", ItemTypes = ["Series"], SortBy = "PremiereDate", ReleasedOnly = true },
        new() { Title = "Neueste in {library}", Kind = "latest", LibraryType = "movies", ItemTypes = ["Movie"] },
        new() { Title = "Neueste in {library}", Kind = "latest", LibraryType = "tvshows" },
        new() { Title = "Bibliotheken", Kind = "libraries", Orientation = "horizontal" },
    ];
}
