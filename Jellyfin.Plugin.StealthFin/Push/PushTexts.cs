// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;

namespace Jellyfin.Plugin.StealthFin.Push;

/// <summary>The words of each notification, in the device's language (German or English).</summary>
public static class PushTexts
{
    private static readonly Dictionary<string, (string De, string En)> Texts = new()
    {
        ["newMovie"] = ("Neuer Film", "New movie"),
        ["newMovies"] = ("{0} neue Filme", "{0} new movies"),
        ["newMoviesBody"] = ("{0} und weitere", "{0} and more"),
        ["newEpisode"] = ("Neue Folge: {0}", "New episode: {0}"),
        ["newEpisodes"] = ("{0} neue Folgen: {1}", "{0} new episodes: {1}"),
        ["awaited"] = ("Jetzt da: {0}", "Now here: {0}"),
        ["awaitedBody"] = ("Worauf du gewartet hast, ist auf dem Server.", "What you waited for is on the server."),
        ["lockedOut"] = ("Konto gesperrt", "Account locked"),
        ["lockedOutBody"] = ("{0} wurde nach zu vielen Fehlversuchen gesperrt.", "{0} was locked after too many failed sign-ins."),
        ["signInFailed"] = ("Anmeldung fehlgeschlagen", "Sign-in failed"),
        ["signInFailedBody"] = ("{0} von {1}", "{0} from {1}"),
        ["sessionStarted"] = ("{0} ist online", "{0} is online"),
        ["sessionStartedBody"] = ("{0} auf {1}", "{0} on {1}"),
        ["playbackStarted"] = ("{0} schaut", "{0} is watching"),
        ["taskFailed"] = ("Aufgabe fehlgeschlagen", "Task failed"),
        ["pluginChanged"] = ("Plugin geändert", "Plugin changed"),
        ["pluginInstalled"] = ("{0} {1} installiert", "{0} {1} installed"),
        ["pluginUpdated"] = ("{0} auf {1} aktualisiert", "{0} updated to {1}"),
        ["pluginUninstalled"] = ("{0} entfernt", "{0} removed"),
        ["test"] = ("StealthFin", "StealthFin"),
        ["testBody"] = ("Push kommt an.", "Push works."),
    };

    public static string Get(string? language, string key, params object[] args)
    {
        var (de, en) = Texts[key];
        var german = language?.StartsWith("de", StringComparison.OrdinalIgnoreCase) == true;
        return string.Format(CultureInfo.InvariantCulture, german ? de : en, args);
    }
}
