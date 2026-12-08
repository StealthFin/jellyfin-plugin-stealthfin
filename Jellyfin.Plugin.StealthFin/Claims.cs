// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Security.Claims;

namespace Jellyfin.Plugin.StealthFin;

/// <summary>
/// The claims Jellyfin's authentication handler puts on every request
/// (Jellyfin.Api's InternalClaimTypes, which plugins cannot reference).
/// </summary>
internal static class Claims
{
    private const string UserIdClaim = "Jellyfin-UserId";
    private const string DeviceIdClaim = "Jellyfin-DeviceId";

    public static Guid? UserId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirst(UserIdClaim)?.Value, out var id) && id != Guid.Empty
            ? id
            : null;

    public static string? DeviceId(ClaimsPrincipal principal)
    {
        var value = principal.FindFirst(DeviceIdClaim)?.Value;
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
