// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.StealthFin.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.StealthFin.Api;

/// <summary>The library filter for dynamic range, see <see cref="VideoRanges"/>.</summary>
public partial class StealthFinController
{
    private const int MostLibraries = 50;

    /// <summary>
    /// The dynamic range of every film and episode below the given libraries
    /// (<c>parentId</c>, repeated or comma separated) that the caller may see:
    /// <c>{ "version": 1, "kinds": [...], "libraries": [ids], "items": [[id, kind], ...] }</c>,
    /// kind one of SDR, HDR10, HDR10Plus, HLG, DV. Ids in the server's
    /// spelling (32 hex digits). Items are films and episodes, followed by a pair
    /// (series id, kind) for each kind among the episodes of a series that the
    /// caller may see. Items without a known range are left out, libraries
    /// and series the caller cannot see too.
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
}
