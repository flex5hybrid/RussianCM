using Content.Server.Chat.Managers;
using Content.Server.Administration.Logs; // CMU14
using Content.Server.Players;
using Content.Server._RMC14.Chat.Chat;
using Content.Shared.CMU14.Yautja;
using Content.Server.CMU14.Chat; // CMU14
using Content.Shared._RMC14.Chat;
using Content.Shared._RMC14.IdentityManagement;
using Content.Shared._RMC14.Language;
using Content.Shared._RMC14.Language.Prototypes;
using Content.Shared._RMC14.Language.Systems;
using Content.Shared._RMC14.Stun; // CMU14
using Content.Shared.Administration; // CMU14
using Content.Shared.Bed.Sleep; // CMU14
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.Ghost.Components; // CMU14
using Content.Shared.IdentityManagement;
using Content.Shared.Players;
using Content.Shared.Radio;
using Content.Shared.Speech; // CMU14
using Content.Shared.Speech.Muting; // CMU14
using Content.Shared.StatusEffectNew; // CMU14
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.Shared.Player;

namespace Content.Server.Chat.Systems;

public sealed partial class ChatSystem
{
    [Dependency] private Content.Server.CMU14.Language.MaskedVoiceSystem _maskedVoice = default!; // CMU14

    public ProtoId<LanguagePrototype> GetCurrentLanguageForSpeech(EntityUid source) // CMU14: share resolved speech language with recipient filtering
    {
        var currentLanguage = _language.GetCurrentLanguage(source);

        var languageEv = new DetermineLanguageEvent(source, currentLanguage);
        RaiseLocalEvent(source, ref languageEv);
        return languageEv.Language;
    }

    public string GetSpeakerNameForListener(EntityUid source, EntityUid? listener, string transformedName)
    {
        if (listener == null)
            return transformedName;

        // CMU14: clan chat names follow the bracer's name broadcast, same as identity
        if (TryComp<YautjaComponent>(source, out var sourceYautja)
            && HasComp<YautjaComponent>(listener.Value))
            return sourceYautja.BracerNameActive
                ? MetaData(source).EntityName
                : Loc.GetString(sourceYautja.IdentityName);

        // CMU14: admin ghosts see a Yautja's true name instead of the unknown mask
        if (HasComp<YautjaComponent>(source)
            && TryComp<GhostComponent>(listener.Value, out var listenerGhost)
            && listenerGhost.CanGhostInteract
            && _adminManager.HasAdminFlag(listener.Value, Content.Shared.Administration.AdminFlags.GhostSenses)) // cmu edit
            return MetaData(source).EntityName;

        if (TryComp<FixedIdentityComponent>(source, out var fixedIdentity) &&
            fixedIdentity.Name != null &&
            _whitelistSystem.IsWhitelistPass(fixedIdentity.Whitelist, listener.Value))
        {
            return Identity.Name(source, EntityManager, listener.Value).Name;
        }

        return transformedName;
    }

