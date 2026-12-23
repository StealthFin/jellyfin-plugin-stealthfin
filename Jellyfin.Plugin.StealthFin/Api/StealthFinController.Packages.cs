// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.StealthFin.Store;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.StealthFin.Api;

/// <summary>Texts the app keeps for an account, for all its devices, see <see cref="DataPackage"/>.</summary>
public partial class StealthFinController
{
    /// <summary>The package with its revision; 0 and null if nobody has written it yet.</summary>
    [HttpGet("v1/data/mine/{name}")]
    [Authorize]
    public ActionResult GetMyData([FromRoute] string name)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        if (!PackageName().IsMatch(name))
        {
            return BadRequest("bad name");
        }

        return Json(PackageJson(_packages.Read(user.Id, d => DataPackages.Of(d, name))));
    }

    /// <summary>
    /// Replaces the package. <c>revision</c> is the one the caller has read; if
    /// another device has written since, the answer is 409 with what is stored.
    /// </summary>
    [HttpPut("v1/data/mine/{name}")]
    [Authorize]
    [RequestSizeLimit(DataPackages.LongestRequest)]
    public ActionResult SetMyData([FromRoute] string name, [FromBody] JsonObject update)
    {
        if (Caller() is not User user)
        {
            return Unauthorized();
        }

        if (!PackageName().IsMatch(name))
        {
            return BadRequest("bad name");
        }

        if (update["revision"] is not JsonValue number || !number.TryGetValue<long>(out var revision) || revision < 0
            || !update.TryGetPropertyValue("data", out var node) || !IsTextOrNull(node))
        {
            return BadRequest("bad package");
        }

        var data = node?.GetValue<string>();
        if (data is not null && Encoding.UTF8.GetByteCount(data) > DataPackages.LongestData)
        {
            return StatusCode(413, "too large");
        }

        var (answer, now) = _packages.Write(
            user.Id,
            d => DataPackages.Put(d, name, revision, data),
            result => result.Answer == PackageAnswer.Stored);
        switch (answer)
        {
            case PackageAnswer.Outdated:
                var outdated = Json(PackageJson(now));
                outdated.StatusCode = 409;
                return outdated;
            case PackageAnswer.TooMany:
                return BadRequest("too many packages");
            default:
                return Json(new JsonObject { ["revision"] = now.Revision });
        }
    }

    private static bool IsTextOrNull(JsonNode? node) => node is null || node.GetValueKind() == JsonValueKind.String;

    private static JsonObject PackageJson(DataPackage package) =>
        new() { ["revision"] = package.Revision, ["data"] = package.Data };

    [GeneratedRegex("^[a-z][a-z0-9-]{0,31}\\z")]
    private static partial Regex PackageName();
}
