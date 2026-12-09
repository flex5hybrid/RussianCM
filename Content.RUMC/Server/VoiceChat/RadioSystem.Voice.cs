using Content.Shared.Chat;
using Content.Shared.CMU14.Radio;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server.Radio.EntitySystems;

// CMU14: portable voice radios use the same infrastructure and interference rules as radio text.
public sealed partial class RadioSystem
{
    [Dependency] private CMUVoiceRadioSystem _voiceRadios = default!;
    [Dependency] private ISharedPlayerManager _voicePlayers = default!;

    public bool TryGetVoiceRadio(EntityUid speaker, string requestedChannel, out EntityUid device, out RadioChannelPrototype channel)
    {
        device = default;
        channel = null!;
        if (!_voiceRadios.TryGetRadio(speaker, out var radio) || !_voiceRadios.IsPowered(radio)
            || !_voiceRadios.TryGetChannel(radio, out var selected)
            || requestedChannel != "" && requestedChannel != selected.ID
            || !_voiceRadios.CanTransmit(radio, selected.ID))
        {
            return false;
        }

        device = radio.Owner;
        channel = selected;
        return true;
    }

    public bool GetVoiceListeners(
        EntityUid speaker,
        EntityUid device,
        RadioChannelPrototype channel,
        HashSet<EntityUid> listeners,
        bool continuation)
    {
        // Existing send hooks enforce jammers, EMP, radio access and telecom restrictions.
        var attempt = new RadioSendAttemptEvent(channel, device, speaker, "", new MsgChatMessage())
        {
            IsVoice = true,
            VoiceContinuation = continuation,
        };
        RaiseLocalEvent(ref attempt);
        RaiseLocalEvent(device, ref attempt);
        if (attempt.Cancelled)
            return false;

        var sourceMap = Transform(device).MapID;
        if (!channel.LongRange && !_exemptQuery.HasComp(device) && !HasActiveServer(sourceMap, channel.ID))
            return false;

        foreach (var session in _voicePlayers.Sessions)
        {
            if (session.AttachedEntity is not { } listener || listener == speaker
                || !TryGetVoiceReceiver(listener, channel.ID, out var receiver))
            {
                continue;
            }

            var receiverMap = Transform(receiver).MapID;
            var global = TryComp(receiver, out ActiveRadioComponent? active) && active.GlobalReceive;
            if (AcceptRadioReception(receiver, receiverMap, device, sourceMap, channel, global))
                listeners.Add(listener);
        }

        return true;
    }

    public bool TryGetVoiceReceiver(EntityUid listener, string channel, out EntityUid receiver)
    {
        if (_voiceRadios.TryGetRadio(listener, out var radio))
        {
            receiver = radio.Owner;
            return _voiceRadios.IsPowered(radio) && _voiceRadios.TryGetChannel(radio, out var tuned) && tuned.ID == channel;
        }

        receiver = listener;
        return HasComp<IntrinsicRadioReceiverComponent>(listener)
            && TryComp(listener, out ActiveRadioComponent? intrinsic)
            && (intrinsic.ReceiveAllChannels || intrinsic.Channels.Contains(channel));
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

        return AcceptRadioReception(receiver, receiverMap, source, sourceMap, channel, radio.GlobalReceive);
    }

    private bool AcceptRadioReception(EntityUid receiver, MapId receiverMap, EntityUid source, MapId sourceMap,
        RadioChannelPrototype channel, bool globalReceive)
    {
        if (!channel.LongRange && receiverMap != sourceMap && !globalReceive)
            return false;

        var attempt = new RadioReceiveAttemptEvent(channel, source, receiver);
        RaiseLocalEvent(ref attempt);
        RaiseLocalEvent(receiver, ref attempt);
        return !attempt.Cancelled;
    }
}
