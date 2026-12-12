using Content.Shared._RuCM.VoiceChat;
using Content.Shared.Chat;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.Radio.EntitySystems;

// CMU14: live audio shares the physical radio path with text.
public sealed partial class RadioSystem
{
    [Dependency] private PortableRadioSystem _portableRadios = default!;

    public bool TryGetVoiceRadio(
        EntityUid speaker,
        out EntityUid headset,
        out RadioChannelPrototype? channel)
    {
        headset = default;
        channel = null;
        if (!_portableRadios.TryGetActiveRadio(speaker, out var radio)
            || !TryComp(radio, out EncryptionKeyHolderComponent? keys))
        {
            return false;
        }

        var id = _portableRadios.GetChannel(radio, keys);

        if (!keys.Channels.Contains(id)
            || keys.ReadOnlyChannels.Contains(id)
            || !_prototype.TryIndex<RadioChannelPrototype>(id, out var prototype))
        {
            return false;
        }

        headset = radio;
        channel = prototype;
        return true;
    }

    public bool GetVoiceListeners(
        EntityUid speaker,
        EntityUid headset,
        RadioChannelPrototype channel,
        HashSet<EntityUid> listeners,
        bool continuation)
    {
        // The existing send hooks enforce jammers, EMP, radio access and telecom restrictions.
        var attempt = new RadioSendAttemptEvent(channel, headset, speaker, "", new MsgChatMessage())
        {
            IsVoice = true,
            VoiceContinuation = continuation,
        };
        RaiseLocalEvent(ref attempt);
        RaiseLocalEvent(headset, ref attempt);
        if (attempt.Cancelled)
            return false;

        var sourceMap = Transform(headset).MapID;
        var hasServer = channel.LongRange || _exemptQuery.HasComp(headset) || HasActiveServer(sourceMap, channel.ID);
        if (!hasServer)
            return false;

        var query = EntityQueryEnumerator<ActiveRadioComponent, TransformComponent>();
        while (query.MoveNext(out var receiver, out var radio, out var transform))
        {
            if (ResolveRadioListener(receiver) is not { } listener || listener == speaker)
                continue;
            if (TryComp(receiver, out HeadsetComponent? targetHeadset) && !targetHeadset.Enabled)
                continue;
            if (CanReceiveTransmission(receiver, radio, transform.MapID, headset, sourceMap, channel))
                listeners.Add(listener);
        }

        return true;
    }

    private bool CanReceiveTransmission(
        EntityUid receiver,
        ActiveRadioComponent radio,
        MapId receiverMap,
        EntityUid source,
        MapId sourceMap,
        RadioChannelPrototype channel)
    {
        if (!radio.ReceiveAllChannels
            && (!radio.Channels.Contains(channel.ID)
                || TryComp(receiver, out IntercomComponent? intercom) && !intercom.SupportedChannels.Contains(channel.ID)))
        {
            return false;
        }

        if (HasComp<PortableRadioComponent>(receiver)
            && (!TryComp(receiver, out EncryptionKeyHolderComponent? keys)
                || _portableRadios.GetChannel(receiver, keys) != channel.ID))
        {
            return false;
        }

        if (!channel.LongRange && receiverMap != sourceMap && !radio.GlobalReceive)
            return false;

        var attempt = new RadioReceiveAttemptEvent(channel, source, receiver);
        RaiseLocalEvent(ref attempt);
        RaiseLocalEvent(receiver, ref attempt);
        return !attempt.Cancelled;
    }
}
