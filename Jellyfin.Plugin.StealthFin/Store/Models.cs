// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.StealthFin.Store;

/// <summary>Everything the plugin keeps for one account.</summary>
public class UserData
{
    [JsonPropertyName("devices")]
    public List<PushDevice> Devices { get; set; } = new();

    [JsonPropertyName("choices")]
    public StoredChoices Choices { get; set; } = new();

    [JsonPropertyName("awaited")]
    public List<AwaitedTitle> Awaited { get; set; } = new();

    /// <summary>
    /// The account's own app settings, shared by all its devices: setting key
    /// to value as the app stores it. Device-bound settings are never sent.
    /// </summary>
    [JsonPropertyName("settings")]
    public Dictionary<string, System.Text.Json.Nodes.JsonNode?> Settings { get; set; } = new();
}

/// <summary>A device that wants pushes, as the app registers it.</summary>
public class PushDevice
{
    [JsonPropertyName("deviceId")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("token")]
    public string Token { get; set; } = string.Empty;

    [JsonPropertyName("language")]
    public string? Language { get; set; }

    [JsonPropertyName("serverUrl")]
    public string? ServerUrl { get; set; }

    [JsonPropertyName("channels")]
    public int Channels { get; set; }

    [JsonPropertyName("categories")]
    public int Categories { get; set; }

    [JsonPropertyName("updated")]
    public DateTime Updated { get; set; }
}

/// <summary>A person's notification choices as stored; the answer adds names.</summary>
public class StoredChoices
{
    /// <summary>Event key to on/off. A key not in here is on.</summary>
    [JsonPropertyName("events")]
    public Dictionary<string, bool> Events { get; set; } = new();

    [JsonPropertyName("mutedLibraries")]
    public List<string> MutedLibraries { get; set; } = new();

    [JsonPropertyName("follow")]
    public FollowChoice Follow { get; set; } = new();

    [JsonPropertyName("mutedShows")]
    public List<string> MutedShows { get; set; } = new();

    [JsonPropertyName("pause")]
    public Pause? Pause { get; set; }
}

public class FollowChoice
{
    [JsonPropertyName("favorites")]
    public bool Favorites { get; set; } = true;

    [JsonPropertyName("started")]
    public bool Started { get; set; } = true;
}

/// <summary>A pause of every notification; no end is until turned back on.</summary>
public class Pause
{
    [JsonPropertyName("until")]
    public DateTime? Until { get; set; }
}

/// <summary>A title the person waits for (a Seerr title not yet on the server).</summary>
public class AwaitedTitle
{
    [JsonPropertyName("mediaType")]
    public string MediaType { get; set; } = "movie";

    [JsonPropertyName("tmdbId")]
    public int TmdbId { get; set; }

    [JsonPropertyName("tvdbId")]
    public int? TvdbId { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("year")]
    public int? Year { get; set; }

    [JsonPropertyName("addedAt")]
    public DateTime AddedAt { get; set; }

    [JsonPropertyName("arrived")]
    public bool Arrived { get; set; }

    /// <summary>The item (film or show) that arrived during a pause.</summary>
    [JsonPropertyName("arrivedItemId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ArrivedItemId { get; set; }
}

// ---- API shapes --------------------------------------------------------------

public class DeviceRegistration
{
    [JsonPropertyName("token")]
    public string? Token { get; set; }

    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; set; }

    [JsonPropertyName("userId")]
    public string? UserId { get; set; }

    [JsonPropertyName("language")]
    public string? Language { get; set; }

    [JsonPropertyName("serverUrl")]
    public string? ServerUrl { get; set; }

    [JsonPropertyName("capabilities")]
    public DeviceCapabilities? Capabilities { get; set; }
}

public class DeviceCapabilities
{
    [JsonPropertyName("channels")]
    public int Channels { get; set; }

    [JsonPropertyName("categories")]
    public int Categories { get; set; }
}

public class MyEvent
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("family")]
    public string Family { get; set; } = string.Empty;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }
}

public class NamedRef
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}

public class MyLibrary : NamedRef
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }
}

public class MyNotifications
{
    [JsonPropertyName("pause")]
    public Pause? Pause { get; set; }

    [JsonPropertyName("events")]
    public List<MyEvent> Events { get; set; } = new();

    [JsonPropertyName("libraries")]
    public List<MyLibrary> Libraries { get; set; } = new();

    [JsonPropertyName("follow")]
    public FollowChoice Follow { get; set; } = new();

    [JsonPropertyName("mutedShows")]
    public List<NamedRef> MutedShows { get; set; } = new();
}

public class MyNotificationsUpdate
{
    [JsonPropertyName("events")]
    public Dictionary<string, bool>? Events { get; set; }

    [JsonPropertyName("mutedLibraries")]
    public List<string>? MutedLibraries { get; set; }

    [JsonPropertyName("follow")]
    public FollowChoice? Follow { get; set; }
}

public class PauseRequest
{
    /// <summary>Hours, or null for until turned back on.</summary>
    [JsonPropertyName("hours")]
    public double? Hours { get; set; }
}

public class AwaitTitleRequest
{
    [JsonPropertyName("mediaType")]
    public string? MediaType { get; set; }

    [JsonPropertyName("tmdbId")]
    public int TmdbId { get; set; }

    [JsonPropertyName("tvdbId")]
    public int? TvdbId { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("year")]
    public int? Year { get; set; }
}
