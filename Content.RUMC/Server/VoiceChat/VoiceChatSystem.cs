using System.Numerics;
using Concentus;
using Concentus.Structs;
using Content.Server.CMU14.Cmtv;
using Content.Server._RMC14.Language.Systems;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.GameTicking;
using Content.Server.Radio.EntitySystems;
using Content.Shared._RMC14.Deafness;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RuCM.VoiceChat;
using Content.Shared.ActionBlocker;
using Content.Shared.Chat;
using Content.Shared.CMU14.Hearing;
using Content.Shared.CMU14.Marines.Orders;
using Content.Shared.Examine;
using Content.Shared.GameTicking;
using Content.Shared.Ghost.Components;
using Content.Shared.Speech;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._RuCM.VoiceChat;

public sealed partial class VoiceChatSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private Content.Server._RMC14.Admin.RMCChatBansManager _chatBans = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private CmtvSystem _camera = default!;
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private Content.Shared._RMC14.Vehicle.VehicleSystem _vehicles = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private LanguageSystem _language = default!;
    [Dependency] private RadioSystem _radio = default!;
    [Dependency] private PortableRadioSystem _portableRadios = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;

    [Dependency] private Content.Shared._RMC14.Marines.Skills.SkillsSystem _skills = default!;
    [Dependency] private Content.Shared.Inventory.InventorySystem _inventory = default!;

    private readonly Dictionary<INetChannel, Connection> _connections = new();
    private readonly Dictionary<ICommonSession, ChatSystem.ICChatRecipientData> _relays = new();
    private readonly HashSet<EntityUid> _radioListeners = new();

    private sealed class Connection : IDisposable
    {
        public TimeSpan LastPacket;
        public double Budget = 8;
        public bool Verified;
        public bool WaitingForBody;
        public TimeSpan NextNotice;
        public TimeSpan NextBrowser;
        public IOpusDecoder? CheckDecoder;
        public TimeSpan LastCheckFrame;
        public VoiceMicrophoneCheck MicrophoneCheck;
        public bool CheckCompleted;
        public ushort CheckStream;
        public ushort CheckSequence;
        public TimeSpan RefreshAt;
        public ushort VoiceStream;
        public EntityUid Body;
        public VoiceRoute Route;
        public SpeechLevel Speech;
        public bool Gagged;
        public EntityUid? Radio;
        public Guid Transmission;
        public string Channel = "";
        public string LogChannel = "";
        public VoiceStatus RadioStatus;
        public readonly List<Recipient> Recipients = new();

        public readonly VoiceLanguageMask LanguageMask = new();

        public void Dispose()
        {
            CheckDecoder?.Dispose();
            LanguageMask.Dispose();
        }
    }

    private readonly record struct Recipient(ICommonSession Session, EntityUid Body, MsgVoicePlayback Packet, byte Pan);

    public bool Required => _cfg.GetCVar(VoiceChatConfig.Enabled) && _cfg.GetCVar(VoiceChatConfig.RequireMicrophone);

    public override void Initialize()
    {
        _net.RegisterNetMessage<MsgVoiceUpload>(OnVoice, NetMessageAccept.Server);
        _net.RegisterNetMessage<MsgVoicePlayback>(accept: NetMessageAccept.Client);
        _net.RegisterNetMessage<MsgVoiceStatus>(accept: NetMessageAccept.Client);
        _players.PlayerStatusChanged += OnStatusChanged;
        SubscribeNetworkEvent<BrowserVoiceTool>(UseBrowserTool);
        SubscribeNetworkEvent<BrowserVoicePair>(PairBrowser);
        SubscribeNetworkEvent<BrowserVoiceControl>(ControlBrowser);
        Subs.CVar(_cfg, VoiceChatConfig.Transcribe, enabled =>
        {
            if (!enabled)
            {
                StopTranscription();
                return;
            }
            foreach (var session in _players.Sessions)
            {
                if (session.Status == SessionStatus.InGame)
                    _chatManager.DispatchServerMessage(session, Loc.GetString("rucm-voice-transcription-notice"));
            }
        }, false);
        StartBrowserGateway();
        SubscribeLocalEvent<PlayerAttachedEvent>(OnAttached);
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnRunLevelChanged);
        SubscribeNetworkEvent<SelectPortableRadioChannelEvent>(OnSelectRadioChannel);
    }

    private void OnSelectRadioChannel(SelectPortableRadioChannelEvent request, EntitySessionEventArgs args)
    {
        if (request.Channel is { Length: <= 96 } && args.SenderSession.AttachedEntity is { } wearer
            && _actionBlocker.CanInteract(wearer, null) && _portableRadios.TryGetActiveRadio(wearer, out var radio))
        {
            _portableRadios.SelectChannel(radio, request.Channel);
        }
    }

    public override void Shutdown()
    {
        _players.PlayerStatusChanged -= OnStatusChanged;
        StopTranscription();
        _gateway?.Dispose();
        foreach (var peer in _browserPeers.Values)
            peer.Dispose();
        _browserPeers.Clear();
        foreach (var connection in _connections.Values)
            connection.Dispose();
        _connections.Clear();
        base.Shutdown();
    }

    public bool CanPlay(ICommonSession session) =>
        !Required || _camera.IsCameraAccount(session.UserId)
        || _connections.TryGetValue(session.Channel, out var connection) && connection.Verified;

    public bool EnsureCanPlay(ICommonSession session)
    {
        if (CanPlay(session))
            return true;

        var state = GetConnection(session.Channel);
        if (_timing.RealTime >= state.NextNotice)
        {
            state.NextNotice = _timing.RealTime + TimeSpan.FromSeconds(2);
            SendStatus(session.Channel, VoiceStatus.Unverified);
            _chatManager.DispatchServerMessage(session, Loc.GetString("rucm-voice-mic-required"));
        }

        return false;
    }

    public bool HasPendingBody(ICommonSession session) =>
        _connections.TryGetValue(session.Channel, out var connection) && connection.WaitingForBody;

    public void WaitForBody(ICommonSession session)
    {
        GetConnection(session.Channel).WaitingForBody = true;
        _ticker.JoinVoiceLobby(session);
        EnsureCanPlay(session);
    }

    private void OnAttached(PlayerAttachedEvent ev)
    {
        // Engine and admin paths can transfer control without the normal late-join command.
        if (!CanPlay(ev.Player))
            WaitForBody(ev.Player);
    }

    private void OnRunLevelChanged(GameRunLevelChangedEvent ev)
    {
        foreach (var connection in _connections.Values)
        {
            connection.Recipients.Clear();
            connection.RefreshAt = TimeSpan.Zero;
        }
    }

    private void OnStatusChanged(object? sender, SessionStatusEventArgs ev)
    {
        if (ev.NewStatus == SessionStatus.InGame && _cfg.GetCVar(VoiceChatConfig.Transcribe))
            _chatManager.DispatchServerMessage(ev.Session, Loc.GetString("rucm-voice-transcription-notice"));
        if (ev.NewStatus == SessionStatus.Disconnected)
            FinishPhrase(ev.Session);
        if (ev.NewStatus == SessionStatus.Disconnected && _browserPeers.Remove(ev.Session.Channel, out var peer))
            peer.Dispose();
        if (ev.NewStatus == SessionStatus.Disconnected && _connections.Remove(ev.Session.Channel, out var state))
            state.Dispose();
    }

    private Connection GetConnection(INetChannel channel)
    {
        if (_connections.TryGetValue(channel, out var state))
            return state;

        state = new Connection();
        _connections.Add(channel, state);
        return state;
    }

    private void SendStatus(INetChannel channel, VoiceStatus status) =>
        _net.ServerSendMessage(new MsgVoiceStatus { Status = status }, channel);

    private void OnVoice(MsgVoiceUpload msg)
    {
        if (!_cfg.GetCVar(VoiceChatConfig.Enabled)
            || !_players.TryGetSessionByChannel(msg.MsgChannel, out var session)
            || session.Status != SessionStatus.InGame)
        {
            return;
        }

        ProcessVoice(session, msg);
    }

    private void ProcessVoice(ICommonSession session, MsgVoiceUpload msg)
    {
        var state = GetConnection(session.Channel);
        var now = _timing.RealTime;
        state.Budget = Math.Min(8, state.Budget + (now - state.LastPacket).TotalSeconds * 55);
        state.LastPacket = now;
        if (state.Budget < 1)
            return;
        state.Budget--;
        // A code-3 Opus packet needs a second byte for the frame count.
        if (msg.Audio.Length == 0 || msg.Audio.Length == 1 && (msg.Audio[0] & 3) == 3)
            return;
        if (OpusPacketInfo.GetNumSamples(msg.Audio, VoiceFormat.SampleRate) != VoiceFormat.FrameSamples)
            return;

        if (msg.Route == VoiceRoute.MicrophoneCheck)
        {
            CheckMicrophone(session, state, msg, now);
            return;
        }

        if (msg.Route == VoiceRoute.Ooc)
        {
            if (_cfg.GetCVar(VoiceChatConfig.Ooc) && _cfg.GetCVar(Content.Shared.CCVar.CCVars.OocEnabled)
                && !_chatBans.IsChatBanned(session.UserId, Content.Shared.Database.ChatType.Ooc))
            {
                CollectVoice(session, msg, SpeechLevel.Normal, "");
                SendOoc(session, msg);
            }
            return;
        }

        if (msg.Route is not (VoiceRoute.Local or VoiceRoute.Radio or VoiceRoute.Hive)
            || !CanPlay(session)
            || _ticker.RunLevel != GameRunLevel.InRound
            || session.AttachedEntity is not { } source
            || HasComp<GhostComponent>(source)
            || !_actionBlocker.CanSpeak(source))
        {
            return;
        }

        var gagged = HasComp<Content.Shared.Speech.Components.MumbleAccentComponent>(source)
            || (_inventory.TryGetSlotEntity(source, "mask", out var mask)
                && HasComp<Content.Shared.Speech.Components.MumbleAccentComponent>(mask));
        var quiet = HasComp<AU14SilenceOrderComponent>(source);
        if (msg.Route != VoiceRoute.Local && (quiet || gagged))
            return;

        var speech = quiet || gagged ? SpeechLevel.Whisper : msg.Route == VoiceRoute.Local ? msg.Speech : SpeechLevel.Normal;
        EntityUid? radio = null;
        if (msg.Route == VoiceRoute.Radio)
        {
            if (!_radio.TryGetVoiceRadio(source, msg.RadioChannel, out var current, out _))
            {
                if (state.RadioStatus != VoiceStatus.NoRadio)
                    SendStatus(session.Channel, VoiceStatus.NoRadio);
                state.RadioStatus = VoiceStatus.NoRadio;
                state.Recipients.Clear();
                state.Radio = null;
                return;
            }
            radio = current;
        }

        if (state.Speech != speech || state.Gagged != gagged || state.Radio != radio
            || state.Body != source || state.Route != msg.Route || state.VoiceStream != msg.Stream
            || state.Channel != msg.RadioChannel || now >= state.RefreshAt)
        {
            var newTransmission = state.Radio != radio || state.Body != source || state.Route != msg.Route || state.VoiceStream != msg.Stream
                || state.Channel != msg.RadioChannel;
            if (newTransmission && radio != null)
                state.Transmission = Guid.NewGuid();
            state.RefreshAt = now + TimeSpan.FromMilliseconds(120);
            state.Speech = speech;
            state.Gagged = gagged;
            state.Radio = radio;
            state.Body = source;
            state.Route = msg.Route;
            state.VoiceStream = msg.Stream;
            state.Channel = msg.RadioChannel;

            var status = FindRecipients(session, source, state, !newTransmission);
            if (status != VoiceStatus.Verified && (newTransmission || status != state.RadioStatus))
                SendStatus(session.Channel, status);
            state.RadioStatus = status;
        }

        if (!gagged && state.RadioStatus == VoiceStatus.Verified)
            CollectVoice(session, msg, speech, state.LogChannel);

        if (state.Recipients.Count == 0)
            return;

        // Language can change during a held transmission, even while the recipient list is cached.
        var filterLanguage = !gagged && msg.Route is (VoiceRoute.Local or VoiceRoute.Radio);
        var language = filterLanguage ? _chat.GetCurrentLanguageForSpeech(source) : default;
        byte[]? replacement = null;
        foreach (var recipient in state.Recipients)
        {
            if (recipient.Session.AttachedEntity != recipient.Body || recipient.Session.Status != SessionStatus.InGame)
                continue;

            var packet = recipient.Packet;
            packet.Stream = msg.Stream;
            packet.Sequence = msg.Sequence;
            var understands = !filterLanguage || _language.CanUnderstand(recipient.Body, language);
            packet.Audio = state.LanguageMask.Select(msg, gagged, understands, ref replacement);
            DeliverVoice(packet, recipient.Session, recipient.Pan);
        }
    }

    private void SendOoc(ICommonSession sender, MsgVoiceUpload msg)
    {
        var packet = new MsgVoicePlayback
        {
            Speaker = sender.UserId.UserId,
            Entity = NetEntity.Invalid,
            Name = sender.Name,
            Route = VoiceRoute.Ooc,
            Gain = 255,
            Stream = msg.Stream,
            Sequence = msg.Sequence,
            Audio = msg.Audio,
        };
        foreach (var target in _players.Sessions)
        {
            if (target != sender && target.Status == SessionStatus.InGame)
                DeliverVoice(packet, target);
        }
    }

    private void CheckMicrophone(ICommonSession session, Connection state, MsgVoiceUpload msg, TimeSpan now)
    {
        // An explicit check on a new stream measures the new device even
        // when the connection has already been admitted.
        if (state.CheckCompleted && state.CheckStream == msg.Stream)
            return;

        state.CheckDecoder ??= OpusCodecFactory.CreateDecoder(VoiceFormat.SampleRate, 1);
        if (state.CheckStream != msg.Stream || now - state.LastCheckFrame > TimeSpan.FromMilliseconds(300))
        {
            state.CheckDecoder.ResetState();
            state.MicrophoneCheck = default;
            state.CheckCompleted = false;
            state.CheckStream = msg.Stream;
            state.CheckSequence = unchecked((ushort) (msg.Sequence - 1));
        }

        if (unchecked((short) (msg.Sequence - state.CheckSequence)) <= 0)
            return;
        state.CheckSequence = msg.Sequence;
        state.LastCheckFrame = now;

        Span<short> audio = stackalloc short[VoiceFormat.FrameSamples];
        try
        {
            var count = state.CheckDecoder.Decode(msg.Audio, audio, audio.Length, false);
            if (count != audio.Length || !state.MicrophoneCheck.Observe(VoiceSignalLevel.Measure(audio)))
                return;
        }
        catch (OpusException)
        {
            state.MicrophoneCheck = default;
            return;
        }

        state.Verified = true;
        state.CheckCompleted = true;
        state.CheckDecoder.Dispose();
        state.CheckDecoder = null;
        SendStatus(session.Channel, VoiceStatus.Verified);
        if (state.WaitingForBody)
        {
            state.WaitingForBody = false;
            _ticker.ResumeAfterVoiceCheck(session);
        }
    }

    private VoiceStatus FindRecipients(ICommonSession sender, EntityUid source, Connection state, bool continuation)
    {
        state.Recipients.Clear();
        var route = state.Route;
        var voiceName = new TransformSpeakerNameEvent(source, Name(source));
        RaiseLocalEvent(source, voiceName);
        var position = _transform.GetMapCoordinates(source);
        _relays.Clear();
        var range = VoiceFormat.Range(state.Speech);
        // The IC relays enforce adjacent floors, openings, vehicle seats and hulls.
        var exterior = position;
        if (route == VoiceRoute.Local)
        {
            RaiseLocalEvent(new ExpandICChatRecipientsEvent(source, range, _relays));
            if (_vehicles.TryGetVehicleFromInterior(source, out var hull) && hull is { } vehicle)
                exterior = _transform.GetMapCoordinates(vehicle);
        }
        var priority = (byte) Math.Clamp(_skills.GetSkill(source, "RMCSkillLeadership"), 0, 255);
        state.LogChannel = "";
        var channelName = "";
        var hive = route == VoiceRoute.Hive && HasComp<XenoComponent>(source) ? _hive.GetHive(source)?.Owner : null;
        if (route == VoiceRoute.Hive && (hive == null || !_chat.CanTransmitHivemind(source)))
            return VoiceStatus.NoRadio;

        if (route == VoiceRoute.Radio)
        {
            if (!_radio.TryGetVoiceRadio(source, state.Channel, out var headset, out var channel) || channel == null)
                return VoiceStatus.NoRadio;

            _radioListeners.Clear();
            if (!_radio.GetVoiceListeners(source, headset, channel, _radioListeners, continuation))
                return VoiceStatus.RadioUnavailable;
            channelName = channel.LocalizedName;
            state.LogChannel = channel.ID;
        }

        foreach (var session in _players.Sessions)
        {
            if (session == sender || session.Status != SessionStatus.InGame
                || session.AttachedEntity is not { } listener || listener == source
                || HasComp<DeafComponent>(listener))
            {
                continue;
            }

            var gain = 255;
            var muffled = false;
            byte pan = 128;
            switch (route)
            {
                case VoiceRoute.Hive:
                    if (hive != _hive.GetHive(listener)?.Owner)
                        continue;
                    break;
                case VoiceRoute.Radio:
                    if (!_radioListeners.Contains(listener))
                        continue;
                    break;
                case VoiceRoute.Local:
                    var target = _transform.GetMapCoordinates(listener);
                    var distance = Vector2.Distance(position.Position, target.Position);
                    var relay = position.MapId != target.MapId;
                    if (relay)
                    {
                        if (_relays.TryGetValue(session, out var via) && !via.Observer)
                            distance = via.Range;
                        else
                        {
                            // Passengers may have their camera inside the vehicle instead of looking out.
                            var outside = target;
                            if (_vehicles.TryGetVehicleFromInterior(listener, out var hullUid) && hullUid is { } receiverHull)
                                outside = _transform.GetMapCoordinates(receiverHull);
                            if (outside.MapId != exterior.MapId)
                                continue;
                            distance = Vector2.Distance(exterior.Position, outside.Position);
                        }
                    }
                    if (distance >= range)
                        continue;
                    pan = relay ? (byte) 128 : (byte) (128 + 127 * Math.Clamp((position.Position.X - target.Position.X) / 4f, -0.94f, 0.94f));
                    var unconscious = HasComp<CMUMuffledHearingComponent>(listener);
                    if (unconscious && distance > CMUMuffledHearingComponent.Range)
                        continue;
                    muffled = relay || unconscious || !_examine.InRangeUnOccluded(position, target, range, predicate: null);
                    var attenuation = 1f - distance / range;
                    gain = (int) (255 * attenuation * attenuation * (muffled ? 0.42f : 1f));
                    if (gain == 0)
                        continue;
                    break;
            }

            state.Recipients.Add(new Recipient(session, listener, new MsgVoicePlayback
            {
                Speaker = route == VoiceRoute.Radio ? state.Transmission : sender.UserId.UserId,
                Entity = route == VoiceRoute.Local ? GetNetEntity(source) : NetEntity.Invalid,
                Route = route,
                Name = route == VoiceRoute.Radio ? "" : _chat.GetSpeakerNameForListener(source, listener, voiceName.VoiceName),
                ChannelName = channelName,
                Speech = state.Speech,
                Priority = route == VoiceRoute.Radio ? (byte) 0 : priority,
                Gain = (byte) gain,
                Muffled = muffled,
            }, pan));
        }

        return VoiceStatus.Verified;
    }
}
