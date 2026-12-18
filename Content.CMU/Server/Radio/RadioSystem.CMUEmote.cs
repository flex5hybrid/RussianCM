using Content.Server.CMU14.Radio;
using Content.Shared.Radio;
using Robust.Shared.Utility;

namespace Content.Server.Radio.EntitySystems;

public sealed partial class RadioSystem
{
    /// <summary>
    /// The radio line for a <see cref="CMURadioEmote"/>: <c>[Channel] Name crackles to life.</c>
    /// The body is one unbroken run of text so jamming garble can still find and replace it.
    /// </summary>
    private string CMUWrapRadioEmote(
        RadioChannelPrototype channel,
        string fontId,
        int fontSize,
        string escapedName,
        string body,
        bool escapeMarkup)
    {
        return Loc.GetString("cmu-chat-radio-emote-wrap",
            ("color", channel.Color),
            ("fontType", fontId),
            ("fontSize", fontSize),
            ("channel", $"\\[{channel.LocalizedName}\\]"),
            ("name", escapedName),
            ("message", escapeMarkup ? FormattedMessage.EscapeText(body) : body));
    }
}
