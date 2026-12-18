using Content.Server.CMU14.Radio;
using Content.Shared._RMC14.Language.Prototypes;
using Content.Shared._RMC14.Language.Systems;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.Radio;
using Robust.Shared.Prototypes;

namespace Content.Server.Chat.Systems;

/// <summary>
/// Radio emotes: a radio message that starts with <c>*</c> or <c>@</c> goes out as an action,
/// <c>;*crackles to life. "Can anyone hear me?"</c>. Quoted parts are treated as speech: they go
/// through accents and language, and the people next to you hear them whispered.
/// </summary>
public sealed partial class ChatSystem
{
    private bool CMUTrySendRadioEmote(
        EntityUid source,
        string message,
        ChatTransmitRange range,
        RadioChannelPrototype? channel,
        string? nameOverride,
        bool hideLog,
        bool ignoreActionBlocker,
        ProtoId<LanguagePrototype> language)
    {
        var trimmed = message.TrimStart();
        if (channel == null ||
            trimmed.Length == 0 ||
            trimmed[0] != EmotesPrefix && trimmed[0] != EmotesAltPrefix)
        {
            return false;
        }

        var body = trimmed[1..].Trim();
        if (body.Length == 0)
            return true;

        if (!ignoreActionBlocker && !_actionBlocker.CanEmote(source))
            return true;

        if (!_prototypeManager.TryIndex(language, out var languagePrototype))
        {
            language = SharedLanguageSystem.CommonLanguage;
            _prototypeManager.TryIndex(language, out languagePrototype);
        }

        var needsSpeech = languagePrototype?.NeedsSpeech ?? true;
        var canSpeak = !needsSpeech || ignoreActionBlocker || _actionBlocker.CanSpeak(source);
        var spoken = CMURadioEmote.SpokenParts(body);

        var onAir = CMURadioEmote.MapSpeech(
            body,
            said =>
            {
                if (!canSpeak)
                    return string.Empty;

                said = TransformSpeech(source, SanitizeMessageCapital(said));
                return _language.ObfuscateMessageForSpeaker(source, said, language);
            },
            Loc.GetString("cmu-emote-speech-muffled"));

        // the people standing next to you hear what you say into the mic, not the action
        if (canSpeak && spoken.Count > 0)
        {
            SendEntityWhisperWithLanguage(
                source,
                string.Join(' ', spoken),
                range,
                null,
                nameOverride,
                hideLog: true,
                ignoreActionBlocker,
                language);
        }

        RaiseLocalEvent(source,
            new EntitySpokeEvent(source, CMURadioEmote.Mark(onAir), channel, null, language),
            true);

        if (!hideLog)
            _adminLogger.Add(LogType.Chat, LogImpact.Low, $"Radio emote from {ToPrettyString(source):user} on {channel.ID} in {language}: {body:spoken}");

        return true;
    }
}
