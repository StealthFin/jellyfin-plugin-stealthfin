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
    public string SettingsJson { get; set; } = string.Empty;

    /// <summary>
    /// Names of libraries kept off the app's home rows (Continue watching, Next
    /// up, recently added and released), on every device. The library itself
    /// and the search still show them. Compared ignoring case.
    /// </summary>
    public string[] HomeExcludedLibraries { get; set; } = [];

    /// <summary>True (the default): the user cannot change <see cref="HomeExcludedLibraries"/> in the app. False: it is a default.</summary>
    public bool HomeExcludedLibrariesLocked { get; set; } = true;

    /// <summary>
    /// Names of libraries whose pages show no "Play" and "Shuffle" buttons in
    /// the app. Compared ignoring case.
    /// </summary>
    public string[] LibraryPlayHidden { get; set; } = [];

    /// <summary>True (the default): the user cannot change <see cref="LibraryPlayHidden"/> in the app. False: it is a default.</summary>
    public bool LibraryPlayHiddenLocked { get; set; } = true;

    /// <summary>
    /// Names of libraries the app hides: in its overview of the libraries, in
    /// the rows of the home, in the genres and in the search. Titles opened
    /// directly stay reachable. Compared ignoring case. Order, no child
    /// protection: the server still lists them.
    /// </summary>
    public string[] HiddenLibraries { get; set; } = [];

    /// <summary>True (the default): the user cannot change <see cref="HiddenLibraries"/> in the app. False: it is a default.</summary>
    public bool HiddenLibrariesLocked { get; set; } = true;

    /// <summary>
    /// Ids of the films and episodes the app's device check plays, in order, at
    /// most 30 (see <c>DeviceCheckFilms</c>): the list of 0.30.0. It still counts;
    /// the page turns it into <see cref="DeviceCheckChoices"/> once somebody
    /// changes a choice there. Cleaned when it is read, not when it is stored.
    /// </summary>
    public string[] DeviceCheckFilms { get; set; } = [];

    /// <summary>
    /// The titles chosen by hand for single formats of the device check. They go
    /// before <see cref="DeviceCheckFilms"/> and before what the search finds.
    /// Empty (the default): nothing is chosen.
    /// </summary>
    public DeviceCheckChoice[] DeviceCheckChoices { get; set; } = [];

    /// <summary>True (the default): the plugin looks for films itself for every format nobody chose one for.</summary>
    public bool DeviceCheckSearch { get; set; } = true;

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
}

/// <summary>The title chosen for one format of the device check.</summary>
public class DeviceCheckChoice
{
    /// <summary>The name of the format, see <c>CheckFormats</c>.</summary>
    public string Format { get; set; } = string.Empty;

    /// <summary>The id of a film or an episode.</summary>
    public string Film { get; set; } = string.Empty;
}

/// <summary>One row of the app's home, as set on the dashboard page.</summary>
public class HomeRow
{
    /// <summary>The row's heading. Empty: the app names the row in its own language, if it has a name for it.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// <c>items</c> (a library query), <c>nextUp</c>, <c>upcoming</c> (the next episode of each
    /// series that has not come out yet), <c>latest</c> (newest) or <c>libraries</c> (every
    /// library as a tile).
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
    /// Without titles: the app names them.
    /// </summary>
    public static HomeRow[] Defaults() =>
    [
        new() { Kind = "items", ItemTypes = ["Movie", "Episode"], SortBy = "DatePlayed", Filter = "IsResumable", Orientation = "horizontal" },
        new() { Kind = "nextUp", Orientation = "horizontal" },
        new() { Kind = "items", LibraryType = "movies", ItemTypes = ["Movie"], SortBy = "PremiereDate", ReleasedOnly = true },
        new() { Kind = "items", LibraryType = "tvshows", ItemTypes = ["Series"], SortBy = "PremiereDate", ReleasedOnly = true },
        new() { Kind = "latest", LibraryType = "movies", ItemTypes = ["Movie"] },
        new() { Kind = "latest", LibraryType = "tvshows" },
        new() { Kind = "libraries", Orientation = "horizontal" },
    ];
}
