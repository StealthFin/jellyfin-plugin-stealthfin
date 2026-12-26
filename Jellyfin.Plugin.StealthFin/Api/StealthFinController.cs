// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net.Mime;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.StealthFin.Configuration;
using Jellyfin.Plugin.StealthFin.Library;
using Jellyfin.Plugin.StealthFin.Playback;
using Jellyfin.Plugin.StealthFin.Store;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Api;

/// <summary>
/// The routes the StealthFin app calls. Every authorised route acts on the
/// account of the token it carries; nobody reaches another account's data.
/// </summary>
[ApiController]
[Route("StealthFin")]
public partial class StealthFinController : ControllerBase
{

    private static readonly JsonSerializerOptions OutJson = new() { WriteIndented = false };

    private readonly UserStore _store;
    private readonly PackageStore _packages;
    private readonly VideoRanges _videoRanges;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly ITranscodeManager _transcodeManager;
    private readonly ILogger<StealthFinController> _logger;

    public StealthFinController(
        UserStore store,
        PackageStore packages,
        VideoRanges videoRanges,
        IUserManager userManager,
        ILibraryManager libraryManager,
        ITranscodeManager transcodeManager,
        ILogger<StealthFinController> logger)
    {
        _store = store;
        _packages = packages;
        _videoRanges = videoRanges;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _transcodeManager = transcodeManager;
        _logger = logger;
    }

    // ---- Badge -------------------------------------------------------------

    /// <summary>
    /// The app's badge, which the app names as its IconUrl so the dashboard
    /// shows it next to the app's sessions and devices. No sign-in: the
    /// dashboard loads it as a plain image.
    /// </summary>
    [HttpGet("ClientIcon")]
    [AllowAnonymous]
    public ActionResult ClientIcon()
    {
        var stream = typeof(Plugin).Assembly.GetManifestResourceStream(
            typeof(Plugin).Namespace + ".Resources.client-icon.png");
        if (stream is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "public, max-age=86400";
        return File(stream, "image/png");
    }

    // ---- Settings ----------------------------------------------------------

    /// <summary>The app settings that apply to the caller; secrets only for administrators.</summary>
    [HttpGet("v1/config/resolved")]
    [Authorize]
    public ActionResult ResolvedSettings()
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        return Json(SettingsFor(user));
    }

