// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.StealthFin.Library;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.StealthFin.Api;

/// <summary>The titles of the app's device check, see <see cref="DeviceCheckFilms"/>.</summary>
public partial class StealthFinController
{
    /// <summary>
    /// The titles the administrator chose for the device check:
    /// <c>{ "films": ["&lt;id&gt;", ...] }</c> in the chosen order, ids in the
    /// server's spelling (32 hex digits). Only films and episodes that still
    /// exist and that the caller may see (library access, age limit) are
    /// listed; no names, no paths. An empty list is a normal answer.
    /// </summary>
    [HttpGet("v1/check/films")]
    [Authorize]
    public ActionResult GetCheckFilms()
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        var films = DeviceCheckFilms.Visible(
            Plugin.Instance?.Configuration.DeviceCheckFilms,
            id => _libraryManager.GetItemById(id) is (Movie or Episode) and { IsVirtualItem: false } item && item.IsVisibleStandalone(user));

        Response.Headers.CacheControl = "private, no-cache";
        return Json(new JsonObject { ["films"] = new JsonArray(films.Select(id => (JsonNode?)id).ToArray()) });
    }
}
