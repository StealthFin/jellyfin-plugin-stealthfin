// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Jellyfin.Plugin.StealthFin.Images;

/// <summary>What was rendered for one image (type and index) of one item.</summary>
public class SlotState
{
    /// <summary>The server's image tag at that time; another tag means the image changed.</summary>
    public string Tag { get; set; } = string.Empty;

    /// <summary>Variant id to the cache file the server made for it.</summary>
    public Dictionary<string, string> Files { get; set; } = new();
}

/// <summary>What the plugin has rendered, so a run renders only what is missing or changed.</summary>
public class PrerenderState
{
    /// <summary>Item id (N), then image slot ("Primary/0"), to its state.</summary>
    public Dictionary<string, Dictionary<string, SlotState>> Items { get; set; } = new();
}
