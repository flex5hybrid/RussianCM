using System.Linq;
using Content.Server.CMU14.Radio;
using Content.Shared._RMC14.Radio;
using Content.Shared.Administration.Logs;
using Content.Shared.Chat;
using Content.Shared.CMU14.Radio;
using Content.Shared.Ghost.Components;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Robust.Shared.Utility;

namespace Content.Server.Administration.Logs;

public sealed partial class CMUIncidentSceneSystem
{
    internal sealed record Delivery(int Listener, DateTime At, CMUHeardLine Line);
    private readonly List<Delivery> _heard = new();
    private long _deliveryId;

    // Called at the final send, after recipient selection, scrambling and language handling.
    // Never reconstruct a listener's messages from the sender's admin log.
    internal void RecordHeard(EntityUid listener, ChatMessage message)
    {
        if (_historyRound == 0 || _historyRound != _ticker.RoundId || HasComp<GhostComponent>(listener) ||
            !TryFormatDelivery(message, ++_deliveryId, out var line))
            return;
        _heard.Add(new(GetNetEntity(listener).Id, DateTime.UtcNow, line));
    }

    internal static bool TryFormatDelivery(ChatMessage message, long id, out CMUHeardLine line)
    {
        var kind = message.Channel switch
        {
            ChatChannel.Radio when CMURadioEmote.TryGetBody(message.Message, out _) => CMUChatKind.RadioEmote,
            ChatChannel.Radio => CMUChatKind.Radio,
            ChatChannel.Whisper => CMUChatKind.Whisper,
            ChatChannel.Local => CMUChatKind.Say,
            ChatChannel.Emotes => CMUChatKind.Emote,
            _ => CMUChatKind.None,
        };
        line = default!;
        if (kind == CMUChatKind.None || message.HideChat && message.HidePopup)
            return false;

        var text = FormattedMessage.RemoveMarkupPermissive(message.WrappedMessage);
        if (string.IsNullOrWhiteSpace(text))
            return false;
        if (text.Length > 480)
            text = text[..(char.IsHighSurrogate(text[479]) ? 479 : 480)] + "…";
        line = new(id, 0, kind, text, message.Channel == ChatChannel.Radio ? message.Display?.ChannelLabel : null,
            message.Display?.AccentColor?.ToHex());
        return true;
    }

    internal CMURadioState? CaptureRadio(EntityUid uid)
    {
        if (TryComp<WearingHeadsetComponent>(uid, out var worn))
            return DescribeRadio(worn.Headset);
        if (_inventory.TryGetSlotEntity(uid, "ears", out var ears) && ears is { } headset &&
            HasComp<HeadsetComponent>(headset))
            return DescribeRadio(headset);
        return HasComp<ActiveRadioComponent>(uid) ? DescribeRadio(uid) : null;
    }

    internal CMURadioState? CapturePack(EntityUid uid)
    {
        if (_inventory.TryGetSlotEntity(uid, "back", out var back) && back is { } pack &&
            HasComp<ANPRCRadioComponent>(pack))
            return DescribeRadio(pack);
        return null;
    }

    internal CMURadioState DescribeRadio(EntityUid device)
    {
        var name = Name(device);
        if (TryComp<HeadsetComponent>(device, out var headset) && !headset.Enabled ||
            TryComp<ANPRCRadioComponent>(device, out var pack) && !pack.Enabled)
            return new(name, true);
        if (TryComp<TunableHeadsetComponent>(device, out var tuned) && tuned.TunedFrequency != RadioFrequency.Off)
            name += $" · {TunableFrequencySystem.FormatFreq(tuned.TunedFrequency)}";
        TryComp<ActiveRadioComponent>(device, out var active);
        TryComp<RMCRadioFilterComponent>(device, out var filter);
        if (pack == null && (active == null || filter == null || filter.DisabledChannels.Count == 0))
            return new(name, false);

        var muted = new List<string>();
        var enabled = new List<string>();
        // A pack can monitor a subset of its presets even when it has no channel filter.
        var available = pack == null ? active!.Channels : pack.Presets.Values.ToHashSet();
        foreach (var id in available)
        {
            if (string.IsNullOrEmpty(id.Id) || id.Id == "TunableFrequencyChannel")
                continue;
            var label = _prototypes.TryIndex(id, out var channel) ? channel.LocalizedName : id.Id;
            var receives = active != null && (active.ReceiveAllChannels || active.Channels.Contains(id)) &&
                filter?.DisabledChannels.Contains(id) != true;
            (receives ? enabled : muted).Add(label);
        }
        if (muted.Count == 0)
            return new(name, false);
        enabled.Sort(StringComparer.Ordinal);
        muted.Sort(StringComparer.Ordinal);
        return new(name, false, string.Join(", ", enabled), string.Join(", ", muted));
    }

    internal static CMUListening? BuildListening(MotionFrame[] frames, DateTime anchor, CMUReplayWindow window, int follow)
    {
        if (follow <= 0)
            return null;
        var lines = new List<CMUHeardLine>();
        var radios = new List<CMURadioChange>();
        var start = window.Center + window.Start;
        var end = window.Center + window.End;
        foreach (var frame in frames)
        {
            var at = (long) Math.Round((frame.At - anchor).TotalMilliseconds);
            if (at >= start && at <= end)
            {
                foreach (var person in frame.People)
                {
                    if (person.Key != follow || person.Vehicle)
                        continue;
                    if (radios.Count == 0 || radios[^1].Radio != person.Radio || radios[^1].Pack != person.Pack)
                        radios.Add(new(at, person.Radio, person.Pack));
                    break;
                }
            }
            if (frame.Heard == null)
                continue;
            foreach (var delivery in frame.Heard)
            {
                if (delivery.Listener != follow)
                    continue;
                var time = (long) Math.Round((delivery.At - anchor).TotalMilliseconds);
                if (time >= start && time <= end)
                    lines.Add(delivery.Line with { At = time });
            }
        }
        return new(follow, lines.ToArray(), radios.ToArray());
    }
}
