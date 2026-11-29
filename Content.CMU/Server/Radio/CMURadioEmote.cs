using System.Text;
using System.Text.RegularExpressions;

namespace Content.Server.CMU14.Radio;

/// <summary>
/// Radio emotes: <c>;*crackles to life. "Can anyone hear me?"</c>.
/// The emote travels as an ordinary radio message with an invisible marker in front, so every
/// relay, retransmission and garble path carries it unchanged. Only the wraps that render a radio
/// line check for the marker and drop the "says," for an emote line.
/// </summary>
public static class CMURadioEmote
{
    /// <summary>U+2063 INVISIBLE SEPARATOR. Never typed by players and renders as nothing.</summary>
    public const char Marker = '⁣';

    private static readonly Regex QuoteRegex = new("[\"“”]([^\"“”]*)[\"“”]", RegexOptions.Compiled);

    public static string Mark(string body) => Marker + body;

    public static string Strip(string message) => message.Replace(Marker.ToString(), string.Empty);

    public static bool TryGetBody(string message, out string body)
    {
        if (message.Length > 0 && message[0] == Marker)
        {
            body = message[1..];
            return true;
        }

        body = message;
        return false;
    }

    /// <summary>
    /// Applies <paramref name="speech"/> to each quoted part of an emote, leaving the action text alone.
    /// Empty results are replaced by <paramref name="muffled"/>.
    /// </summary>
    public static string MapSpeech(string body, Func<string, string> speech, string muffled = "...")
    {
        var result = new StringBuilder();
        var last = 0;
        foreach (Match match in QuoteRegex.Matches(body))
        {
            result.Append(body, last, match.Index - last);
            last = match.Index + match.Length;

            var said = match.Groups[1].Value.Trim();
            if (said.Length == 0)
            {
                result.Append(match.Value);
                continue;
            }

            said = speech(said);
            result.Append('"').Append(said.Length == 0 ? muffled : said).Append('"');
        }

        result.Append(body, last, body.Length - last);
        return result.ToString();
    }

    /// <summary>The quoted parts of an emote, in order.</summary>
    public static List<string> SpokenParts(string body)
    {
        var parts = new List<string>();
        foreach (Match match in QuoteRegex.Matches(body))
        {
            var said = match.Groups[1].Value.Trim();
            if (said.Length > 0)
                parts.Add(said);
        }

        return parts;
    }
}
