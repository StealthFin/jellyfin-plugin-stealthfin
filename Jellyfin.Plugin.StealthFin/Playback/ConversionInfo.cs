// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Nodes;

namespace Jellyfin.Plugin.StealthFin.Playback;

/// <summary>
/// What a running conversion really uses, read from the arguments the server
/// started ffmpeg with. Only names of decoders and encoders leave this class,
/// never the arguments themselves: they contain paths.
/// </summary>
internal static class ConversionInfo
{
    /// <summary>The endings ffmpeg gives the encoders of a chip.</summary>
    private static readonly string[] HardwareEndings =
        ["qsv", "nvenc", "amf", "vaapi", "videotoolbox", "rkmpp", "v4l2m2m"];

    public static JsonObject From(string arguments)
    {
        var words = Split(arguments);
        var input = words.IndexOf("-i");
        var before = input < 0 ? words : words.GetRange(0, input);
        var after = input < 0 ? words : words.GetRange(input, words.Count - input);

        var result = new JsonObject { ["version"] = 1 };
        if (Codec(after, 'v') is string video)
        {
            var part = Encoder(video);
            if (video != "copy")
            {
                // ffmpeg falls back to software by itself if the chip cannot decode the film.
                part["decoder"] = ValueOf(before, "-hwaccel") is string method && method != "none" ? method : "software";
            }

            result["video"] = part;
        }

        if (Codec(after, 'a') is string audio)
        {
            result["audio"] = Encoder(audio);
        }

        return result;
    }

    private static JsonObject Encoder(string name)
    {
        var ending = name[(name.LastIndexOf('_') + 1)..];
        return new JsonObject
        {
            ["copied"] = name == "copy",
            ["encoder"] = name == "copy" ? null : name,
            ["hardware"] = name == "copy" ? null : HardwareEndings.Contains(ending) ? ending : "none",
        };
    }

    /// <summary>The value of <c>-codec:v:0</c>, <c>-c:v</c>, <c>-vcodec</c> and the like; the last one counts.</summary>
    private static string? Codec(List<string> words, char stream)
    {
        for (var i = words.Count - 2; i >= 0; i--)
        {
            var parts = words[i].Split(':');
            if ((parts[0] is ("-codec" or "-c") && parts.Length > 1 && parts[1] == stream.ToString()) || words[i] == $"-{stream}codec")
            {
                return words[i + 1];
            }
        }

        return null;
    }

    private static string? ValueOf(List<string> words, string name)
    {
        var at = words.IndexOf(name);
        return at >= 0 && at + 1 < words.Count ? words[at + 1] : null;
    }

    /// <summary>Splits at blanks outside of quotes, so a file name cannot pass for an argument.</summary>
    private static List<string> Split(string arguments)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        var quoted = false;
        var begun = false;
        for (var i = 0; i < arguments.Length; i++)
        {
            var c = arguments[i];
            if (c == '\\' && i + 1 < arguments.Length && arguments[i + 1] is ('"' or '\\'))
            {
                word.Append(arguments[++i]);
                begun = true;
            }
            else if (c == '"')
            {
                quoted = !quoted;
                begun = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (begun)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    begun = false;
                }
            }
            else
            {
                word.Append(c);
                begun = true;
            }
        }

        if (begun)
        {
            words.Add(word.ToString());
        }

        return words;
    }
}