    private void SendEntitySpeakWithLanguage(
        EntityUid source,
        string originalMessage,
        ChatTransmitRange range,
        string? nameOverride,
        bool hideLog,
        bool ignoreActionBlocker,
        ProtoId<LanguagePrototype> language)
    {
        // cmu edit start: |tone| tags
        var cmuTone = CMUExtractSpeechTone(ref originalMessage);
        // cmu edit end

        // Apply bold/italic formatting BEFORE anything else
        var markedMessage = MarkInlineFormatting(originalMessage);

        LanguagePrototype? languagePrototype = null;
        if (!_prototypeManager.TryIndex(language, out languagePrototype))
        {
            language = SharedLanguageSystem.CommonLanguage;
            _prototypeManager.TryIndex(language, out languagePrototype);
        }

        var needsLos = languagePrototype?.NeedsLOS ?? false;
        var needsSpeech = languagePrototype?.NeedsSpeech ?? true;

        if (needsSpeech && !_actionBlocker.CanSpeak(source) && !ignoreActionBlocker)
            return;

        // CMU14: vocal accents and stutters do not affect gestures.
        var message = needsSpeech ? TransformSpeech(source, markedMessage) : markedMessage;
        if (message.Length == 0)
            return;

        var speakerProcessedMessage = _language.ObfuscateMessageForSpeaker(source, message, language);
        var speech = GetSpeechVerb(source, speakerProcessedMessage);

        string name;
        if (nameOverride != null)
        {
            name = nameOverride;
        }
        else
        {
            var nameEv = new TransformSpeakerNameEvent(source, Name(source));
            RaiseLocalEvent(source, nameEv);
            name = nameEv.VoiceName;
            if (nameEv.SpeechVerb != null && _prototypeManager.TryIndex(nameEv.SpeechVerb, out var proto))
                speech = proto;
        }

        var transformedName = name;
        name = FormattedMessage.EscapeText(name);

        var languageTypeface = languagePrototype?.TypefaceId;
        var languageSize = languagePrototype?.TextSize;
        var hideLanguageName = languagePrototype?.HideLanguageName ?? false;
        var languageIcon = languagePrototype?.DisplayedLanguageIcon;

        var typefaceToUse = languageTypeface ?? speech.FontId;
        var sizeToUse = languageSize ?? speech.FontSize;

        var languageIndicator = string.Empty;
        if (!hideLanguageName && languagePrototype != null && string.IsNullOrEmpty(languageIcon))
            languageIndicator = $" ({languagePrototype.LocalizedName})";

        var wrappedMessageTemplate = Loc.GetString(
            speech.Bold ? "chat-manager-entity-say-bold-wrap-message" : "chat-manager-entity-say-wrap-message",
            ("entityName", "{1}" + languageIndicator),
            // cmu edit start: |tone| tags
            ("verb", CMUApplySpeechTone(Loc.GetString(speech.SpeechVerbStrings[_random.Next(speech.SpeechVerbStrings.Count)]), cmuTone)),
            // cmu edit end
            ("fontType", typefaceToUse),
            ("fontSize", sizeToUse),
            ("message", "{0}"));

        // CMU14: capture actual delivery after hearing, language and visibility checks.
        var heard = new List<string>();
        // SendInVoiceRangeWithLanguage(
        SendInVoiceRangeWithLanguage(heard,
            ChatChannel.Local,
            speakerProcessedMessage,
            wrappedMessageTemplate,
            source,
            range,
            language,
            languageIcon,
            speakerName: name,
            visibleLanguage: !(languagePrototype?.NeedsSpeech ?? true),
            transformedName: transformedName,
            needsLos: needsLos);
        var ev = new EntitySpokeEvent(source, speakerProcessedMessage, null, null, language, range);
        RaiseLocalEvent(source, ev, true);

        if (!HasComp<ActorComponent>(source) || hideLog)
            return;

        var logMessage = originalMessage == speakerProcessedMessage
            ? originalMessage
            : $"original: {originalMessage}, transformed: {speakerProcessedMessage}";
        var logName = name != Name(source) ? $" as {name}" : string.Empty;
        // CMU14: _adminLogger.Add(LogType.Chat, LogImpact.Low, $"Say from {ToPrettyString(source):user}{logName} in {language}: {logMessage}.");
        CMUCheckSpeech(source, originalMessage);
        // CMU14: _adminLogger.Add(LogType.Chat, LogImpact.Low, $"Say from {ToPrettyString(source):user}{logName} in {language}: {logMessage}. | Heard by: {string.Join(", ", heard):listeners}");
        _adminLogger.Add(LogType.Chat, LogImpact.Low, $"Say from {ToPrettyString(source):user}{logName} in {language}: {new CMULogSpeech(logMessage, speakerProcessedMessage, EntityManager.GetSpeechBubbleStyle(source), languageIcon):spoken}. | Heard by: {string.Join(", ", heard):listeners}");
    }

    // CMU14 method: MobState cancels CanSpeak for crit, which would also kill whispering.
    // CMU14 start - crit, asleep and knocked-out mobs whisper instead of speaking.
    private static readonly EntProtoId KnockoutMute = "StatusEffectRMCUnconsciousMuted";

    private bool IsUnconsciousForWhisper(EntityUid source) =>
        !_mobStateSystem.IsDead(source)
        // CMU14
        && (_mobStateSystem.IsCritical(source) || HasComp<SleepingComponent>(source) || HasComp<RMCUnconsciousComponent>(source))
            && TryComp<SpeechComponent>(source, out var speech) && speech.Enabled
            && (!TryComp<AdminFrozenComponent>(source, out var frozen) || !frozen.Muted);

