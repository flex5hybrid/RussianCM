using System.Text.RegularExpressions;
using Robust.Shared.Utility;

namespace Content.Server.Chat.Systems;

/// <summary>
/// Speech tone tags: <c>|quietly| Hold on.</c> reads as <c>Smith says quietly, "Hold on."</c>.
/// The tag only changes how the line is introduced; the spoken words are left alone.
/// </summary>
public sealed partial class ChatSystem
{
    public const int CMUSpeechToneMaxLength = 40;

    private static readonly Regex CMUSpeechToneRegex = new(@"^\s*\|([^|]+)\|\s*", RegexOptions.Compiled);
    private static readonly Regex CMUSpeechToneWhitespace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>
    /// Removes a leading <c>|tone|</c> tag from <paramref name="message"/>.
    /// Returns the tone escaped for markup, or null when there is no usable tag.
    /// </summary>
    public string? CMUExtractSpeechTone(ref string message)
    {
        var match = CMUSpeechToneRegex.Match(message);
        if (!match.Success)
            return null;

        var tone = FormattedMessage.RemoveMarkupPermissive(match.Groups[1].Value);
        tone = CMUSpeechToneWhitespace.Replace(tone, " ").Trim();
        if (tone.Length == 0 || tone.Length > CMUSpeechToneMaxLength)
            return null;

        message = SanitizeMessageCapital(message[match.Length..]);
        return FormattedMessage.EscapeText(tone);
    }

    private static string CMUApplySpeechTone(string verb, string? tone)
    {
        return tone == null ? verb : $"{verb} {tone}";
    }

    private static string CMUWhisperWrapKey(string? tone)
    {
        return tone == null
            ? "chat-manager-entity-whisper-wrap-message"
            : "cmu-chat-entity-whisper-tone-wrap-message";
    }
}
