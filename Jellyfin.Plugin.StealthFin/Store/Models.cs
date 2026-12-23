// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.StealthFin.Store;

/// <summary>Everything the plugin keeps for one account.</summary>
public class UserData
{
    /// <summary>
    /// The account's own app settings, shared by all its devices: setting key
    /// to value as the app stores it. Device-bound settings are never sent.
    /// </summary>
    [JsonPropertyName("settings")]
    public Dictionary<string, System.Text.Json.Nodes.JsonNode?> Settings { get; set; } = new();
}
