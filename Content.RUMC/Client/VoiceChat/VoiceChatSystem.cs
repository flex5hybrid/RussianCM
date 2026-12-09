using System.Globalization;
using System.Linq;
using Content.Client.Examine;
using Content.Shared._RMC14.Armor.ThermalCloak;
using Content.Shared._RMC14.Stealth;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Invisibility;
using Content.Shared._RuCM.VoiceChat;
using Content.Shared.CMU14.Input;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Ghost.Components;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Tag;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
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
    [Dependency] private ExamineSystem _examine = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private IInputManager _keys = default!;
    private static readonly ProtoId<TagPrototype> HideContextMenu = "HideContextMenu";

    private readonly Dictionary<Guid, VoicePlaybackStream> _streams = new();
    private readonly Dictionary<Guid, Speaker> _speakers = new();
    private readonly List<Guid> _expired = new();
    private readonly Dictionary<VoicePresetId, VoicePreset> _presets = new();
    private readonly HashSet<Guid> _muted = new();
    private IVoiceInput? _input;
    private VoiceInputDiagnostics _lastInputDiagnostics;
    private long _closedOverflows;
    private long _closedDrops;
    private double _peakProcessing;
    private TimeSpan _retryInputAt;
    private bool _shuttingDown;
    private IVoicePlayback? _monitor;
    private short[] _voiceSample = [];
    private VoiceSamplePlayback? _samplePlayback;
    private TimeSpan _checkUntil;
    private VoiceRoute? _captureRoute;
    private VoiceInputMode _inputMode;
    private bool _localHeld;
    private bool _radioHeld;
    private ushort _stream;
    private int _checkFramesSent;
    private string _transmitChannel = "";
    private VoiceChatWindow? _window;
    private VoiceChatOverlay? _overlay;

    internal readonly record struct Speaker(string Name, VoiceRoute Route, string Channel, TimeSpan LastHeard);
    internal IReadOnlyDictionary<Guid, Speaker> Speakers => _speakers;
    internal bool Active => _cfg.GetCVar(VoiceChatConfig.Enabled) && _net.IsConnected;
    internal bool Available => VoiceAudioBackend.Current != null;
    internal bool Verified { get; private set; }

    internal VoiceInputDiagnostics Diagnostics
    {
        get
        {
            var current = _input?.Diagnostics ?? _lastInputDiagnostics;
            return current with
            {
                Overflows = _closedOverflows + (_input == null ? 0 : current.Overflows),
                DroppedFrames = _closedDrops + (_input == null ? 0 : current.DroppedFrames),
                PeakProcessingMilliseconds = Math.Max(_peakProcessing, current.PeakProcessingMilliseconds),
            };
        }
    }
    internal float InputGain => Math.Clamp(FiniteGain(_cfg.GetCVar(VoiceChatConfig.InputGain)), -18f, 24f);
    internal bool AutomaticGain => _cfg.GetCVar(VoiceChatConfig.AutomaticGain);
    internal bool NoiseSuppression => _cfg.GetCVar(VoiceChatConfig.NoiseSuppression);
    internal bool CompactHud => _cfg.GetCVar(VoiceChatConfig.CompactHud);
    internal VoiceHudPosition HudPosition => Enum.TryParse<VoiceHudPosition>(_cfg.GetCVar(VoiceChatConfig.HudPosition), out var position)
        && Enum.IsDefined(position) ? position : VoiceHudPosition.Right;

    internal bool Checking => _captureRoute == VoiceRoute.MicrophoneCheck;
    internal bool Previewing => _inputMode is VoiceInputMode.MonitorRaw or VoiceInputMode.MonitorProcessed;
    internal bool PreviewRaw => _inputMode == VoiceInputMode.MonitorRaw;
    internal bool RecordingSample => _inputMode == VoiceInputMode.RecordSample;
    internal bool PlayingSample => _samplePlayback != null;
    internal bool HasSample => _voiceSample.Length != 0;
    internal double SampleSeconds => (double) (RecordingSample ? Diagnostics.RecordedSamples : _voiceSample.Length)
        / VoiceFormat.SampleRate;
    private bool LocalAudioActive => Previewing || RecordingSample || PlayingSample;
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
        _overlay = new VoiceChatOverlay(this, _transform, _eye);
        _overlays.AddOverlay(_overlay);
    }

    public override void Shutdown()
    {
        _clyde.OnWindowFocused -= OnFocused;
        CommandBinds.Unregister<VoiceChatSystem>();
        if (_overlay != null)
            _overlays.RemoveOverlay(_overlay);
        _shuttingDown = true;
        ResetConnection();
        base.Shutdown();
    }

    private void ResetConnection()
    {
        _localHeld = _radioHeld = false;
        EndCapture(closeDevice: true);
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
        if (!ev.Focused)
            StopAllInput();
    }

    private void OnDetached(LocalPlayerDetachedEvent ev)
    {
        StopAllInput();
        RadioChannel = "";
    }

    private void StopAllInput()
    {
        _localHeld = _radioHeld = false;
        EndCapture(closeDevice: true);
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
            if (Checking || LocalAudioActive)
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
        StopAllInput();
        _retryInputAt = TimeSpan.Zero;
        _cfg.SetCVar(VoiceChatConfig.Device, device);
        _cfg.SaveToFile();
    }

    private static float FiniteGain(float value) => float.IsFinite(value) ? value : 6f;

    internal void SetInputGain(float value) => _cfg.SetCVar(VoiceChatConfig.InputGain, value);
    internal void SetAutomaticGain(bool value) => _cfg.SetCVar(VoiceChatConfig.AutomaticGain, value);
    internal void SetNoiseSuppression(bool value) => _cfg.SetCVar(VoiceChatConfig.NoiseSuppression, value);
    internal void SetCompactHud(bool value) => _cfg.SetCVar(VoiceChatConfig.CompactHud, value);
    internal void SetHudPosition(VoiceHudPosition value) => _cfg.SetCVar(VoiceChatConfig.HudPosition, value.ToString());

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

    private bool CanTransmit => Active && !_shuttingDown && _clyde.IsFocused && _ui.KeyboardFocused == null
        && _players.LocalEntity is { } body && !HasComp<GhostComponent>(body);

    private void Hold(bool radio, bool held)
    {
        if (held && (!CanTransmit || Checking || LocalAudioActive))
            return;
        if (radio)
            _radioHeld = held || IsPttDown(CMUKeyFunctions.CMUTalkRadio);
        else
            _localHeld = held || IsPttDown(CMUKeyFunctions.CMUTalkLocal);

        if (!CanTransmit || Checking || LocalAudioActive)
            return;

        VoiceRoute? route = _radioHeld ? IsXeno() ? VoiceRoute.Hive : VoiceRoute.Radio
            : _localHeld ? VoiceRoute.Local : null;

        if (route == null)
        {
            if (Transmitting != null)
                EndCapture();
            return;
        }

        if (Transmitting != route)
            BeginCapture(VoiceInputMode.Transmit, route, CharacterPreset);
    }

    private bool IsPttDown(BoundKeyFunction key)
    {
        foreach (var binding in _keys.GetKeyBindings(key))
        {
            if (binding.State == BoundKeyState.Down && _keys.IsKeyDown(binding.BaseKey))
                return true;
        }
        return false;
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
            BeginCapture(VoiceInputMode.Check, VoiceRoute.MicrophoneCheck, VoicePresetId.Natural);
    }

    internal void StartPreview(VoicePresetId preset, bool raw)
    {
        var mode = raw ? VoiceInputMode.MonitorRaw : VoiceInputMode.MonitorProcessed;
        if (_inputMode == mode)
            EndCapture();
        else
            BeginCapture(mode, null, preset);
    }

    internal void ToggleSampleRecording()
    {
        if (RecordingSample)
            EndCapture();
        else
            BeginCapture(VoiceInputMode.RecordSample, null, VoicePresetId.Natural);
    }

    internal void ToggleSamplePlayback(VoicePresetId preset)
    {
        if (PlayingSample)
        {
            EndCapture();
            return;
        }

        if (!HasSample || RecordingSample || _shuttingDown || !_clyde.IsFocused
            || VoiceAudioBackend.Current is not { } backend)
        {
            return;
        }

        StopAllInput();
        if (backend.OpenPlayback() is not { } playback)
        {
            Status = "rucm-voice-no-playback";
            return;
        }

        Status = "rucm-voice-status-idle";
        _samplePlayback = new VoiceSamplePlayback(playback, _voiceSample, CreateProcessor(preset));
    }

    private void BeginCapture(VoiceInputMode mode, VoiceRoute? route, VoicePresetId preset)
    {
        if (VoiceAudioBackend.Current is not { } backend || _shuttingDown || !_clyde.IsFocused)
            return;

        if (LocalAudioActive)
            EndCapture();
        if (_input?.Diagnostics.Failed == true)
            CloseInput();

        _input ??= backend.OpenInput(Device);
        _captureRoute = route;
        _inputMode = mode;
        _stream = unchecked((ushort) (_stream + 1));
        _checkFramesSent = 0;
        _transmitChannel = RadioChannel;
        if (mode != VoiceInputMode.Transmit)
            _localHeld = _radioHeld = false;
        if (mode == VoiceInputMode.Check)
            _checkUntil = _timing.RealTime + TimeSpan.FromSeconds(7);

        _input.SetMode(mode, mode is VoiceInputMode.Transmit or VoiceInputMode.MonitorProcessed
            ? CreateProcessor(preset)
            : null);
        Status = mode switch
        {
            VoiceInputMode.Check => "rucm-voice-mic-calibration",
            VoiceInputMode.MonitorRaw or VoiceInputMode.MonitorProcessed => "rucm-voice-preview-active",
            _ => "rucm-voice-status-idle",
        };
    }

    private VoiceInputProcessor CreateProcessor(VoicePresetId preset)
    {
        // Background processing sees snapshots and owns the stateful DSP instance.
        var processor = new VoiceProcessor();
        var settings = new VoiceInputSettings(InputGain, AutomaticGain, NoiseSuppression);
        var parameters = GetPreset(preset);
        return (pcm, level) => processor.Process(pcm, parameters, preset, settings, level);
    }

    private void CloseInput()
    {
        if (_input == null)
            return;

        _input.SetMode(VoiceInputMode.Idle);
        var stats = _input.Diagnostics;
        _closedOverflows += stats.Overflows;
        _closedDrops += stats.DroppedFrames;
        _peakProcessing = Math.Max(_peakProcessing, stats.PeakProcessingMilliseconds);
        _lastInputDiagnostics = stats with { Ready = false, Input = default, Output = default, BufferedFrames = 0, QueueMilliseconds = 0 };
        _input.Dispose();
        _input = null;
    }

    private void EndCapture(bool closeDevice = false)
    {
        if (RecordingSample && _input?.StopRecording() is { Length: > 0 } recording)
            _voiceSample = recording;
        if (Previewing && Status == "rucm-voice-preview-active")
            Status = "rucm-voice-status-idle";
        _captureRoute = null;
        _inputMode = VoiceInputMode.Idle;
        if (closeDevice)
            CloseInput();
        else
            _input?.SetMode(VoiceInputMode.Idle);
        _monitor?.Dispose();
        _monitor = null;
        _samplePlayback?.Dispose();
        _samplePlayback = null;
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
        var name = msg.Route == VoiceRoute.Local && !TryGetVisibleSpeaker(msg, out _)
            ? Loc.GetString("rucm-voice-unidentified")
            : msg.Name;
        _speakers[msg.Speaker] = new Speaker(name, msg.Route, msg.ChannelName, now);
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
        UpdateInput(now);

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

    private void UpdateInput(TimeSpan now)
    {
        if (!_clyde.IsFocused || !Active && !LocalAudioActive || Transmitting != null && !CanTransmit)
        {
            StopAllInput();
            return;
        }

        if (_samplePlayback is { } samplePlayback)
        {
            if (!samplePlayback.Update(Volume * 0.65f))
                EndCapture();
            return;
        }

        // Verify the actual binding before any gameplay packet leaves the queue.
        if (_radioHeld && !IsPttDown(CMUKeyFunctions.CMUTalkRadio))
            Hold(radio: true, held: false);
        if (_localHeld && !IsPttDown(CMUKeyFunctions.CMUTalkLocal))
            Hold(radio: false, held: false);

        if (_input?.Diagnostics.Failed == true)
        {
            StopAllInput();
            Status = "rucm-voice-no-microphone";
            _retryInputAt = now + TimeSpan.FromSeconds(3);
            return;
        }

        if (Checking && now >= _checkUntil)
        {
            Status = "rucm-voice-mic-too-quiet";
            EndCapture();
        }

        if (RecordingSample)
        {
            if (Diagnostics.RecordedSamples >= IVoiceInput.MaxRecordedSamples)
                EndCapture();
            return;
        }

        if (_inputMode == VoiceInputMode.Idle)
        {
            // Warm only a focused, eligible character's microphone. The worker
            // retains the last 60 ms locally and has no network access.
            if (CanTransmit && now >= _retryInputAt)
                _input ??= VoiceAudioBackend.Current?.OpenInput(Device);
            else
                CloseInput();
            return;
        }

        if (_input is not { } input)
            return;

        if (Previewing)
        {
            _monitor ??= VoiceAudioBackend.Current?.OpenPlayback();
            if (_monitor is not { } monitor)
            {
                EndCapture();
                Status = "rucm-voice-no-playback";
                return;
            }
            var queued = monitor.QueuedFrames;
            while (queued < VoiceFormat.InputBufferFrames && input.TryRead(out var frame))
            {
                if (frame.Pcm == null)
                    continue;
                monitor.Queue(frame.Pcm);
                queued++;
            }
            if (queued != 0)
                monitor.Play(0, Volume * 0.65f);
            return;
        }

        if (_captureRoute is not { } route || !Checking && !CanTransmit)
            return;

        // Robust owns its connection state on this thread. The bounded queue
        // permits a single existing server-sized burst after a short frame stall.
        for (var i = 0; i < VoiceFormat.InputBufferFrames && input.TryRead(out var frame); i++)
        {
            if (frame.Packet == null)
                continue;
            _net.ClientSendMessage(new MsgVoiceUpload
            {
                Route = route,
                Stream = _stream,
                Sequence = frame.Sequence,
                RadioChannel = _transmitChannel,
                Audio = frame.Packet,
            });
            if (Checking && ++_checkFramesSent >= VoiceMicrophoneCheck.CalibrationFrames)
                Status = "rucm-voice-mic-listening";
        }
    }

    internal readonly record struct Activity(Guid Speaker, string Name, string Channel, VoiceRoute Route, float Level, bool Transmit,
        MsgVoicePlayback? Packet = null);

    internal bool MayFadeActivity(Activity activity)
    {
        if (activity.Transmit || activity.Route != VoiceRoute.Local)
            return activity.Transmit || !IsMuted(activity.Speaker);

        var packet = _streams.TryGetValue(activity.Speaker, out var stream) ? stream.LastPacket : activity.Packet;
        return !IsMuted(activity.Speaker) && packet is { Route: VoiceRoute.Local } && TryGetVisibleSpeaker(packet, out _);
    }

    internal IEnumerable<Activity> GetActivity()
    {
        if (Transmitting is { } transmitting && _players.LocalEntity is { } body)
        {
            var channel = transmitting == VoiceRoute.Radio
                ? GetTransmitChannel(body)
                : "";
            yield return new Activity(Guid.Empty, Name(body), channel, transmitting, Diagnostics.Output.Rms, true);
        }

        foreach (var (id, stream) in _streams)
        {
            if (stream.LastPacket is not { } packet || stream.Level < 0.001f)
                continue;
            if (packet.Route == VoiceRoute.Local && !TryGetVisibleSpeaker(packet, out _))
                continue;
            yield return new Activity(id, packet.Name, packet.ChannelName, packet.Route, stream.Level, false, packet);
        }
    }

    private string GetTransmitChannel(EntityUid body)
    {
        var channel = _transmitChannel;
        if (channel.Length == 0 && TryComp(body, out WearingHeadsetComponent? wearing)
            && TryComp(wearing.Headset, out EncryptionKeyHolderComponent? keys))
        {
            channel = keys.DefaultChannel ?? "";
        }
        return _protos.TryIndex<RadioChannelPrototype>(channel, out var radio)
            ? radio.LocalizedName : Loc.GetString("rucm-voice-radio");
    }

    private bool TryGetVisibleSpeaker(MsgVoicePlayback packet, out EntityUid entity)
    {
        entity = default;
        if (packet.Muffled || _players.LocalEntity is not { } listener
            || !TryGetEntity(packet.Entity, out var speaker)
            || !TryComp<SpriteComponent>(speaker.Value, out var sprite)
            || !sprite.AddToTree
            || sprite.Color.A < 0.5f
            || !sprite.AllLayers.Any(layer => layer.Visible && layer.Color.A >= 0.25f)
            || _tags.HasTag(speaker.Value, HideContextMenu)
            || HasComp<ThermalCloakUserComponent>(speaker.Value)
            || HasComp<EntityActiveInvisibleComponent>(speaker.Value)
            || HasComp<XenoActiveInvisibleComponent>(speaker.Value)
            || HasComp<XenoHiddenComponent>(speaker.Value)
            || !TryComp<TransformComponent>(speaker.Value, out var transform))
        {
            return false;
        }

        var position = _transform.GetMapCoordinates(speaker.Value, xform: transform);
        if (_eye.CurrentEye.Position.MapId != position.MapId
            || !_eye.GetWorldViewbounds().Contains(position.Position)
            || !_examine.CanExamine(listener, speaker.Value))
        {
            return false;
        }

        entity = speaker.Value;
        return true;
    }

    internal IEnumerable<(EntityUid Entity, float Level)> VisibleTalkers()
    {
        foreach (var stream in _streams.Values)
        {
            if (stream.LastPacket is { Route: VoiceRoute.Local } packet && stream.Level > 0.001f
                && TryGetVisibleSpeaker(packet, out var entity))
            {
                yield return (entity, stream.Level);
            }
        }
    }
}
