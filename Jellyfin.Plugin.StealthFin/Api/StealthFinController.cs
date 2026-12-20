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
using Jellyfin.Plugin.StealthFin.Push;
using Jellyfin.Plugin.StealthFin.Store;
using MediaBrowser.Controller.Library;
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
    private const int MostDevices = 20;
    private const int LongestToken = 4096;
    private const int MostAwaited = 1000;
    private const int LongestTitle = 300;
    private const double LongestPauseHours = 24 * 365;

    /// <summary>The events the app can switch, by family. Admin events only reach administrators.</summary>
    private static readonly (string Key, string Family, bool AdminOnly)[] Events =
    {
        ("itemAdded", "new-content", false),
        ("awaitedTitle", "new-content", false),
        ("seerrRequests", "requests", false),
        ("seerrPending", "requests", true),
        ("userLockedOut", "account", true),
        ("signInFailed", "account", true),
        ("sessionStarted", "server-alerts", true),
        ("playbackStarted", "server-alerts", true),
        ("taskFailed", "server-alerts", true),
        ("pluginChanged", "server-alerts", true),
    };

    private static readonly JsonSerializerOptions OutJson = new() { WriteIndented = false };

    private readonly UserStore _store;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<StealthFinController> _logger;
    private readonly Notifier _notifier;
    private readonly VideoRanges _videoRanges;

    public StealthFinController(
        Notifier notifier,
        VideoRanges videoRanges,
        UserStore store,
        IUserManager userManager,
        ILibraryManager libraryManager,
        ILogger<StealthFinController> logger)
    {
        _store = store;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _logger = logger;
        _notifier = notifier;
        _videoRanges = videoRanges;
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

        return all;
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,63}$")]
    private static partial Regex SettingKey();

    // ---- Push devices ------------------------------------------------------

    /// <summary>Registers (or refreshes) this device's push token.</summary>
    [HttpPost("device")]
    [Authorize]
    public ActionResult RegisterDevice([FromBody] DeviceRegistration registration)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        var token = registration.Token?.Trim();
        var deviceId = registration.DeviceId?.Trim();
        if (string.IsNullOrEmpty(token) || token.Length > LongestToken
            || string.IsNullOrEmpty(deviceId) || deviceId.Length > 200)
        {
            return BadRequest();
        }

        _store.Write(user.Id, d =>
        {
            // A token belongs to one install: whoever registers it last owns it.
            d.Devices.RemoveAll(x => x.DeviceId == deviceId || x.Token == token);
            d.Devices.Add(new PushDevice
            {
                DeviceId = deviceId,
                Token = token,
                Language = Clip(registration.Language, 35),
                ServerUrl = SafeUrl(registration.ServerUrl),
                Channels = registration.Capabilities?.Channels ?? 0,
                Categories = registration.Capabilities?.Categories ?? 0,
                Updated = DateTime.UtcNow,
            });
            if (d.Devices.Count > MostDevices)
            {
                d.Devices = d.Devices.OrderByDescending(x => x.Updated).Take(MostDevices).ToList();
            }

            return 0;
        });

        // The same install signed in on another account here gets no more pushes there.
        foreach (var other in _userManager.GetUsersIds().Where(id => !id.Equals(user.Id)))
        {
            _store.WriteIfExists(other, d => d.Devices.RemoveAll(x => x.DeviceId == deviceId || x.Token == token));
        }

        return NoContent();
    }

    /// <summary>Forgets a device (sign out).</summary>
    [HttpDelete("device/{deviceId}")]
    [Authorize]
    public ActionResult DeleteDevice([FromRoute] string deviceId)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        _store.Write(user.Id, d => d.Devices.RemoveAll(x => x.DeviceId == deviceId));
        return NoContent();
    }

    // ---- Notification choices ---------------------------------------------

    [HttpGet("v1/notifications/mine")]
    [Authorize]
    public ActionResult GetMine()
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        return Json(Describe(user, _store.Read(user.Id, d => d.Choices)));
    }

    /// <summary>Replaces the events, muted libraries and follow choice.</summary>
    [HttpPut("v1/notifications/mine")]
    [Authorize]
    public ActionResult SetMine([FromBody] MyNotificationsUpdate update)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        var known = EventsFor(user).Select(e => e.Key).ToHashSet();
        var libraries = LibrariesOf(user).Select(l => l.Id).ToHashSet();
        var choices = _store.Write(user.Id, d =>
        {
            if (update.Events is not null)
            {
                d.Choices.Events = update.Events
                    .Where(e => known.Contains(e.Key))
                    .ToDictionary(e => e.Key, e => e.Value);
            }

            if (update.MutedLibraries is not null)
            {
                d.Choices.MutedLibraries = update.MutedLibraries
                    .Select(NormalId)
                    .Where(id => id is not null && libraries.Contains(id))
                    .Select(id => id!)
                    .Distinct()
                    .ToList();
            }

            if (update.Follow is not null)
            {
                d.Choices.Follow = update.Follow;
            }

            return d.Choices;
        });
        return Json(Describe(user, choices));
    }

    [HttpPost("v1/notifications/mine/pause")]
    [Authorize]
    public ActionResult PauseMine([FromBody] PauseRequest request)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        if (request.Hours is double h && (double.IsNaN(h) || h <= 0 || h > LongestPauseHours))
        {
            return BadRequest();
        }

        var choices = _store.Write(user.Id, d =>
        {
            d.Choices.Pause = new Pause
            {
                Until = request.Hours is double hours ? DateTime.UtcNow.AddHours(hours) : null,
            };
            return d.Choices;
        });
        return Json(Describe(user, choices));
    }

    [HttpDelete("v1/notifications/mine/pause")]
    [Authorize]
    public ActionResult ResumeMine()
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        var choices = _store.Write(user.Id, d =>
        {
            d.Choices.Pause = null;
            return d.Choices;
        });
        return Json(Describe(user, choices));
    }

    [HttpPost("v1/notifications/mine/shows/{seriesId}/mute")]
    [Authorize]
    public ActionResult MuteShow([FromRoute] string seriesId)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        if (NormalId(seriesId) is not string id)
        {
            return BadRequest();
        }

        var choices = _store.Write(user.Id, d =>
        {
            if (!d.Choices.MutedShows.Contains(id))
            {
                d.Choices.MutedShows.Add(id);
            }

            return d.Choices;
        });
        return Json(Describe(user, choices));
    }

    [HttpDelete("v1/notifications/mine/shows/{seriesId}/mute")]
    [Authorize]
    public ActionResult UnmuteShow([FromRoute] string seriesId)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        if (NormalId(seriesId) is not string id)
        {
            return BadRequest();
        }

        var choices = _store.Write(user.Id, d =>
        {
            d.Choices.MutedShows.Remove(id);
            return d.Choices;
        });
        return Json(Describe(user, choices));
    }

    /// <summary>
    /// Sends a test notification to the caller's devices, whatever their
    /// choices. Answers how many devices it reached; 409 when no Firebase
    /// service account is set.
    /// </summary>
    [HttpPost("v1/notifications/mine/test")]
    [Authorize]
    public async Task<ActionResult> TestPush()
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        if (!FcmClient.IsConfigured)
        {
            return Conflict();
        }

        var reached = await _notifier.SendAsync(
            user.Id,
            "test",
            lang => new Note(PushTexts.Get(lang, "test"), PushTexts.Get(lang, "testBody"), "new-content", "general", new Dictionary<string, object?>()),
            ignoreChoices: true).ConfigureAwait(false);
        return Json(new { reached });
    }

    // ---- Awaited titles ----------------------------------------------------

    [HttpGet("v1/notifications/mine/awaited")]
    [Authorize]
    public ActionResult GetAwaited()
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        return Json(_store.Read(user.Id, d => d.Awaited.ToList()));
    }

    [HttpPost("v1/notifications/mine/awaited")]
    [Authorize]
    public ActionResult AddAwaited([FromBody] AwaitTitleRequest request)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        var title = request.Title?.Trim();
        if (request.MediaType is not ("movie" or "tv") || request.TmdbId <= 0
            || string.IsNullOrEmpty(title) || title.Length > LongestTitle)
        {
            return BadRequest();
        }

        var full = false;
        var list = _store.Write(user.Id, d =>
        {
            if (!d.Awaited.Any(a => a.MediaType == request.MediaType && a.TmdbId == request.TmdbId))
            {
                if (d.Awaited.Count >= MostAwaited)
                {
                    full = true;
                }
                else
                {
                    d.Awaited.Add(new AwaitedTitle
                    {
                        MediaType = request.MediaType,
                        TmdbId = request.TmdbId,
                        TvdbId = request.TvdbId,
                        Title = title,
                        Year = request.Year,
                        AddedAt = DateTime.UtcNow,
                    });
                }
            }

            return d.Awaited.ToList();
        });
        return full ? BadRequest() : Json(list);
    }

    [HttpDelete("v1/notifications/mine/awaited/{mediaType}/{tmdbId:int}")]
    [Authorize]
    public ActionResult RemoveAwaited([FromRoute] string mediaType, [FromRoute] int tmdbId)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        var list = _store.Write(user.Id, d =>
        {
            d.Awaited.RemoveAll(a => a.MediaType == mediaType && a.TmdbId == tmdbId);
            return d.Awaited.ToList();
        });
        return Json(list);
    }

    // ---- Library filter: dynamic range -------------------------------------

    private const int MostLibraries = 50;

    /// <summary>
    /// The dynamic range of every film and episode below the given libraries
    /// (<c>parentId</c>, repeated or comma separated) that the caller may see:
    /// <c>{ "version": 1, "kinds": [...], "libraries": [ids], "items": [[id, kind], ...] }</c>,
    /// kind one of SDR, HDR10, HDR10Plus, HLG, DV. Ids in the server's
    /// spelling (32 hex digits). Items without a known range are left out,
    /// libraries the caller cannot see too.
    /// </summary>
    [HttpGet("v1/library/video-ranges")]
    [Authorize]
    public ActionResult GetVideoRanges([FromQuery] string[] parentId)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        var ids = new List<Guid>();
        foreach (var part in parentId.SelectMany(p => p.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            if (!Guid.TryParse(part, out var id) || id == Guid.Empty)
            {
                return BadRequest("bad parentId");
            }

            if (!ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        if (ids.Count == 0 || ids.Count > MostLibraries)
        {
            return BadRequest("parentId: 1 to " + MostLibraries + " ids");
        }

        var result = _videoRanges.For(user, ids);
        var items = new JsonArray();
        foreach (var (id, kind) in result.Items)
        {
            items.Add(new JsonArray(id.ToString("N"), kind));
        }

        Response.Headers["Server-Timing"] = FormattableString.Invariant(
            $"ranges;dur={result.Milliseconds:0.0};desc=\"{result.Source}\"");
        Response.Headers.CacheControl = "private, no-cache";
        return Json(new JsonObject
        {
            ["version"] = 1,
            ["kinds"] = new JsonArray(VideoRanges.KindNames.Select(k => (JsonNode?)k).ToArray()),
            ["libraries"] = new JsonArray(result.Libraries.Select(l => (JsonNode?)l.ToString("N")).ToArray()),
            ["items"] = items,
        });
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

        // Not part of the free-form JSON: set on the page as a list of
        // libraries, and always locked, so the app cannot show them again.
        var excluded = Plugin.Instance?.Configuration.HomeExcludedLibraries?
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (excluded is { Length: > 0 })
        {
            var names = new JsonArray();
            foreach (var name in excluded)
            {
                names.Add(JsonValue.Create(name));
            }

            settings["homeExcludedLibraries"] = new JsonObject
            {
                ["locked"] = true,
                ["value"] = names,
            };
        }

        // The language lists of the library filters: set on the page, locked.
        AddLockedList(settings, "languageFavorites", Plugin.Instance?.Configuration.LanguageFavorites);
        AddLockedList(settings, "languageHidden", Plugin.Instance?.Configuration.LanguageHidden);

        // Libraries whose pages show no "Play" and "Shuffle" buttons in the app.
        AddLockedList(settings, "libraryPlayHidden", Plugin.Instance?.Configuration.LibraryPlayHidden);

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

    /// <summary>Sets <paramref name="key"/> to the non-empty, trimmed, distinct <paramref name="items"/>, locked; nothing when there are none.</summary>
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
            foreach (var (row, libId, libName) in expanded)
            {
            var section = new JsonObject();
            if (!string.IsNullOrWhiteSpace(row.Title))
            {
                section["title"] = row.Title.Trim();
            }

            section["orientation"] = string.Equals(row.Orientation, "horizontal", StringComparison.OrdinalIgnoreCase)
                ? "horizontal"
                : "vertical";
            if (perLibrary)
            {
                section["title"] = (row.Title ?? string.Empty).Replace("{library}", libName, StringComparison.OrdinalIgnoreCase).Trim();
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

    internal static void AddLockedList(JsonObject settings, string key, string[]? items)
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
            ["locked"] = true,
            ["value"] = array,
        };
    }

    /// <summary>Removes anything that looks like a credential, at any depth.</summary>
    private static void Redact(JsonNode? node)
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

    private static IEnumerable<(string Key, string Family)> EventsFor(User user)
    {
        var admin = IsAdmin(user);
        return Events.Where(e => admin || !e.AdminOnly).Select(e => (e.Key, e.Family));
    }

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

    private List<NamedRef> LibrariesOf(User user) =>
        _libraryManager.GetUserRootFolder()
            .GetChildren(user, true)
            .Where(f => f is not MediaBrowser.Controller.Entities.ICollectionFolder { CollectionType: Jellyfin.Data.Enums.CollectionType.playlists })
            .Select(f => new NamedRef { Id = f.Id.ToString("N"), Name = f.Name })
            .ToList();

    private MyNotifications Describe(User user, StoredChoices choices)
    {
        var pause = choices.Pause is { Until: DateTime until } && until <= DateTime.UtcNow ? null : choices.Pause;
        return new MyNotifications
        {
            Pause = pause,
            Events = EventsFor(user)
                .Select(e => new MyEvent
                {
                    Key = e.Key,
                    Family = e.Family,
                    Enabled = !choices.Events.TryGetValue(e.Key, out var on) || on,
                })
                .ToList(),
            Libraries = LibrariesOf(user)
                .Select(l => new MyLibrary { Id = l.Id, Name = l.Name, Enabled = !choices.MutedLibraries.Contains(l.Id) })
                .ToList(),
            Follow = choices.Follow,
            MutedShows = choices.MutedShows
                .Select(id => new NamedRef
                {
                    Id = id,
                    Name = Guid.TryParse(id, out var g) ? _libraryManager.GetItemById(g)?.Name ?? id : id,
                })
                .ToList(),
        };
    }

    private static string? NormalId(string? id) =>
        Guid.TryParse(id, out var g) && g != Guid.Empty ? g.ToString("N") : null;

    private static string? Clip(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, max)];

    private static string? SafeUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.ToString().TrimEnd('/')
            : null;
}
