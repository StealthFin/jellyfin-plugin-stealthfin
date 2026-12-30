// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text.Json.Nodes;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.StealthFin.Configuration;
using Jellyfin.Plugin.StealthFin.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.StealthFin.Api;

/// <summary>The titles of the app's device check, see <see cref="CheckPlan"/> and <see cref="CheckFilmSearch"/>.</summary>
public partial class StealthFinController
{
    private const int MostSuggestions = 10;
    private const int MostAsked = 50;

    /// <summary>
    /// The titles for the device check: <c>{ "films": ["&lt;id&gt;", ...],
    /// "notFound": ["&lt;format&gt;", ...] }</c>. At most 30 ids in the server's
    /// spelling (32 hex digits), in the order the app should take them: what the
    /// administrator chose, and for the other formats what the plugin found.
    /// Only films and episodes that still exist and that the caller may see
    /// (library access, age limit) are listed; no names, no paths.
    /// <c>notFound</c> holds the formats that nothing the caller may see has; a
    /// format in doubt is left out. It is only there when the plugin has
    /// searched the whole library and nothing changed since. The answer never
    /// waits for a search.
    /// </summary>
    [HttpGet("v1/check/films")]
    [Authorize]
    public ActionResult GetCheckFilms()
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        var (plan, isCertain) = _checkFilms.For(user, Plugin.Instance?.Configuration ?? new PluginConfiguration());
        Response.Headers.CacheControl = "private, no-cache";
        return Json(CheckAnswer(plan, isCertain));
    }

    /// <summary>The answer of <see cref="GetCheckFilms"/>.</summary>
    public static JsonObject CheckAnswer(CheckPlan plan, bool isCertain)
    {
        var answer = new JsonObject { ["films"] = Strings(plan.Films.Select(id => id.ToString("N"))) };
        if (isCertain)
        {
            answer["notFound"] = Strings(plan.Missing.Select(format => CheckFormats.All[format]));
        }

        return answer;
    }

    /// <summary>
    /// For the settings page, administrators only: how the search is going and
    /// what each format has. <c>chosen</c> is the title set by hand (also one
    /// that is gone), <c>lost</c> says that it does not have the format any more,
    /// <c>found</c> is the one the search picks if none is set. <c>unused</c>
    /// are the titles of the old list that are needed for no format.
    /// </summary>
    [HttpGet("v1/check/search")]
    [Authorize]
    public ActionResult GetCheckSearch() => ForAdmin(user => Json(SearchState(user)));

    /// <summary>Starts a search, unless one is running. Answers at once, as <see cref="GetCheckSearch"/>.</summary>
    [HttpPost("v1/check/search")]
    [Authorize]
    public ActionResult StartCheckSearch() => ForAdmin(user =>
    {
        _ = _checkFilms.Start();
        return Json(SearchState(user));
    });

    /// <summary>Stops a running search. What an earlier one found stays.</summary>
    [HttpDelete("v1/check/search")]
    [Authorize]
    public ActionResult StopCheckSearch() => ForAdmin(user =>
    {
        _checkFilms.Stop();
        return Json(SearchState(user));
    });

    /// <summary>For the settings page, administrators only: titles that suit a format, <c>{ "films": [ids] }</c>, the best one first.</summary>
    [HttpGet("v1/check/suggestions")]
    [Authorize]
    public ActionResult GetCheckSuggestions([FromQuery] string? format) => ForAdmin(user =>
    {
        var place = CheckFormats.PlaceOf(format);
        return place < 0
            ? BadRequest("bad format")
            : Json(new JsonObject { ["films"] = Strings(_checkFilms.Suggestions(user, place, MostSuggestions).Select(id => id.ToString("N"))) });
    });

    /// <summary>For the settings page, administrators only: what titles are good for, <c>{ "formats": { "&lt;id&gt;": ["&lt;format&gt;", ...] } }</c>.</summary>
    [HttpGet("v1/check/formats")]
    [Authorize]
    public ActionResult GetCheckFormats([FromQuery] string[] ids) => ForAdmin(user =>
    {
        if (ParentIds(ids) is not List<Guid> asked || asked.Count is 0 or > MostAsked)
        {
            return BadRequest("ids: 1 to " + MostAsked);
        }

        var formats = new JsonObject();
        foreach (var (id, mask) in _checkFilms.FormatsOf(user, asked))
        {
            formats[id.ToString("N")] = Strings(CheckFormats.Of(mask).Select(place => CheckFormats.All[place]));
        }

        return Json(new JsonObject { ["formats"] = formats });
    });

    private ActionResult ForAdmin(Func<User, ActionResult> answer)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        Response.Headers.CacheControl = "private, no-cache";
        return IsAdmin(user) ? answer(user) : Forbid();
    }

    private JsonObject SearchState(User user)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        // As it counts now, with what the list of 0.30.0 covers, and as if nothing were chosen.
        var (now, _) = _checkFilms.For(user, config);
        var (free, _) = _checkFilms.For(user, new PluginConfiguration { DeviceCheckSearch = true });
        var choices = DeviceCheckFilms.Choices(config.DeviceCheckChoices);
        var state = _checkFilms.Now();
        return new JsonObject
        {
            ["running"] = state.IsRunning,
            ["done"] = state.Done,
            ["total"] = state.Total,
            ["finished"] = state.FinishedAt?.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ["failed"] = state.HasFailed,
            ["formats"] = new JsonArray(CheckFormats.All.Select((id, place) => (JsonNode?)new JsonObject
            {
                ["id"] = id,
                ["chosen"] = (choices.TryGetValue(place, out var film) ? film : now.Chosen[place])?.ToString("N"),
                ["lost"] = choices.ContainsKey(place) && now.Chosen[place] is null,
                ["found"] = (now.Found[place] ?? free.Found[place])?.ToString("N"),
            }).ToArray()),
            ["unused"] = Strings(DeviceCheckFilms.Clean(config.DeviceCheckFilms)
                .Where(id => !now.Chosen.Contains(id) && !choices.ContainsValue(id)).Select(id => id.ToString("N"))),
        };
    }

    private static JsonArray Strings(IEnumerable<string> values) => new(values.Select(value => (JsonNode?)value).ToArray());
}
