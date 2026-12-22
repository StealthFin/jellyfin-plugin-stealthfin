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
                part["decoder"] = Decoder(before);
            }

            result["video"] = part;
        }

        if (Codec(after, 'a') is string audio)
        {
            result["audio"] = Encoder(audio);
        }

        return result;
    }

    /// <summary>
    /// What ffmpeg was told to decode the film with. If the chip cannot do it,
    /// ffmpeg may still fall back to software by itself, and nobody hears of it.
    /// </summary>
    private static string Decoder(List<string> before)
    {
        if (ValueOf(before, "-hwaccel") is string method && method != "none")
        {
            return method;
        }

        // Some chips have decoders of their own name, such as h264_cuvid.
        var ending = Codec(before, 'v') is string name ? Ending(name) : string.Empty;
        return ending == "cuvid" || HardwareEndings.Contains(ending) ? ending : "software";
    }

    private static string Ending(string name) => name[(name.LastIndexOf('_') + 1)..];

    private static JsonObject Encoder(string name)
    {
        var ending = Ending(name);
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
                return Name(words[i + 1]);
            }
        }

        return null;
    }

    private static string? ValueOf(List<string> words, string name)
    {
        var at = words.IndexOf(name);
        return at >= 0 && at + 1 < words.Count ? Name(words[at + 1]) : null;
    }

    /// <summary>Only what looks like the name of a codec or method gets out.</summary>
    private static string? Name(string word) =>
        word.Length is > 0 and <= 40 && word.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_') ? word : null;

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
