using System.Linq;
using System.Buffers.Binary;
using System.Text.Json;
using Content.Shared._RuCM.VoiceChat;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._RuCM.VoiceChat;

public sealed partial class VoiceChatSystem
{
    private BrowserVoiceGateway? _gateway;
    private readonly Dictionary<INetChannel, BrowserPeer> _browserPeers = new();

    private void StartBrowserGateway()
    {
        var origin = _cfg.GetCVar(VoiceChatConfig.BrowserOrigin);
        if (origin == "")
            return;
        var port = _cfg.GetCVar(VoiceChatConfig.BrowserPort);
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != "https"
            || uri.UserInfo != "" || port is < 1024 or > 65535
            || (origin != uri.GetLeftPart(UriPartial.Authority) && origin != uri.GetLeftPart(UriPartial.Authority) + "/voice"))
        {
            Log.Error("Invalid browser voice origin or port");
            return;
        }
        try
        {
            _gateway = new BrowserVoiceGateway(uri.GetLeftPart(UriPartial.Authority), port);
        }
        catch (Exception ex)
        {
            Log.Error($"Browser voice startup failed: {ex.Message}");
        }
    }

    private void PairBrowser(BrowserVoicePair request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        var channel = session.Channel;
        var state = GetConnection(channel);
        if (!request.Disconnect && state.NextBrowser > _timing.RealTime)
            return;
        if (_browserPeers.Remove(channel, out var old))
            old.Dispose();
        BrowserPeer? peer = null;
        if (!request.Disconnect && _gateway != null && _cfg.GetCVar(VoiceChatConfig.Enabled))
        {
            state.NextBrowser = _timing.RealTime + TimeSpan.FromSeconds(2);
            _browserPeers[channel] = peer = _gateway.Issue();
        }
        RaiseNetworkEvent(new BrowserVoiceState(peer?.Ticket ?? "", false, false), session);
    }

    private void UseBrowserTool(BrowserVoiceTool msg, EntitySessionEventArgs args)
    {
        if (msg.Action <= 33 && _browserPeers.TryGetValue(args.SenderSession.Channel, out var peer)
            && peer.Microphone && peer.Control is { Route: 255 } && peer.Lease >= _timing.RealTime)
            peer.Send(JsonSerializer.SerializeToUtf8Bytes(new { Tool = msg.Action }));
    }

    private void ControlBrowser(BrowserVoiceControl msg, EntitySessionEventArgs args)
    {
        if (!_browserPeers.TryGetValue(args.SenderSession.Channel, out var peer) || !peer.Connected
            || msg.Settings is not { Length: 17 } || msg.Muted is not { Length: <= 512 }
            || msg.Adjusted is not { Length: <= 512 } || msg.Gains == null || msg.Gains.Length != msg.Adjusted.Length
            || msg.Gains.Any(g => !float.IsFinite(g) || g < 0 || g > 2)
            || msg.Channel is not { Length: <= 96 } || msg.Speech > 2
            || msg.Route is > 4 and < 253 || msg.Settings.Any(v => !float.IsFinite(v)))
            return;

        var now = _timing.RealTime;
        if (peer.Control?.Route == msg.Route && peer.Control.Stream == msg.Stream
            && now - peer.LastControl < TimeSpan.FromMilliseconds(80))
            return;
        peer.LastControl = now;
        peer.Control = msg;
        peer.Lease = now + TimeSpan.FromSeconds(1.3);
        var gains = new Dictionary<string, float>();
        for (var i = 0; i < msg.Adjusted.Length; i++)
            gains[string.Join(".", msg.Adjusted[i].ToByteArray())] = msg.Gains[i];
        peer.Send(JsonSerializer.SerializeToUtf8Bytes(new { msg.Route, msg.Stream, msg.Settings, msg.Channel, Gains = gains }));
    }

    public override void Update(float frameTime)
    {
        UpdateTranscription();
        if (_browserPeers.Count == 0)
            return;
        foreach (var (channel, peer) in _browserPeers.ToArray())
        {
            if (!_players.TryGetSessionByChannel(channel, out var session))
            {
                peer.Dispose();
                _browserPeers.Remove(channel);
                continue;
            }
            if (peer.Closed || peer.Expired || !_cfg.GetCVar(VoiceChatConfig.Enabled))
            {
                peer.Dispose();
                _browserPeers.Remove(channel);
                RaiseNetworkEvent(new BrowserVoiceState("", false, false), session);
                continue;
            }
            if (peer.Connected && (!peer.Announced || peer.AnnouncedMic != peer.Microphone || peer.AnnouncedTools != peer.Tools))
            {
                peer.Announced = true;
                peer.AnnouncedMic = peer.Microphone;
                peer.AnnouncedTools = peer.Tools;
                RaiseNetworkEvent(new BrowserVoiceState("", true, peer.AnnouncedMic) { Tools = peer.Tools }, session);
            }

            for (var i = 0; i < VoiceFormat.InputBufferFrames && peer.Read(out var frame); i++)
            {
                if (session.Status != SessionStatus.InGame || !peer.Microphone || peer.Lease < _timing.RealTime
                    || peer.Control is not { Route: <= 4 } control
                    || BinaryPrimitives.ReadUInt16LittleEndian(frame) != control.Stream)
                    continue;
                ProcessVoice(session, new MsgVoiceUpload
                {
                    Stream = control.Stream,
                    Sequence = peer.Sequence++,
                    Route = (VoiceRoute) control.Route,
                    Speech = (SpeechLevel) control.Speech,
                    RadioChannel = control.Channel,
                    Audio = frame[2..],
                });
            }
        }
    }

    private void DeliverVoice(MsgVoicePlayback packet, ICommonSession target, byte pan = 128)
    {
        if (!_browserPeers.TryGetValue(target.Channel, out var peer) || !peer.Connected)
        {
            _net.ServerSendMessage(packet, target.Channel);
            return;
        }

        var now = _timing.RealTime;
        if (peer.Control == null || peer.Lease < now)
            return;
        // Only the game resolves visible speaker names. Radio has no HUD or stable identifier.
        if (packet.Route != VoiceRoute.Radio && (!peer.Hud.TryGetValue(packet.Speaker, out var next) || now >= next))
        {
            if (peer.Hud.Count >= 512)
                peer.Hud.Clear();
            peer.Hud[packet.Speaker] = now + TimeSpan.FromMilliseconds(100);
            _net.ServerSendMessage(packet, target.Channel);
        }
        if (Array.IndexOf(peer.Control.Muted, packet.Speaker) >= 0)
            return;

        var bytes = new byte[25 + packet.Audio.Length];
        bytes[0] = 0xaa;
        bytes[1] = (byte) packet.Route;
        bytes[2] = packet.Gain;
        bytes[3] = (byte) packet.Speech;
        bytes[4] = packet.Priority;
        bytes[5] = packet.Muffled ? (byte) 1 : (byte) 0;
        packet.Speaker.TryWriteBytes(bytes.AsSpan(6));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(22), packet.Stream);
        bytes[24] = pan;
        packet.Audio.CopyTo(bytes, 25);
        peer.Send(bytes);
    }
}