    private bool CanWhisperInCrit(EntityUid source) =>
        _critWhisperEnabled
        && IsUnconsciousForWhisper(source)
        // CMU14
        && !HasMuteOtherThanKnockout(source);

    // Knockouts mute normal speech; any other mute still blocks whispering.
    private bool HasMuteOtherThanKnockout(EntityUid source)
    {
        if (!_newStatus.TryEffectsWithComp<MutedStatusEffectComponent>(source, out var mutes))
            return false;

        foreach (var mute in mutes)
        {
            if (MetaData(mute).EntityPrototype?.ID != KnockoutMute.Id)
                return true;
        }

        return false;
    }
    // CMU14 end

    private void SendEntityWhisperWithLanguage(
        EntityUid source,
        string originalMessage,
        ChatTransmitRange range,
        RadioChannelPrototype? channel,
        string? nameOverride,
        bool hideLog,
        bool ignoreActionBlocker,
        ProtoId<LanguagePrototype> language,
        bool ignoreXenos = false)
    {
        // cmu edit start: |tone| tags
        var cmuTone = CMUExtractSpeechTone(ref originalMessage);
        // cmu edit end

        // same marker pass as normal speech, applied before whisper processing.
        var markedMessage = MarkInlineFormatting(originalMessage);

        LanguagePrototype? languagePrototype = null;
        if (!_prototypeManager.TryIndex(language, out languagePrototype))
        {
            language = SharedLanguageSystem.CommonLanguage;
            _prototypeManager.TryIndex(language, out languagePrototype);
        }

        var needsLos = languagePrototype?.NeedsLOS ?? false;
        var needsSpeech = languagePrototype?.NeedsSpeech ?? true;

        if (needsSpeech && !_actionBlocker.CanSpeak(source) && !ignoreActionBlocker
            && !CanWhisperInCrit(source)) // CMU14
            return;

        // CMU14: preserve whisper markup filtering for signed messages.
        var message = FormattedMessage.RemoveMarkupPermissive(markedMessage);
        if (needsSpeech)
            message = TransformSpeech(source, message);
        if (message.Length == 0)
            return;

        var speakerMessage = _language.ObfuscateMessageForSpeaker(source, message, language);

        // CMU14: var transformedIdentityName = nameOverride ?? Identity.Name(source, EntityManager).Name;
        var transformedIdentityName = nameOverride ?? _maskedVoice.GetMaskedName(source) ?? Identity.Name(source, EntityManager).Name;
        string name;
        if (nameOverride != null)
        {
            name = nameOverride;
        }
        else
        {
            var nameEv = new TransformSpeakerNameEvent(source, Name(source));
            RaiseLocalEvent(source, nameEv);
            name = nameEv.VoiceName;
        }

        var transformedName = name;
        name = FormattedMessage.EscapeText(name);

        var hideLanguageName = languagePrototype?.HideLanguageName ?? false;
        var languageIcon = hideLanguageName ? null : languagePrototype?.DisplayedLanguageIcon;
        var visibleLanguage = !(languagePrototype?.NeedsSpeech ?? true);

        var heard = new List<string>(); // CMU14
        foreach (var (session, data) in GetRecipients(
                     source,
                     WhisperMuffledRange,
                     ChatRecipientPurpose.Speech,
                     ignoreXenos))
        {
            if (session.AttachedEntity is not { Valid: true } listener)
                continue;

            if (MessageRangeCheck(session, data, range) != MessageRangeCheckResult.Full)
                continue;

            if (needsLos && !data.Observer && listener != source && !data.HasLOS)
                continue;

            var listenerMessage = listener == source
                ? speakerMessage
                // CMU14: : _language.ObfuscateMessageForListener(listener, speakerMessage, language, source);
                : _language.ObfuscateMessageForListener(YautjaSpeechListener(source, listener), speakerMessage, language, source);
            var listenerName = FormattedMessage.EscapeText(GetSpeakerNameForListener(source, listener, transformedName));
            var listenerIdentityName = FormattedMessage.EscapeText(GetSpeakerNameForListener(source, listener, transformedIdentityName));

            string actualWrappedMessage;

            // CMU14: collect only actual recipients, including partially audible speech.
            if (CMUMutedTv(source, session))
                continue;
            if (listener != source)
                heard.Add(session.Name + (data.Observer ? " (observer)" : "") +
                    (data.Range > WhisperClearRange ? " (muffled)" : listenerMessage != speakerMessage ? " (altered)" : ""));

            if (data.Range <= WhisperClearRange)
            {
                // CMU14: var hidePopup = visibleLanguage && !_language.CanUnderstand(listener, language);
                var hidePopup = visibleLanguage && !_language.CanUnderstand(YautjaSpeechListener(source, listener), language);
                var useEmoteSpeechBubble = hidePopup;
                actualWrappedMessage = hidePopup
                    ? Loc.GetString(
                        "chat-manager-entity-me-wrap-message",
                        ("entityName", listenerName),
                        ("entity", source),
                        ("message", StripBoldSentinels(FormattedMessage.RemoveMarkupOrThrow(listenerMessage))))
                    : Loc.GetString(
                        CMUWhisperWrapKey(cmuTone), // cmu edit: |tone| tags
                        ("entityName", listenerName),
                        ("tone", cmuTone ?? string.Empty), // cmu edit: |tone| tags
                        ("message", ResolveBoldSentinels(FormattedMessage.EscapeText(listenerMessage))));
                _chatManager.ChatMessageToOne(
                    ChatChannel.Whisper,
                    listenerMessage,
                    actualWrappedMessage,
                    source,
                    false,
                    session.Channel,
                    hidePopup: hidePopup,
                    useEmoteSpeechBubble: useEmoteSpeechBubble,
                    languageIcon: languageIcon);
            }
            else if (_examineSystem.InRangeUnOccluded(source, listener, WhisperMuffledRange))
            {
                var obfuscatedMessage = ObfuscateMessageReadability(listenerMessage, 0.2f);
                // CMU14: var hidePopup = visibleLanguage && !_language.CanUnderstand(listener, language);
                var hidePopup = visibleLanguage && !_language.CanUnderstand(YautjaSpeechListener(source, listener), language);
                var useEmoteSpeechBubble = hidePopup;
                actualWrappedMessage = hidePopup
                    ? Loc.GetString(
                        "chat-manager-entity-me-wrap-message",
                        ("entityName", listenerIdentityName),
                        ("entity", source),
                        ("message", StripBoldSentinels(FormattedMessage.RemoveMarkupOrThrow(obfuscatedMessage))))
                    : Loc.GetString(
                        CMUWhisperWrapKey(cmuTone), // cmu edit: |tone| tags
                        ("entityName", listenerIdentityName),
                        ("tone", cmuTone ?? string.Empty), // cmu edit: |tone| tags
                        ("message", ResolveBoldSentinels(FormattedMessage.EscapeText(obfuscatedMessage))));
                _chatManager.ChatMessageToOne(
                    ChatChannel.Whisper,
                    obfuscatedMessage,
                    actualWrappedMessage,
                    source,
                    false,
                    session.Channel,
                    hidePopup: hidePopup,
                    useEmoteSpeechBubble: useEmoteSpeechBubble,
                    languageIcon: languageIcon);
            }
            else
            {
                var obfuscatedMessage = ObfuscateMessageReadability(listenerMessage, 0.2f);
                actualWrappedMessage = Loc.GetString(
                    "chat-manager-entity-whisper-unknown-wrap-message",
                    ("message", ResolveBoldSentinels(FormattedMessage.EscapeText(obfuscatedMessage))));
                _chatManager.ChatMessageToOne(
                    ChatChannel.Whisper,
                    obfuscatedMessage,
                    actualWrappedMessage,
                    source,
                    false,
                    session.Channel,
                    languageIcon: languageIcon);
            }
        }

        var replayWrappedMessage = Loc.GetString(
            CMUWhisperWrapKey(cmuTone), // cmu edit: |tone| tags
            ("entityName", name),
            ("tone", cmuTone ?? string.Empty), // cmu edit: |tone| tags
            ("message", ResolveBoldSentinels(FormattedMessage.EscapeText(speakerMessage))));
        _replay.RecordServerMessage(
            new ChatMessage(
                ChatChannel.Whisper,
                speakerMessage,
                replayWrappedMessage,
                GetNetEntity(source),
                null,
                MessageRangeHideChatForReplay(range),
                // CMU14: speechStyleClass: CompOrNull<RMCSpeechBubbleSpecificStyleComponent>(source)?.SpeechStyleClass,
                speechStyleClass: EntityManager.GetSpeechBubbleStyle(source),
                repeatCheckSender: !HasComp<ChatRepeatIgnoreSenderComponent>(source),
                languageIcon: languageIcon));

        var muffledMessage = ObfuscateMessageReadability(speakerMessage, 0.2f);
        var ev = new EntitySpokeEvent(source, speakerMessage, channel, muffledMessage, language, range);
        RaiseLocalEvent(source, ev, true);

        if (hideLog)
            return;

        var logMessage = originalMessage == speakerMessage
            ? originalMessage
            : $"original: {originalMessage}, transformed: {speakerMessage}";
        var logName = name != Name(source) ? $" as {name}" : string.Empty;
        // CMU14: _adminLogger.Add(LogType.Chat, LogImpact.Low, $"Whisper from {ToPrettyString(source):user}{logName} in {language}: {logMessage}.");
        CMUCheckSpeech(source, originalMessage);
        // CMU14: _adminLogger.Add(LogType.Chat, LogImpact.Low, $"Whisper from {ToPrettyString(source):user}{logName} in {language}: {logMessage}. | Heard by: {string.Join(", ", heard):listeners}");
        _adminLogger.Add(LogType.Chat, LogImpact.Low, $"Whisper from {ToPrettyString(source):user}{logName} in {language}: {new CMULogSpeech(logMessage, speakerMessage, EntityManager.GetSpeechBubbleStyle(source), languageIcon):spoken}. | Heard by: {string.Join(", ", heard):listeners}");
    }

