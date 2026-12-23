// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.StealthFin.Store;

/// <summary>
/// A text the app keeps for one account, so that all its devices share it. The
/// plugin stores it as it is and never looks into it.
/// </summary>
public class DataPackage
{
    /// <summary>Goes up with every change. 0 stands for a package nobody has written yet.</summary>
    [JsonPropertyName("revision")]
    public long Revision { get; set; }

    /// <summary>What the app sent last, null for nothing.</summary>
    [JsonPropertyName("data")]
    public string? Data { get; set; }
}

/// <summary>All packages of one account.</summary>
public class AccountPackages
{
    /// <summary>The packages by name.</summary>
    [JsonPropertyName("packages")]
    public Dictionary<string, DataPackage> Packages { get; set; } = new();
}

public enum PackageAnswer
{
    Stored,

    /// <summary>Another device has written since the caller read. Nothing has changed.</summary>
    Outdated,

    /// <summary>The account has as many packages as it may have.</summary>
    TooMany,
}

/// <summary>The rules for the packages of one account.</summary>
public static class DataPackages
{
    public const int Most = 10;
    public const int LongestData = 256 * 1024;

    /// <summary>Refused before it is read. The text grows as JSON, up to six bytes for one.</summary>
    public const int LongestRequest = 2 * 1024 * 1024;

    public static DataPackage Of(AccountPackages account, string name) =>
        account.Packages.TryGetValue(name, out var package)
            ? new DataPackage { Revision = package.Revision, Data = package.Data }
            : new DataPackage();

    /// <summary>
    /// Replaces the package, but only if the caller has seen the stored one, so
    /// that two devices never overwrite each other's change unnoticed.
    /// </summary>
    /// <param name="account">The account the package belongs to.</param>
    /// <param name="name">The name of the package.</param>
    /// <param name="revision">The revision the caller has read, 0 for none.</param>
    /// <param name="data">The new text, null to empty the package.</param>
    /// <returns>What happened, and the package as it is stored afterwards.</returns>
    public static (PackageAnswer Answer, DataPackage Now) Put(AccountPackages account, string name, long revision, string? data)
    {
        var stored = Of(account, name);
        if (stored.Revision != revision)
        {
            return (PackageAnswer.Outdated, stored);
        }

        if (!account.Packages.ContainsKey(name) && account.Packages.Count >= Most)
        {
            return (PackageAnswer.TooMany, stored);
        }

        // The entry stays when it is emptied: its revision must never start anew.
        account.Packages[name] = new DataPackage { Revision = revision + 1, Data = data };
        return (PackageAnswer.Stored, Of(account, name));
    }
}
