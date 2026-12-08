using System.Globalization;
using System.Linq;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RuCM.VoiceChat;
using Content.Shared.CMU14.Input;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Ghost.Components;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.Input.Binding;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._RuCM.VoiceChat;

public sealed partial class VoiceChatSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IPrototypeManager _protos = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;

    private readonly Dictionary<Guid, VoicePlaybackStream> _streams = new();
    private readonly Dictionary<Guid, Speaker> _speakers = new();
    private readonly List<Guid> _expired = new();
    private readonly Dictionary<VoicePresetId, VoicePreset> _presets = new();
    private readonly HashSet<Guid> _muted = new();
    private readonly VoiceProcessor _processor = new();
    private readonly short[] _pcm = new short[VoiceFormat.FrameSamples];
    private IVoiceCapture? _capture;
    private IVoiceEncoder? _encoder;
    private IVoicePlayback? _monitor;
    private TimeSpan _operationUntil;
    private TimeSpan _lastFrame;
    private VoiceRoute? _captureRoute;
    private bool _preview;
    private bool _localHeld;
    private bool _radioHeld;
    private ushort _stream;
    private ushort _sequence;
    private VoicePresetId _processingPreset;
    private VoiceChatWindow? _window;
    private VoiceChatOverlay? _overlay;

    internal readonly record struct Speaker(string Name, VoiceRoute Route, string Channel, TimeSpan LastHeard);
    internal IReadOnlyDictionary<Guid, Speaker> Speakers => _speakers;
    internal bool Active => _cfg.GetCVar(VoiceChatConfig.Enabled) && _net.IsConnected;
    internal bool Available => VoiceAudioBackend.Current != null;
    internal bool Verified { get; private set; }
    internal float Level { get; private set; }
    internal bool Checking => _captureRoute == VoiceRoute.MicrophoneCheck;
    internal bool Previewing => _preview;
    internal string Status { get; private set; } = "rucm-voice-status-idle";
    internal VoiceRoute? Transmitting => _captureRoute is VoiceRoute.Local or VoiceRoute.Radio or VoiceRoute.Hive
        ? _captureRoute
        : null;

    internal string RadioChannel { get; set; } = "";
    internal string Device => _cfg.GetCVar(VoiceChatConfig.Device);
    internal float Volume
    {
        get
        {
            var volume = _cfg.GetCVar(VoiceChatConfig.Volume);
            return float.IsFinite(volume) ? Math.Clamp(volume, 0f, 1.5f) : 0.85f;
        }
    }
    internal VoicePresetId HumanPreset { get; private set; }
    internal VoicePresetId CharacterPreset => _players.LocalEntity is { } entity
        ? HasComp<XenoComponent>(entity) ? VoicePresetId.Xeno
            : HasComp<YautjaComponent>(entity) ? VoicePresetId.Yautja : HumanPreset
        : HumanPreset;

    public override void Initialize()
    {
        _clyde.OnWindowFocused += OnFocused;
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(OnDetached);
        ReadPreferences();
        CommandBinds.Builder
            .Bind(CMUKeyFunctions.CMUTalkLocal, InputCmdHandler.FromDelegate(_ => Hold(false, true), _ => Hold(false, false)))
            .Bind(CMUKeyFunctions.CMUTalkRadio, InputCmdHandler.FromDelegate(_ => Hold(true, true), _ => Hold(true, false)))
            .Bind(CMUKeyFunctions.CMUVoiceChat, InputCmdHandler.FromDelegate(_ => OpenSettings()))
            .Register<VoiceChatSystem>();
        _overlay = new VoiceChatOverlay(this, _transform, _timing);
        _overlays.AddOverlay(_overlay);
    }

    public override void Shutdown()
    {
        _clyde.OnWindowFocused -= OnFocused;
        CommandBinds.Unregister<VoiceChatSystem>();
        if (_overlay != null)
            _overlays.RemoveOverlay(_overlay);
        ResetConnection();
        _encoder?.Dispose();
        base.Shutdown();
    }

    private void ResetConnection()
    {
        _localHeld = _radioHeld = false;
        EndCapture();
        foreach (var stream in _streams.Values)
            stream.Dispose();
        _streams.Clear();
        _speakers.Clear();
        Verified = false;
        RadioChannel = "";
        Status = "rucm-voice-status-idle";
        _window?.Close();
    }

    private void OnFocused(WindowFocusedEventArgs ev)
    {
        if (ev.Focused)
            return;
        _localHeld = _radioHeld = false;
        EndCapture();
    }

    private void OnDetached(LocalPlayerDetachedEvent ev)
    {
        if (Transmitting != null)
            EndCapture();
        _localHeld = _radioHeld = false;
        RadioChannel = "";
    }

    public void OpenSettings()
    {
        if (_window is { IsOpen: true })
        {
            _window.MoveToFront();
            return;
        }

        _window = new VoiceChatWindow(this);
        _window.OnClose += () =>
        {
            if (Checking || Previewing)
                EndCapture();
            _window = null;
        };
        _window.OpenCentered();
    }

    internal IReadOnlyList<string> GetDevices() => VoiceAudioBackend.Current?.GetCaptureDevices() ?? [];

    internal List<(string Id, string Name)> GetChannels()
    {
        var result = new List<(string, string)> { ("", Loc.GetString("rucm-voice-radio-default")) };
        if (_players.LocalEntity is not { } player
            || !TryComp(player, out WearingHeadsetComponent? wearing)
            || !TryComp(wearing.Headset, out EncryptionKeyHolderComponent? keys))
        {
            return result;
        }

        foreach (var id in keys.Channels.OrderBy(id => id.Id))
        {
            if (!keys.ReadOnlyChannels.Contains(id) && _protos.TryIndex(id, out RadioChannelPrototype? channel))
                result.Add((id.Id, channel.LocalizedName));
        }

        return result;
    }

    internal void SetDevice(string device)
    {
        EndCapture();
        _cfg.SetCVar(VoiceChatConfig.Device, device);
        _cfg.SaveToFile();
    }

    internal void SetVolume(float volume) => _cfg.SetCVar(VoiceChatConfig.Volume, volume);
    internal void SaveSettings() => _cfg.SaveToFile();

    internal VoicePreset GetPreset(VoicePresetId id) => _presets.GetValueOrDefault(id, VoicePreset.Default(id));

    internal void SelectPreset(VoicePresetId id)
    {
        if (id is VoicePresetId.Yautja or VoicePresetId.Xeno)
            return;
        HumanPreset = id;
        SavePresets();
    }

    internal void SetPreset(VoicePresetId id, VoicePreset preset)
    {
        _presets[id] = preset.Clamp();
        WritePresets();
    }

    private void ReadPreferences()
    {
        foreach (var value in _cfg.GetCVar(VoiceChatConfig.MutedPlayers).Split(','))
            if (Guid.TryParse(value, out var speaker))
                _muted.Add(speaker);

        var values = _cfg.GetCVar(VoiceChatConfig.Presets).Split(';');
        if (Enum.TryParse<VoicePresetId>(values[0], out var active) && Enum.IsDefined(active)
            && active is not (VoicePresetId.Yautja or VoicePresetId.Xeno))
        {
            HumanPreset = active;
        }

        foreach (var value in values.AsSpan(1))
        {
            var pair = value.Split(':');
            if (pair.Length != 5 || !Enum.TryParse<VoicePresetId>(pair[0], out var id) || !Enum.IsDefined(id)
                || !Parse(pair[1], out var pitch) || !Parse(pair[2], out var formants)
                || !Parse(pair[3], out var texture) || !Parse(pair[4], out var gain))
            {
                continue;
            }
            _presets[id] = new VoicePreset(pitch, formants, texture, gain).Clamp();
        }

        static bool Parse(string value, out float result) =>
            float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
    }

    private void WritePresets()
    {
        var culture = CultureInfo.InvariantCulture;
        // An explicit array selects the array overload supported by the content verifier.
        var entries = _presets.Select(pair => string.Join(':', new[]
        {
            pair.Key.ToString(),
            pair.Value.Pitch.ToString(culture),
            pair.Value.Formants.ToString(culture),
            pair.Value.Texture.ToString(culture),
            pair.Value.Gain.ToString(culture),
        }));
        _cfg.SetCVar(VoiceChatConfig.Presets, $"{HumanPreset};{string.Join(';', entries)}");
    }

    private void SavePresets()
    {
        WritePresets();
        _cfg.SaveToFile();
    }

    internal bool IsMuted(Guid speaker) => _muted.Contains(speaker);

    internal void ToggleMute(Guid speaker)
    {
        if (!_muted.Remove(speaker))
        {
            _muted.Add(speaker);
            if (_streams.Remove(speaker, out var stream))
                stream.Dispose();
        }
        _cfg.SetCVar(VoiceChatConfig.MutedPlayers, string.Join(',', _muted));
        _cfg.SaveToFile();
    }

    private void Hold(bool radio, bool held)
    {
        if (radio)
            _radioHeld = held;
        else
            _localHeld = held;

        if (!Active || Checking || Previewing)
            return;

        if (_radioHeld)
            BeginCapture(IsXeno() ? VoiceRoute.Hive : VoiceRoute.Radio, CharacterPreset);
        else if (_localHeld)
            BeginCapture(VoiceRoute.Local, CharacterPreset);
        else if (Transmitting != null)
            EndCapture();
    }

    private bool IsXeno() => _players.LocalEntity is { } entity && HasComp<XenoComponent>(entity);

    internal void StartMicrophoneCheck()
    {
        if (Checking)
        {
            EndCapture();
            return;
        }

        if (Active)
            BeginCapture(VoiceRoute.MicrophoneCheck, VoicePresetId.Natural);
    }

    internal void StartPreview(VoicePresetId preset)
    {
        if (Previewing)
        {
            EndCapture();
            return;
        }

        BeginCapture(null, preset);
    }

    private void BeginCapture(VoiceRoute? route, VoicePresetId preset)
    {
        if (VoiceAudioBackend.Current is not { } backend)
        {
            Status = "rucm-voice-client-required";
            return;
        }

        if (route is VoiceRoute.Local or VoiceRoute.Radio or VoiceRoute.Hive
            && (_players.LocalEntity is not { } entity || HasComp<GhostComponent>(entity)
                || _ui.KeyboardFocused != null))
        {
            return;
        }

        if (_capture != null && _captureRoute == route && _processingPreset == preset)
            return;

        EndCapture();
        _capture = backend.OpenCapture(Device);
        if (_capture == null)
        {
            Status = "rucm-voice-no-microphone";
            return;
        }

        _captureRoute = route;
        _preview = route == null;
        _processingPreset = preset;
        _processor.Reset();
        if (!_preview)
        {
            _encoder ??= backend.CreateEncoder();
            _encoder.Reset();
            _stream++;
            _sequence = 0;
        }

        _lastFrame = _timing.RealTime;
        _operationUntil = _lastFrame + TimeSpan.FromSeconds(_preview ? 5 : 6);
        Status = Checking ? "rucm-voice-mic-listening"
            : _preview ? "rucm-voice-preview-active" : "rucm-voice-status-idle";
    }

    private void EndCapture()
    {
        _capture?.Dispose();
        _capture = null;
        _monitor?.Dispose();
        _monitor = null;
        Level = 0;
        _captureRoute = null;
        _preview = false;
    }

    internal void OnStatus(MsgVoiceStatus msg)
    {
        switch (msg.Status)
        {
            case VoiceStatus.Verified:
                Verified = true;
                if (Checking)
                    EndCapture();
                Status = "rucm-voice-mic-ok";
                break;
            case VoiceStatus.Unverified:
                Verified = false;
                Status = "rucm-voice-mic-required";
                OpenSettings();
                break;
            case VoiceStatus.NoRadio:
            case VoiceStatus.RadioUnavailable:
                Status = msg.Status == VoiceStatus.NoRadio ? "rucm-voice-no-radio" : "rucm-voice-radio-unavailable";
                break;
        }
    }

    internal void OnPlayback(MsgVoicePlayback msg)
    {
        if (!Active || VoiceAudioBackend.Current is not { } backend
            || msg.Route is not (VoiceRoute.Local or VoiceRoute.Radio or VoiceRoute.Hive))
        {
            return;
        }

        var now = _timing.RealTime;
        _speakers[msg.Speaker] = new Speaker(msg.Name, msg.Route, msg.ChannelName, now);
        if (IsMuted(msg.Speaker))
            return;

        if (!_streams.TryGetValue(msg.Speaker, out var stream))
        {
            // Bound hardware sources when many players try to speak at once.
            if (_streams.Count >= 32)
                return;
            _streams.Add(msg.Speaker, stream = new VoicePlaybackStream(backend));
        }

        stream.Push(msg, now);
    }

    public override void FrameUpdate(float frameTime)
    {
        var now = _timing.RealTime;
        if (_capture != null)
        {
            if (!_preview && !Active || Transmitting != null && _ui.KeyboardFocused != null)
                EndCapture();
            else
                CaptureFrames(now);
        }

        _expired.Clear();
        foreach (var (id, stream) in _streams)
        {
            if (!Active || now - stream.LastHeard > TimeSpan.FromSeconds(0.6))
            {
                stream.Dispose();
                _expired.Add(id);
                continue;
            }

            var pan = 0f;
            if (stream.LastPacket is { Route: VoiceRoute.Local } packet
                && TryGetEntity(packet.Entity, out var entity)
                && TryComp<TransformComponent>(entity.Value, out var transform))
            {
                var relative = _transform.GetWorldPosition(transform) - _eye.CurrentEye.Position.Position;
                var right = _eye.CurrentEye.Rotation.RotateVec(relative);
                pan = Math.Clamp(right.X / 4f, -0.94f, 0.94f);
            }

            stream.Update(now, pan, Volume);
        }

        foreach (var id in _expired)
            _streams.Remove(id);
    }

    private void CaptureFrames(TimeSpan now)
    {
        if (_capture is not { } capture)
            return;
        if ((_preview || Checking) && now >= _operationUntil || now - _lastFrame > TimeSpan.FromSeconds(1))
        {
            Status = Checking ? "rucm-voice-mic-too-quiet"
                : _preview ? "rucm-voice-status-idle" : "rucm-voice-no-microphone";
            EndCapture();
            return;
        }

        // Drop stale samples after a slow frame instead of increasing latency for the rest of the talk.
        var available = capture.SamplesAvailable / VoiceFormat.FrameSamples;
        for (var i = 0; i < Math.Clamp(available - 4, 0, 6); i++)
            capture.Read(_pcm);

        for (var i = 0; i < Math.Min(available, 4); i++)
        {
            capture.Read(_pcm);
            _lastFrame = now;
            Level = VoiceFormat.GetSignalLevel(_pcm);
            if (!Checking)
                _processor.Process(_pcm, GetPreset(_processingPreset), _processingPreset);

            if (_preview)
            {
                _monitor ??= VoiceAudioBackend.Current?.OpenPlayback();
                if (_monitor is { QueuedFrames: < 3 } monitor)
                {
                    monitor.Queue(_pcm);
                    monitor.Play(0, Volume * 0.65f);
                }
            }
            else if (_captureRoute is { } route && _encoder != null)
            {
                _net.ClientSendMessage(new MsgVoiceUpload
                {
                    Route = route,
                    Stream = _stream,
                    Sequence = _sequence++,
                    RadioChannel = RadioChannel,
                    Audio = _encoder.Encode(_pcm),
                });
            }
        }
    }

    internal IEnumerable<MsgVoicePlayback> IncomingTransmissions()
    {
        foreach (var stream in _streams.Values)
        {
            if (stream.LastPacket is { Route: VoiceRoute.Radio or VoiceRoute.Hive } packet && stream.Level > 0.008f)
                yield return packet;
        }
    }

    internal IEnumerable<(EntityUid Entity, float Level)> VisibleTalkers()
    {
        foreach (var stream in _streams.Values)
        {
            if (stream.LastPacket is { Route: VoiceRoute.Local, Muffled: false } msg
                && stream.Level > 0.008f && TryGetEntity(msg.Entity, out var entity))
            {
                yield return (entity.Value, stream.Level);
            }
        }
    }
}