    public void SendRadioSpeakerWhisperWithLanguage(
        EntityUid source,
        string message,
        ProtoId<LanguagePrototype> language,
        string? nameOverride = null,
        bool ignoreXenos = false,
        EntityUid? originalSpeaker = null)
    {
        // NOTE: no MarkInlineFormatting call here. This method relays a message
        // that has already been through SendEntityWhisperWithLanguage (or another
        // upstream speak path) — the sentinel characters are already embedded in
        // "message" if the speaker used any markers. This is purely the final
        // resolve-and-broadcast step for radio.
        LanguagePrototype? languagePrototype = null;
        if (!_prototypeManager.TryIndex(language, out languagePrototype))
        {
            language = SharedLanguageSystem.CommonLanguage;
            _prototypeManager.TryIndex(language, out languagePrototype);
        }

        var needsLos = languagePrototype?.NeedsLOS ?? false;
        var hideLanguageName = languagePrototype?.HideLanguageName ?? false;
        var languageIcon = hideLanguageName ? null : languagePrototype?.DisplayedLanguageIcon;
        var visibleLanguage = !(languagePrototype?.NeedsSpeech ?? true);
        var transformedName = nameOverride ?? Identity.Name(source, EntityManager).Name;

        foreach (var (session, data) in GetRecipients(
                     source,
                     WhisperMuffledRange,
                     ChatRecipientPurpose.Speech,
                     ignoreXenos))
        {
            if (session.AttachedEntity is not { Valid: true } listener)
                continue;

            if (MessageRangeCheck(session, data, ChatTransmitRange.GhostRangeLimit) != MessageRangeCheckResult.Full)
                continue;

            if (needsLos && !data.Observer && listener != source && !data.HasLOS)
                continue;

            var listenerMessage = listener == source
                ? message
                : _language.ObfuscateMessageForListener(listener, message, language, source);
            var listenerName = FormattedMessage.EscapeText(GetRadioSpeakerNameForListener(source, listener, transformedName, originalSpeaker));

            string actualWrappedMessage;

            if (data.Range <= WhisperClearRange)
            {
                var hidePopup = visibleLanguage && !_language.CanUnderstand(listener, language);
                var useEmoteSpeechBubble = hidePopup;
                actualWrappedMessage = hidePopup
                    ? Loc.GetString(
                        "chat-manager-entity-me-wrap-message",
                        ("entityName", listenerName),
                        ("entity", source),
                        ("message", StripBoldSentinels(FormattedMessage.RemoveMarkupOrThrow(listenerMessage))))
                    : Loc.GetString(
                        "chat-manager-entity-whisper-wrap-message",
                        ("entityName", listenerName),
                        ("message", ResolveBoldSentinels(FormattedMessage.EscapeText(listenerMessage))));
                _chatManager.ChatMessageToOne(
                    ChatChannel.Whisper,
                    listenerMessage,
                    actualWrappedMessage,
                    source,
                    false,
                    session.Channel,
                    hidePopup: hidePopup,
                    useEmoteSpeechBubble: useEmoteSpeechBubble,
                    languageIcon: languageIcon);
            }
            else if (data.HasLOS)
            {
                var obfuscatedMessage = ObfuscateMessageReadability(listenerMessage, 0.2f);
                var hidePopup = visibleLanguage && !_language.CanUnderstand(listener, language);
                var useEmoteSpeechBubble = hidePopup;
                actualWrappedMessage = hidePopup
                    ? Loc.GetString(
                        "chat-manager-entity-me-wrap-message",
                        ("entityName", listenerName),
                        ("entity", source),
                        ("message", StripBoldSentinels(FormattedMessage.RemoveMarkupOrThrow(obfuscatedMessage))))
                    : Loc.GetString(
                        "chat-manager-entity-whisper-wrap-message",
                        ("entityName", listenerName),
                        ("message", ResolveBoldSentinels(FormattedMessage.EscapeText(obfuscatedMessage))));
                _chatManager.ChatMessageToOne(
                    ChatChannel.Whisper,
                    obfuscatedMessage,
                    actualWrappedMessage,
                    source,
                    false,
                    session.Channel,
                    hidePopup: hidePopup,
                    useEmoteSpeechBubble: useEmoteSpeechBubble,
                    languageIcon: languageIcon);
            }
            else
            {
                var obfuscatedMessage = ObfuscateMessageReadability(listenerMessage, 0.2f);
                actualWrappedMessage = Loc.GetString(
                    "chat-manager-entity-whisper-unknown-wrap-message",
                    ("message", ResolveBoldSentinels(FormattedMessage.EscapeText(obfuscatedMessage))));
                _chatManager.ChatMessageToOne(
                    ChatChannel.Whisper,
                    obfuscatedMessage,
                    actualWrappedMessage,
                    source,
                    false,
                    session.Channel,
                    languageIcon: languageIcon);
            }
        }

        var replayWrappedMessage = Loc.GetString(
            "chat-manager-entity-whisper-wrap-message",
            ("entityName", FormattedMessage.EscapeText(transformedName)),
            ("message", ResolveBoldSentinels(FormattedMessage.EscapeText(message))));
        _replay.RecordServerMessage(
            new ChatMessage(
                ChatChannel.Whisper,
                message,
                replayWrappedMessage,
                GetNetEntity(source),
                null,
                MessageRangeHideChatForReplay(ChatTransmitRange.GhostRangeLimit),
                // CMU14: speechStyleClass: CompOrNull<RMCSpeechBubbleSpecificStyleComponent>(source)?.SpeechStyleClass,
                speechStyleClass: EntityManager.GetSpeechBubbleStyle(source),
                repeatCheckSender: !HasComp<ChatRepeatIgnoreSenderComponent>(source),
                languageIcon: languageIcon));

        var muffledMessage = ObfuscateMessageReadability(message, 0.2f);
        var ev = new EntitySpokeEvent(source, message, null, muffledMessage, language,
            ChatTransmitRange.GhostRangeLimit, originalSpeaker, ignoreXenos);
        RaiseLocalEvent(source, ev, true);
    }