    /// <summary>The stored configuration, the route older apps read.</summary>
    [HttpGet("config")]
    [Authorize]
    public ActionResult StoredConfig()
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        return Json(new JsonObject { ["settings"] = SettingsFor(user) });
    }

    // ---- The account's own settings, for all its devices --------------------

    private const int MostSettings = 200;
    private const int LongestSettingsBody = 256 * 1024;

    /// <summary>The settings this account changed in the app, as the app stores them.</summary>
    [HttpGet("v1/settings/mine")]
    [Authorize]
    public ActionResult GetMySettings()
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        return Json(new JsonObject { ["values"] = MySettings(user) });
    }

    /// <summary>
    /// Sets the given settings (<c>values</c>) and drops the listed ones
    /// (<c>remove</c>); the rest stay. Credentials are never kept.
    /// </summary>
    [HttpPut("v1/settings/mine")]
    [Authorize]
    public ActionResult SetMySettings([FromBody] JsonObject update)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        if (update.ToJsonString().Length > LongestSettingsBody)
        {
            return BadRequest("too large");
        }

        var values = update["values"] as JsonObject;
        var remove = (update["remove"] as JsonArray)?
            .Select(n => n?.GetValue<string>())
            .Where(k => k is not null)
            .Select(k => k!)
            .ToList() ?? new List<string>();
        if (values is not null && values.Any(p => !SettingKey().IsMatch(p.Key) || SecretKey().IsMatch(p.Key)))
        {
            return BadRequest("bad key");
        }

        _store.Write(user.Id, d =>
        {
            foreach (var key in remove)
            {
                d.Settings.Remove(key);
            }

            if (values is not null)
            {
                foreach (var pair in values.ToList())
                {
                    d.Settings[pair.Key] = pair.Value?.DeepClone();
                }
            }

            while (d.Settings.Count > MostSettings)
            {
                d.Settings.Remove(d.Settings.Keys.First());
            }

            return 0;
        });
        return Json(new JsonObject { ["values"] = MySettings(user) });
    }

    private JsonObject MySettings(User user)
    {
        var all = new JsonObject();
        foreach (var pair in _store.Read(user.Id, d => d.Settings.ToList()))
        {
            all[pair.Key] = pair.Value?.DeepClone();
        }

        // The account's own bar, if the app keeps it as a plain list: cleaned like the one of the plugin.
        if (all[NavigationBar.Key] is JsonArray)
        {
            all[NavigationBar.Key] = NavigationBar.Clean(all[NavigationBar.Key]);
        }

        return all;
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,63}$")]
    private static partial Regex SettingKey();

    // ---- Playback ----------------------------------------------------------

    /// <summary>
    /// What the conversion of a playback uses right now, for the playback info
    /// of the app. Only the device that plays gets an answer.
    /// </summary>
    [HttpGet("v1/playback/conversion")]
    [Authorize]
    public ActionResult Conversion([FromQuery] string? playSessionId)
    {
        if (Caller() is null)
        {
            return Unauthorized();
        }

        var job = string.IsNullOrEmpty(playSessionId) ? null : _transcodeManager.GetTranscodingJob(playSessionId);
        if (job is null || job.DeviceId is null || job.DeviceId != Claims.DeviceId(User))
        {
            return NotFound();
        }

        string? arguments;
        try
        {
            arguments = job.Process?.StartInfo.Arguments;
        }
        catch (InvalidOperationException)
        {
            // The conversion has just ended.
            arguments = null;
        }

        return string.IsNullOrEmpty(arguments) ? NotFound() : Json(ConversionInfo.From(arguments));
    }

    // ---- Helpers -----------------------------------------------------------

    private User? Caller() =>
        Claims.UserId(User) is Guid id ? _userManager.GetUserById(id) : null;

    private static bool IsAdmin(User user) => user.HasPermission(PermissionKind.IsAdministrator);

    /// <summary>JSON in the app's own spelling (camelCase), not the server's.</summary>
    private ContentResult Json(object? value) =>
        Content(value is JsonNode node ? node.ToJsonString() : JsonSerializer.Serialize(value, OutJson), MediaTypeNames.Application.Json);

    private JsonNode SettingsFor(User user)
    {
        var raw = Plugin.Instance?.Configuration.SettingsJson;
        JsonNode? node = null;
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                node = JsonNode.Parse(raw);
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "StealthFin: the app settings in the dashboard are not valid JSON");
            }
        }

        var settings = node as JsonObject ?? new JsonObject();

        // Not part of the free-form JSON: set on the page as lists of libraries,
        // each either locked or a default the user may change in the app.
        var lists = Plugin.Instance?.Configuration;
        AddList(settings, "homeExcludedLibraries", lists?.HomeExcludedLibraries, lists?.HomeExcludedLibrariesLocked ?? true);

        // Libraries whose pages show no "Play" and "Shuffle" buttons in the app.
        AddList(settings, "libraryPlayHidden", lists?.LibraryPlayHidden, lists?.LibraryPlayHiddenLocked ?? true);

        // Libraries that the app hides in its overview, home rows, genres and search.
        AddList(settings, "hiddenLibraries", lists?.HiddenLibraries, lists?.HiddenLibrariesLocked ?? true);

        // The bar of the app: a list that is always usable, or left out.
        NavigationBar.CleanEntry(settings);

        // The home rows set on the page, in the form the app reads them. Left
        // out while the built-in home is on, so the app builds its own.
        var cfg = Plugin.Instance?.Configuration;
        if (cfg is { HomeUseBuiltIn: false })
        {
            var rows = cfg.HomeRows is { Length: > 0 } ? cfg.HomeRows : HomeRow.Defaults();
            settings["home"] = new JsonObject
            {
                ["locked"] = true,
                ["value"] = new JsonObject { ["sections"] = HomeSections(rows, LibrariesOf(user, cfg.HomeExcludedLibraries)) },
            };
        }
        else
        {
            // The built-in home: a "home" left in the free-form JSON (from the
            // old Streamyfin settings) would still override it.
            settings.Remove("home");
        }

        if (!IsAdmin(user))
        {
            Redact(settings);
        }

        return settings;
    }

    /// <summary>The page's home rows as the app's <c>home.sections</c>.</summary>
    internal static JsonArray HomeSections(IEnumerable<HomeRow> rows, IReadOnlyList<(string Id, string Name, string Type)> libraries)
    {
        var sections = new JsonArray();
        foreach (var each in rows)
        {
            // A row for a library type becomes one row per library of that type.
            var type = (each.LibraryType ?? string.Empty).Trim().ToLowerInvariant();
            var kind = (each.Kind ?? string.Empty).Trim().ToLowerInvariant();
            var perLibrary = type.Length > 0 && kind is "items" or "latest";
            var expanded = perLibrary
                ? libraries.Where(l => l.Type == type).Select(l => (Row: each, Lib: l.Id, Name: l.Name)).ToList()
                : [(Row: each, Lib: each.LibraryId, Name: string.Empty)];
            var title = string.IsNullOrWhiteSpace(each.Title) ? StockTitle(each, kind, perLibrary) : each.Title.Trim();
            foreach (var (row, libId, libName) in expanded)
            {
            var section = new JsonObject();
            if (title.Length > 0)
            {
                section["title"] = title;
            }

            section["orientation"] = string.Equals(row.Orientation, "horizontal", StringComparison.OrdinalIgnoreCase)
                ? "horizontal"
                : "vertical";
            if (perLibrary)
            {
                section["title"] = title.Replace("{library}", libName, StringComparison.OrdinalIgnoreCase).Trim();
            }

            var types = new JsonArray();
            foreach (var itemType in row.ItemTypes ?? [])
            {
                if (!string.IsNullOrWhiteSpace(itemType))
                {
                    types.Add(JsonValue.Create(itemType.Trim()));
                }
            }

            var limit = row.Limit > 0 ? row.Limit : (int?)null;
            switch (kind)
            {
                case "libraries":
                    section["libraries"] = new JsonObject();
                    break;
                case "nextup":
                    var nextUp = new JsonObject();
                    if (limit is not null)
                    {
                        nextUp["limit"] = limit;
                    }

                    section["nextUp"] = nextUp;
                    break;
                case "upcoming":
                    // The next episode of each series that has not come out yet. The app decides how many.
                    section["upcoming"] = new JsonObject();
                    break;
                case "latest":
                    var latest = new JsonObject { ["groupItems"] = true };
                    if (!string.IsNullOrWhiteSpace(libId))
                    {
                        latest["parentId"] = libId.Trim();
                    }

                    // Jellyfin's latest answers with seasons and episodes for a
                    // series library: asked for Series, the row stays empty.
                    var latestTypes = new JsonArray();
                    foreach (var t in types)
                    {
                        if (t is not null && !string.Equals(t.GetValue<string>(), "Series", StringComparison.OrdinalIgnoreCase))
                        {
                            latestTypes.Add(JsonValue.Create(t.GetValue<string>()));
                        }
                    }

                    if (latestTypes.Count > 0)
                    {
                        latest["includeItemTypes"] = latestTypes;
                    }

                    if (limit is not null)
                    {
                        latest["limit"] = limit;
                    }

                    section["latest"] = latest;
                    break;
                default:
                    var items = new JsonObject();
                    if (!string.IsNullOrWhiteSpace(row.SortBy))
                    {
                        items["sortBy"] = new JsonArray(JsonValue.Create(row.SortBy.Trim()));
                        items["sortOrder"] = new JsonArray(JsonValue.Create(
                            string.Equals(row.SortOrder, "Ascending", StringComparison.OrdinalIgnoreCase) ? "Ascending" : "Descending"));
                    }

                    if (types.Count > 0)
                    {
                        items["includeItemTypes"] = types;
                    }

                    if (!string.IsNullOrWhiteSpace(libId))
                    {
                        items["parentId"] = libId.Trim();
                    }

                    if (row.ReleasedOnly)
                    {
                        items["releasedOnly"] = true;
                    }

                    if (!string.IsNullOrWhiteSpace(row.Filter))
                    {
                        items["filters"] = new JsonArray(JsonValue.Create(row.Filter.Trim()));
                    }

                    if (limit is not null)
                    {
                        items["limit"] = limit;
                    }

                    section["items"] = items;
                    break;
            }

            sections.Add(section);
            }
        }

        return sections;
    }

    /// <summary>
    /// What goes out for a row without a title; empty if the app has no name for it. The app knows these words and
    /// shows its own name for the row, in its language, just as without a title. Older apps show them as they are.
    /// So they belong to the interface and are not translated.
    /// </summary>
    private static string StockTitle(HomeRow row, string kind, bool perLibrary) => kind switch
    {
        "nextup" => "Als Nächstes",
        "upcoming" => "Kommende Folgen",
        "libraries" => "Bibliotheken",
        "latest" when perLibrary => "Neueste in {library}",
        "items" when perLibrary && row.ReleasedOnly && IsNewestFirst(row) => "Kürzlich erschienen in {library}",
        "items" when !perLibrary && string.IsNullOrWhiteSpace(row.LibraryId) && IsResumable(row) => "Weiterschauen",
        _ => string.Empty,
    };

    private static bool IsNewestFirst(HomeRow row) =>
        string.Equals(row.SortBy?.Trim(), "PremiereDate", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(row.SortOrder, "Ascending", StringComparison.OrdinalIgnoreCase);

    private static bool IsResumable(HomeRow row) =>
        string.Equals(row.Filter?.Trim(), "IsResumable", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sets <paramref name="key"/> to the non-empty, trimmed, distinct <paramref name="items"/>; nothing when there are none.</summary>
    internal static void AddList(JsonObject settings, string key, string[]? items, bool locked)
    {
        var list = items?
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (list is not { Length: > 0 })
        {
            return;
        }

        var array = new JsonArray();
        foreach (var item in list)
        {
            array.Add(JsonValue.Create(item));
        }

        settings[key] = new JsonObject
        {
            ["locked"] = locked,
            ["value"] = array,
        };
    }

    /// <summary>Removes anything that looks like a credential, at any depth.</summary>
    internal static void Redact(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (SecretKey().IsMatch(key))
                    {
                        obj.Remove(key);
                    }
                    else
                    {
                        Redact(obj[key]);
                    }
                }

                break;
            case JsonArray arr:
                foreach (var item in arr)
                {
                    Redact(item);
                }

                break;
        }
    }

    [GeneratedRegex("api_?key|password|secret|token|credential", RegexOptions.IgnoreCase)]
    private static partial Regex SecretKey();

    /// <summary>The libraries the user sees as (id, name, collection type), without those kept off the home.</summary>
    private List<(string Id, string Name, string Type)> LibrariesOf(User user, string[]? excluded) =>
        _libraryManager.GetUserRootFolder()
            .GetChildren(user, true)
            .Where(f => excluded is null || !excluded.Any(n => string.Equals(n?.Trim(), f.Name, StringComparison.OrdinalIgnoreCase)))
            .Select(f => (
                f.Id.ToString("N"),
                f.Name,
                f is MediaBrowser.Controller.Entities.ICollectionFolder c ? (c.CollectionType?.ToString() ?? string.Empty).ToLowerInvariant() : string.Empty))
            .ToList();

    private static string? Clip(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, max)];

    private static string? SafeUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.ToString().TrimEnd('/')
            : null;
}