    private string GetRadioSpeakerNameForListener(EntityUid source, EntityUid listener, string transformedName, EntityUid? originalSpeaker)
    {
        if (originalSpeaker is not { } speaker)
            return GetSpeakerNameForListener(source, listener, transformedName);

        var originalSpeakerName = GetSpeakerNameForListener(speaker, listener, transformedName);
        return Loc.GetString("speech-name-relay",
            ("speaker", Identity.Name(source, EntityManager, listener)),
            ("originalName", originalSpeakerName));
    }

    private void SendInVoiceRangeWithLanguage(
        List<string> heard, // CMU14
        ChatChannel channel,
        string speakerMessage,
        string wrappedMessageTemplate,
        EntityUid source,
        ChatTransmitRange range,
        ProtoId<LanguagePrototype> language,
        string? languageIcon = null,
        string? speakerName = null,
        bool visibleLanguage = false,
        NetUserId? author = null,
        string? transformedName = null,
        bool needsLos = false)
    {
        foreach (var (session, data) in GetRecipients(source, VoiceRange, ChatRecipientPurpose.Speech))
        {
            if (CMUMutedTv(source, session)) // CMU14
                continue;

            if ((channel == ChatChannel.Local || channel == ChatChannel.Emotes) &&
                !CanHearYautjaLocalSpeech(source, session, data))
            {
                continue;
            }

            var entRange = MessageRangeCheck(session, data, range);
            if (entRange == MessageRangeCheckResult.Disallowed)
                continue;

            var entHideChat = entRange == MessageRangeCheckResult.HideChat;

            if (session.AttachedEntity is not { Valid: true } listener)
                continue;

            if (needsLos && !data.Observer && listener != source && !data.HasLOS)
                continue;

            // CMU14: var canUnderstand = _language.CanUnderstand(listener, language);
            var canUnderstand = _language.CanUnderstand(YautjaSpeechListener(source, listener), language);
            var listenerMessage = listener == source
                ? speakerMessage
                // CMU14: : _language.ObfuscateMessageForListener(listener, speakerMessage, language, source);
                : _language.ObfuscateMessageForListener(YautjaSpeechListener(source, listener), speakerMessage, language, source);
            // CMU14: hearing loss only affects audible languages.
            if (!visibleLanguage && listener != source)
                listenerMessage = CMUApplyHearingLoss(listener, data.Range, listenerMessage);
            // cmu edit end
            var useEmoteSpeechBubble = visibleLanguage && !canUnderstand;
            var listenerName = FormattedMessage.EscapeText(GetSpeakerNameForListener(
                source,
                listener,
                transformedName ?? speakerName ?? Name(source)));

            var finalWrappedMessage = useEmoteSpeechBubble
                ? Loc.GetString(
                    "chat-manager-entity-me-wrap-message",
                    ("entityName", listenerName),
                    ("entity", source),
                    ("message", StripBoldSentinels(FormattedMessage.RemoveMarkupOrThrow(listenerMessage))))
                : string.Format(
                    wrappedMessageTemplate,
                    ResolveBoldSentinels(FormattedMessage.EscapeText(listenerMessage)),
                    listenerName);

            var ev = new ChatMessageOverrideInVoiceRangeEvent(
                session,
                channel,
                source,
                listenerMessage,
                finalWrappedMessage,
                entHideChat);

            if (session.AttachedEntity != null)
                RaiseLocalEvent(session.AttachedEntity.Value, ref ev);
            else
                RaiseLocalEvent(source, ref ev);

            // CMU14: exclude remote observer-only bubble suppression and identify altered speech.
            if (!ev.EntHideChat && listener != source)
                heard.Add(session.Name + (data.Observer ? " (observer)" : "") +
                    (!canUnderstand ? " (untranslated)" : ev.Message != speakerMessage ? " (altered)" : ""));

            _chatManager.ChatMessageToOne(
                channel,
                ev.Message,
                ev.WrappedMessage,
                source,
                ev.EntHideChat,
                session.Channel,
                author: author,
                hidePopup: visibleLanguage && !canUnderstand,
                useEmoteSpeechBubble: useEmoteSpeechBubble,
                languageIcon: languageIcon);
        }

        var replayWrappedMessage = string.Format(
            wrappedMessageTemplate,
            ResolveBoldSentinels(FormattedMessage.EscapeText(speakerMessage)),
            speakerName ?? FormattedMessage.EscapeText(Name(source)));
        _replay.RecordServerMessage(
            new ChatMessage(
                channel,
                speakerMessage,
                replayWrappedMessage,
                GetNetEntity(source),
                null,
                MessageRangeHideChatForReplay(range),
                // CMU14: speechStyleClass: CompOrNull<RMCSpeechBubbleSpecificStyleComponent>(source)?.SpeechStyleClass,
                speechStyleClass: EntityManager.GetSpeechBubbleStyle(source),
                repeatCheckSender: !HasComp<ChatRepeatIgnoreSenderComponent>(source),
                languageIcon: languageIcon));
    }
}
